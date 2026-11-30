using System;
using System.Collections.Generic;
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

        internal static async Task RunAsync(BuildPreset[] presets, string outputFolder, bool cleanBuild,
            IProgress<(float Fraction, string Label)> progress, IProgress<string> logPath,
            IProgress<(string Label, TimeSpan Elapsed, string Outcome)> completed,
            CancellationToken cancellation)
        {
            string project = Path.GetFullPath(Directory.GetCurrentDirectory());
            string workerRoot = Path.Combine(project, "Library", "MwmAndroidWorker");
            string unityVersion = Application.unityVersion;
            string id = Guid.NewGuid().ToString("N");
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
                bool stagingCreated = false;
                try
                {
                    cancellation.ThrowIfCancellationRequested();
                    foreach (string filename in filenames)
                        if (File.Exists(Path.Combine(output, filename)))
                            throw new IOException($"An artifact already exists at {Path.Combine(output, filename)}.");

                    progress.Report((0, "Preparing the background Unity project..."));
                    Directory.CreateDirectory(workerRoot);
                    BuildWorkerFiles.CheckDirectory(workerRoot);
                    using var workerLock = new FileStream(Path.Combine(workerRoot, "worker.lock"),
                        FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                    var syncedStores = new HashSet<string>(StringComparer.Ordinal);
                    Directory.CreateDirectory(logs);
                    Directory.CreateDirectory(staging);
                    stagingCreated = true;
                    for (int i = 0; i < presets.Length; i++)
                    {
                        cancellation.ThrowIfCancellationRequested();
                        var preset = presets[i];
                        var stopwatch = Stopwatch.StartNew();
                        string outcome = "Failed";
                        try
                        {
                            // Unity reuses generated Gradle files. Bazaar and Myket must never share them.
                            string snapshot = Path.Combine(workerRoot, preset.Store, unityVersion);
                            if (syncedStores.Add(preset.Store))
                            {
                                Directory.CreateDirectory(Path.Combine(workerRoot, preset.Store));
                                BuildWorkerFiles.CheckDirectory(Path.Combine(workerRoot, preset.Store));
                                SyncWorker(project, snapshot, resolvedPackages, (float)i / presets.Length, progress, cancellation);
                            }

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
                            start.EnvironmentVariables["MWM_ANDROID_CLEAN_BUILD"] = cleanBuild ? "1" : "0";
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
                                throw new InvalidOperationException($"{preset.Label} failed (Unity exit code {process.ExitCode}).\n" +
                                    (BuildLogErrors.Read(log) ?? $"Unity did not report a specific error. Log: {log}"));
                            File.Move(artifact, Path.Combine(output, filenames[i]));
                            outcome = "Succeeded";
                        }
                        catch (OperationCanceledException)
                        {
                            outcome = "Canceled";
                            throw;
                        }
                        finally
                        {
                            completed.Report((preset.Label, stopwatch.Elapsed, outcome));
                        }
                    }
                }
                finally
                {
                    if (stagingCreated)
                        DeleteBuildFolder(output, staging);
                }
            }, cancellation);
        }

        private static void SyncWorker(string project, string snapshot, (string Name, string Path)[] resolvedPackages,
            float fraction, IProgress<(float Fraction, string Label)> progress, CancellationToken cancellation)
        {
            progress.Report((fraction, "Syncing the background Unity project..."));
            Directory.CreateDirectory(snapshot);
            BuildWorkerFiles.CheckDirectory(snapshot);
            string unityLockPath = Path.Combine(snapshot, "Temp", "UnityLockfile");
            if (File.Exists(unityLockPath))
            {
                using var unityLock = File.Open(unityLockPath, FileMode.Open, FileAccess.Read, FileShare.None);
            }
            foreach (string folder in new[] { "Assets", "ProjectSettings" })
                BuildWorkerFiles.Sync(Path.Combine(project, folder), Path.Combine(snapshot, folder), cancellation);

            var packageFolders = resolvedPackages.Select(package => package.Name)
                .Append("packages-lock.json").ToArray();
            BuildWorkerFiles.Sync(Path.Combine(project, "Packages"), Path.Combine(snapshot, "Packages"),
                cancellation, packageFolders);
            // Embedded packages override the original Git and registry references in the manifest.
            // Include indirect dependencies so their resolution also stays local to the worker.
            foreach (var package in resolvedPackages)
            {
                cancellation.ThrowIfCancellationRequested();
                if (string.IsNullOrEmpty(package.Path) || !File.Exists(Path.Combine(package.Path, "package.json")))
                    throw new IOException($"Resolved package {package.Name} is missing from disk. Resolve the project packages in Unity before building offline.");

                progress.Report((fraction, $"Copying resolved package {package.Name}..."));
                string destination = Path.Combine(snapshot, "Packages", package.Name);
                BuildWorkerFiles.Sync(package.Path, destination, cancellation);
            }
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
