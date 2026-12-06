using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

        internal static async Task<string> StartAsync(string[] presetIds, IProgress<(float Fraction, string Label)> progress)
        {
            if (presetIds.Length == 0 || presetIds.Any(id => !Regex.IsMatch(id, BuildPresets.IdPattern)) ||
                presetIds.Distinct(StringComparer.Ordinal).Count() != presetIds.Length)
                throw new ArgumentException("Select unique Android preset IDs.", nameof(presetIds));
            var template = AssetDatabase.LoadAssetAtPath<TextAsset>(Template);
            if (template == null)
                throw new InvalidOperationException("The shared GitHub build workflow template is missing.");
            string contents = template.text;
            string project = Directory.GetCurrentDirectory();
            string defaults = BuildPresets.DefaultsText();
            return await Task.Run(() => Start(presetIds, contents, defaults, project, progress));
        }

        private static string Start(string[] presetIds, string template, string defaults, string project,
            IProgress<(float Fraction, string Label)> progress)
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
            string catalogPath = Path.Combine(project, BuildPresets.CatalogPath);
            if (!File.Exists(catalogPath))
            {
                using var catalogFile = new FileStream(catalogPath, FileMode.CreateNew);
                using var catalogWriter = new StreamWriter(catalogFile);
                catalogWriter.Write(defaults);
                throw new InvalidOperationException($"Created {BuildPresets.CatalogPath}. {CommitMessage}");
            }
            if (!File.Exists(workflowPath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(workflowPath));
                using var file = new FileStream(workflowPath, FileMode.CreateNew);
                using var writer = new StreamWriter(file);
                writer.Write(template.Replace("__MWM_PROJECT_PATH__", projectRelative));
                throw new InvalidOperationException($"Created {Workflow}. {CommitMessage}");
            }

            if (!File.ReadAllText(workflowPath).Contains("mwm-android-build-v2/"))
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
            progress.Report((0.35f, $"Verifying pushed commit {head.Substring(0, 12)}…"));
            string advertised = Git(root, "ls-remote", "--heads", url, upstream);
            if (advertised.Split('\t')[0] != head)
                throw new InvalidOperationException(CommitMessage);
            Git(root, "cat-file", "-e", $"HEAD:{Workflow}");
            string projectPrefix = projectRelative == "." ? "" : projectRelative + "/";
            Git(root, "cat-file", "-e", $"HEAD:{projectPrefix}{BuildPresets.CatalogPath}");
            string changed = Git(root, "status", "--porcelain", "--", Workflow, projectPrefix + "Assets",
                projectPrefix + "Packages", projectPrefix + "ProjectSettings");
            if (changed.Length != 0)
                throw new InvalidOperationException($"Build inputs differ from pushed commit {head.Substring(0, 12)}.\n{changed}");

            string selection = string.Join("+", presetIds);
            if (selection.Length > 240)
                throw new InvalidOperationException("Select fewer presets for this GitHub build.");
            string tag = $"mwm-android-build-v2/{selection}/{Guid.NewGuid():N}";
            Git(root, "check-ref-format", $"refs/tags/{tag}");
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
