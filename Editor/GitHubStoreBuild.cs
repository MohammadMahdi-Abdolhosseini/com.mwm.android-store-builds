using System;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEngine;

namespace Mwm.AndroidStoreBuilds
{
    internal static class GitHubStoreBuild
    {
        private const string Workflow = ".github/workflows/mwm-android-build.yml";
        private const string Template = "Packages/com.mwm.android-store-builds/Editor/mwm-android-build.yml.txt";
        private const string CommitMessage = "Commit and push your changes before building on GitHub.";

        internal static async Task<string> StartAsync(int mask, IProgress<(float Fraction, string Label)> progress)
        {
            if (mask < 1 || mask > 15)
                throw new ArgumentOutOfRangeException(nameof(mask));
            var template = AssetDatabase.LoadAssetAtPath<TextAsset>(Template);
            if (template == null)
                throw new InvalidOperationException("The shared GitHub build workflow template is missing.");
            string contents = template.text;
            string project = Directory.GetCurrentDirectory();
            return await Task.Run(() => Start(mask, contents, project, progress));
        }

        private static string Start(int mask, string template, string project, IProgress<(float Fraction, string Label)> progress)
        {
            string root = Git(project, "rev-parse", "--show-toplevel");
            string branch = Git(root, "branch", "--show-current");
            if (branch.Length == 0)
                throw new InvalidOperationException("Check out a branch before building on GitHub.");
            string projectRelative = Path.GetRelativePath(root, project).Replace('\\', '/');
            if (!Regex.IsMatch(projectRelative, @"^[A-Za-z0-9_./ @-]+$") ||
                projectRelative == ".." || projectRelative.StartsWith("../", StringComparison.Ordinal))
                throw new InvalidOperationException("The Unity project must be inside the game repository.");
            string workflowPath = Path.Combine(root, Workflow);
            if (!File.Exists(workflowPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(workflowPath));
                using var file = new FileStream(workflowPath, FileMode.CreateNew);
                using var writer = new StreamWriter(file);
                writer.Write(template.Replace("__MWM_PROJECT_PATH__", projectRelative));
                throw new InvalidOperationException($"Created {Workflow}. {CommitMessage}");
            }

            if (!File.ReadAllText(workflowPath).Contains("BuildUnsignedFromCommandLine"))
                throw new InvalidOperationException($"Move the old {Workflow} aside, then generate and review the hosted workflow before committing it.");

            string tracking = Git(root, "for-each-ref", "--format=%(upstream:remotename)%09%(upstream:remoteref)",
                $"refs/heads/{branch}");
            string[] upstreamInfo = tracking.Split('\t');
            if (upstreamInfo.Length != 2 || string.IsNullOrEmpty(upstreamInfo[0]) ||
                !upstreamInfo[1].StartsWith("refs/heads/", StringComparison.Ordinal))
                throw new InvalidOperationException(CommitMessage + " Set a GitHub upstream for the current branch.");
            string remote = upstreamInfo[0];
            string upstream = upstreamInfo[1];
            string url = Git(root, "remote", "get-url", "--push", remote);
            var repo = Regex.Match(url, @"^(?:https://github\.com/|git@github\.com:|ssh://git@github\.com/)([\w.-]+/[\w.-]+?)(?:\.git)?/?$");
            if (!repo.Success)
                throw new InvalidOperationException("The current branch must track a GitHub game repository.");
            string head = Git(root, "rev-parse", "HEAD");
            progress.Report((0.35f, "Verifying the pushed commit…"));
            string advertised = Git(root, "ls-remote", "--heads", url, upstream);
            if (advertised.Split('\t')[0] != head)
                throw new InvalidOperationException(CommitMessage);
            Git(root, "cat-file", "-e", $"HEAD:{Workflow}");

            string tag = $"mwm-android-build/{mask:x}-{Guid.NewGuid():N}";
            progress.Report((0.75f, "Pushing the build tag…"));
            Git(root, "push", "--no-follow-tags", url, $"{head}:refs/tags/{tag}");
            string github = "https://github.com/" + repo.Groups[1].Value;
            return $"{github}/actions/workflows/mwm-android-build.yml?query=branch%3A{Uri.EscapeDataString(tag)}";
        }

        private static string Git(string directory, params string[] arguments)
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo("git")
                {
                    WorkingDirectory = directory,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            foreach (string argument in arguments)
                process.StartInfo.ArgumentList.Add(argument);
            process.Start();
            Task<string> output = process.StandardOutput.ReadToEndAsync();
            Task<string> error = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"Git {arguments[0]} failed: {error.GetAwaiter().GetResult().Trim()}");
            return output.GetAwaiter().GetResult().Trim();
        }
    }
}
