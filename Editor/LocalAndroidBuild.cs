using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.PackageManager;
using UnityEngine;

namespace Mwm.AndroidStoreBuilds
{
    internal static class LocalAndroidBuild
    {
        private const string SnapshotPrefix = ".mwm-android-build-";

        internal static async Task RunAsync(BuildPreset[] presets, string outputFolder,
            IProgress<(float Fraction, string Label)> progress, IProgress<string> logPath,
            CancellationToken cancellation)
        {
            string project = Path.GetFullPath(Directory.GetCurrentDirectory());
            string parent = Path.GetFullPath(Path.GetTempPath());
            string id = Guid.NewGuid().ToString("N");
            string snapshot = Path.Combine(parent, SnapshotPrefix + id);
            string output = Path.GetFullPath(outputFolder);
            string staging = Path.Combine(output, SnapshotPrefix + id);
            string editor = EditorApplication.applicationPath;
            bool windows = Application.platform == RuntimePlatform.WindowsEditor;
            var settings = StoreBuildSettings.instance;
            var filenames = presets.Select(preset => settings.FileName(preset, AndroidStoreBuild.LocalSigningSuffix)).ToArray();
            string keystore = PlayerSettings.Android.keystoreName;
            if (!string.IsNullOrWhiteSpace(keystore) && !Path.IsPathRooted(keystore))
            {
                string projectKey = Path.GetFullPath(Path.Combine(project, keystore));
                if (File.Exists(projectKey))
                    keystore = projectKey;
            }
            string alias = PlayerSettings.Android.keyaliasName;
            string keystorePassword = PlayerSettings.Android.keystorePass;
            string aliasPassword = PlayerSettings.Android.keyaliasPass;
            var resolvedPackages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages()
                .Where(package => package.source != PackageSource.BuiltIn && package.source != PackageSource.Embedded)
                .Select(package => (Name: package.name, Path: package.resolvedPath))
                .ToArray();

            await Task.Run(() =>
            {
                string logs = Path.Combine(project, "Logs", "MwmAndroidBuilds");
                bool snapshotCreated = false;
                bool stagingCreated = false;
                try
                {
                    cancellation.ThrowIfCancellationRequested();
                    foreach (string filename in filenames)
                        if (File.Exists(Path.Combine(output, filename)))
                            throw new IOException($"An artifact already exists at {Path.Combine(output, filename)}.");

                    progress.Report((0, "Preparing a temporary Unity project..."));
                    Directory.CreateDirectory(snapshot);
                    snapshotCreated = true;
                    foreach (string folder in new[] { "Assets", "Packages", "ProjectSettings" })
                        CopyDirectory(Path.Combine(project, folder), Path.Combine(snapshot, folder), cancellation);
                    // Embedded packages override the original Git and registry references in the manifest.
                    // Include indirect dependencies so their resolution also stays local to the worker.
                    foreach (var package in resolvedPackages)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        if (string.IsNullOrEmpty(package.Path) || !File.Exists(Path.Combine(package.Path, "package.json")))
                            throw new IOException($"Resolved package {package.Name} is missing from disk. Resolve the project packages in Unity before building offline.");

                        progress.Report((0, $"Copying resolved package {package.Name}..."));
                        string destination = Path.Combine(snapshot, "Packages", package.Name);
                        CopyDirectory(package.Path, destination, cancellation);
                    }

                    Directory.CreateDirectory(logs);
                    Directory.CreateDirectory(staging);
                    stagingCreated = true;
                    for (int i = 0; i < presets.Length; i++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var preset = presets[i];
                        string log = Path.Combine(logs, $"{id}-{preset.Id}.log");
                        progress.Report(((float)i / presets.Length, $"Building {i + 1} of {presets.Length}: {preset.Label}"));
                        logPath.Report(log);
                        var start = new ProcessStartInfo(editor)
                        {
                            WorkingDirectory = snapshot,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        };
                        foreach (string arg in new[] { "-batchmode", "-nographics", "-quit", "-projectPath", snapshot,
                            "-buildTarget", "Android", "-executeMethod", "Mwm.AndroidStoreBuilds.AndroidStoreBuild.BuildLocalFromCommandLine",
                            "-logFile", log })
                            start.ArgumentList.Add(arg);
                        start.EnvironmentVariables["MWM_ANDROID_PRESET"] = preset.Id;
                        start.EnvironmentVariables["MWM_ANDROID_OUTPUT"] = staging;
                        start.EnvironmentVariables["MWM_ANDROID_KEYSTORE"] = keystore ?? "";
                        start.EnvironmentVariables["MWM_ANDROID_KEY_ALIAS"] = alias ?? "";
                        start.EnvironmentVariables["MWM_ANDROID_STORE_PASSWORD"] = keystorePassword ?? "";
                        start.EnvironmentVariables["MWM_ANDROID_KEY_PASSWORD"] = aliasPassword ?? "";

                        using var process = Process.Start(start);
                        using var stop = cancellation.Register(() => StopWorker(process, windows));
                        process.WaitForExit();
                        cancellation.ThrowIfCancellationRequested();
                        string artifact = Path.Combine(staging, filenames[i]);
                        if (process.ExitCode != 0 || !File.Exists(artifact))
                            throw new InvalidOperationException($"{preset.Label} failed (Unity exit code {process.ExitCode}). See {log}");
                        File.Move(artifact, Path.Combine(output, filenames[i]));
                    }
                }
                finally
                {
                    if (stagingCreated)
                        DeleteBuildFolder(output, staging);
                    if (snapshotCreated)
                        DeleteBuildFolder(parent, snapshot);
                }
            }, cancellation);
        }

        private static void StopWorker(Process process, bool windows)
        {
            try
            {
                if (process.HasExited)
                    return;
                if (windows)
                {
                    var start = new ProcessStartInfo("taskkill.exe")
                    {
                        UseShellExecute = false,
                        CreateNoWindow = true
                    };
                    foreach (string argument in new[] { "/PID", process.Id.ToString(), "/T", "/F" })
                        start.ArgumentList.Add(argument);
                    using var stop = Process.Start(start);
                    stop.WaitForExit();
                }
                if (!process.HasExited)
                    process.Kill();
            }
            catch (InvalidOperationException) when (process.HasExited) { }
        }

        private static void CopyDirectory(string source, string destination, CancellationToken cancellation)
        {
            cancellation.ThrowIfCancellationRequested();
            if ((File.GetAttributes(source) & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"The local build snapshot cannot copy a linked directory: {source}");
            Directory.CreateDirectory(destination);
            foreach (string file in Directory.EnumerateFiles(source))
            {
                cancellation.ThrowIfCancellationRequested();
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            }
            foreach (string directory in Directory.EnumerateDirectories(source))
            {
                string name = Path.GetFileName(directory);
                if (name != ".git")
                    CopyDirectory(directory, Path.Combine(destination, name), cancellation);
            }
        }

        private static void DeleteBuildFolder(string parent, string folder)
        {
            string fullPath = Path.GetFullPath(folder);
            if (Path.GetDirectoryName(fullPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) ==
                Path.GetFullPath(parent).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) &&
                Path.GetFileName(fullPath).StartsWith(SnapshotPrefix, StringComparison.Ordinal))
            {
                try { Directory.Delete(fullPath, recursive: true); }
                catch (IOException error) { UnityEngine.Debug.LogWarning(error.Message); }
                catch (UnauthorizedAccessException error) { UnityEngine.Debug.LogWarning(error.Message); }
            }
        }
    }
}
