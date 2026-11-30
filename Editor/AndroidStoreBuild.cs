using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace Mwm.AndroidStoreBuilds
{
    public static class AndroidStoreBuild
    {
        public static void BuildFromCommandLine()
        {
            string preset = RequiredEnvironment("MWM_ANDROID_PRESET");
            Build(BuildPresets.Get(preset), RequiredEnvironment("MWM_ANDROID_OUTPUT"), true);
        }

        public static void BuildLocalFromCommandLine()
        {
            if (!UnityEngine.Application.isBatchMode)
                throw new BuildFailedException("Run the local build worker in Unity batch mode.");

            PlayerSettings.Android.keystoreName = Environment.GetEnvironmentVariable("MWM_ANDROID_KEYSTORE") ?? "";
            PlayerSettings.Android.keyaliasName = Environment.GetEnvironmentVariable("MWM_ANDROID_KEY_ALIAS") ?? "";
            PlayerSettings.Android.keystorePass = Environment.GetEnvironmentVariable("MWM_ANDROID_STORE_PASSWORD") ?? "";
            PlayerSettings.Android.keyaliasPass = Environment.GetEnvironmentVariable("MWM_ANDROID_KEY_PASSWORD") ?? "";

            Build(BuildPresets.Get(RequiredEnvironment("MWM_ANDROID_PRESET")),
                RequiredEnvironment("MWM_ANDROID_OUTPUT"), false,
                cleanBuild: Environment.GetEnvironmentVariable("MWM_ANDROID_CLEAN_BUILD") == "1");
        }

        internal static bool HasLocalKeystore =>
            !string.IsNullOrWhiteSpace(PlayerSettings.Android.keystoreName);

        internal static string LocalSigningSuffix => HasLocalKeystore ? "" : "-debug-signed";

        internal static bool UnsignedBuild { get; private set; }

        public static void BuildUnsignedFromCommandLine()
        {
            var args = Environment.GetCommandLineArgs();
            int index = Array.IndexOf(args, "-mwmPreset");
            if (index < 0 || index + 1 == args.Length)
                throw new BuildFailedException("Pass -mwmPreset followed by a store preset.");
            UnsignedBuild = true;
            try
            {
                Build(BuildPresets.Get(args[index + 1]), Path.GetFullPath("Builds/MwmUnsigned"), false);
            }
            finally
            {
                UnsignedBuild = false;
            }
        }

        internal static void Build(BuildPreset preset, string folder, bool releaseSigning, bool cleanBuild = true)
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Switch the active Unity build target to Android.");

            if (string.IsNullOrWhiteSpace(PlayerSettings.bundleVersion) || PlayerSettings.Android.bundleVersionCode <= 0)
                throw new BuildFailedException("Set a version and a positive Android version code in Player Settings.");

            var scenes = EditorBuildSettings.scenes.Where(item => item.enabled).Select(item => item.path).ToArray();
            if (scenes.Length == 0)
                throw new BuildFailedException("Enable at least one Android build scene.");

            const string storeVariable = "MWM_ANDROID_STORE";
            string oldStore = Environment.GetEnvironmentVariable(storeVariable);
            var oldArchitectures = PlayerSettings.Android.targetArchitectures;
            var oldBackend = PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android);
            bool oldBundle = EditorUserBuildSettings.buildAppBundle;
            bool oldExport = EditorUserBuildSettings.exportAsGoogleAndroidProject;
            bool oldSplit = PlayerSettings.Android.buildApkPerCpuArchitecture;
            bool oldSigning = PlayerSettings.Android.useCustomKeystore;
            string oldKeystore = PlayerSettings.Android.keystoreName;
            string oldAlias = PlayerSettings.Android.keyaliasName;
            string oldPassword = PlayerSettings.Android.keystorePass;
            string oldAliasPassword = PlayerSettings.Android.keyaliasPass;
            string suffix = UnsignedBuild ? "-unsigned" : releaseSigning ? "" : LocalSigningSuffix;
            string output = Path.Combine(Path.GetFullPath(folder), StoreBuildSettings.instance.FileName(preset, suffix));
            if (File.Exists(output))
                throw new BuildFailedException($"An artifact already exists at {output}.");
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            try
            {
                var defines = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android).Split(';');
                if (defines.Contains(preset.Store == "bazaar" ? "STORE_MYKET" : "STORE_BAZAAR"))
                    throw new BuildFailedException("Remove the conflicting Android store scripting symbol from Player Settings.");

                Environment.SetEnvironmentVariable(storeVariable, preset.Store);
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.Android.targetArchitectures = preset.Architectures;
                PlayerSettings.Android.buildApkPerCpuArchitecture = false;
                EditorUserBuildSettings.buildAppBundle = preset.Bundle;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = false;
                PlayerSettings.Android.useCustomKeystore = !UnsignedBuild && (releaseSigning || HasLocalKeystore);
                if (releaseSigning)
                {
                    PlayerSettings.Android.keystoreName = RequiredEnvironment("MWM_ANDROID_KEYSTORE");
                    PlayerSettings.Android.keyaliasName = RequiredEnvironment("MWM_ANDROID_KEY_ALIAS");
                    PlayerSettings.Android.keystorePass = RequiredEnvironment("MWM_ANDROID_STORE_PASSWORD");
                    PlayerSettings.Android.keyaliasPass = RequiredEnvironment("MWM_ANDROID_KEY_PASSWORD");
                }

                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    target = BuildTarget.Android,
                    scenes = scenes,
                    locationPathName = output,
                    options = !UnsignedBuild && cleanBuild ? BuildOptions.CleanBuildCache : BuildOptions.None,
                    extraScriptingDefines = new[] { preset.Store == "bazaar" ? "STORE_BAZAAR" : "STORE_MYKET" }
                });
                if (report.summary.result == BuildResult.Cancelled && !releaseSigning && !UnsignedBuild)
                    throw new OperationCanceledException();
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException($"{preset.Label} failed with {report.summary.result}.");

                VerifyArchitectures(output, preset);
                if (releaseSigning)
                    VerifyBilling(output, preset);
            }
            finally
            {
                Environment.SetEnvironmentVariable(storeVariable, oldStore);
                PlayerSettings.Android.targetArchitectures = oldArchitectures;
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, oldBackend);
                EditorUserBuildSettings.buildAppBundle = oldBundle;
                EditorUserBuildSettings.exportAsGoogleAndroidProject = oldExport;
                PlayerSettings.Android.buildApkPerCpuArchitecture = oldSplit;
                PlayerSettings.Android.useCustomKeystore = oldSigning;
                PlayerSettings.Android.keystoreName = oldKeystore;
                PlayerSettings.Android.keyaliasName = oldAlias;
                PlayerSettings.Android.keystorePass = oldPassword;
                PlayerSettings.Android.keyaliasPass = oldAliasPassword;
            }
        }

        private static void VerifyBilling(string path, BuildPreset preset)
        {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath(
                "Packages/com.mwm.android-store-builds/Editor/Verify-AndroidStoreArtifact.ps1");
            if (package == null)
                throw new BuildFailedException("Could not locate the Android artifact verifier.");
            var installed = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
            string billing = installed.Any(entry => entry.name == "com.mwm.purchases." + preset.Store)
                ? preset.Store : "none";
            using var process = new System.Diagnostics.Process
            {
                StartInfo = new System.Diagnostics.ProcessStartInfo("pwsh") { UseShellExecute = false, CreateNoWindow = true }
            };
            string tools = Path.Combine(EditorApplication.applicationContentsPath, "PlaybackEngines", "AndroidPlayer");
            process.StartInfo.EnvironmentVariables["JAVA_HOME"] = Path.Combine(tools, "OpenJDK");
            var script = Path.Combine(package.resolvedPath, "Editor", "Verify-AndroidStoreArtifact.ps1");
            foreach (string argument in new[] { "-NoProfile", "-File", script, "-Store", preset.Store,
                "-Billing", billing, "-Artifact", path, "-AndroidTools", tools })
                process.StartInfo.ArgumentList.Add(argument);
            process.Start();
            process.WaitForExit();
            if (process.ExitCode != 0)
                throw new BuildFailedException($"Android artifact billing verification failed with exit code {process.ExitCode}.");
        }

        private static void VerifyArchitectures(string path, BuildPreset preset)
        {
            using var file = File.OpenRead(path);
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            string prefix = preset.Bundle ? "base/lib/" : "lib/";
            var actual = archive.Entries.Where(entry => entry.FullName.StartsWith(prefix, StringComparison.Ordinal)
                    && entry.Name.EndsWith(".so", StringComparison.Ordinal))
                .Select(entry => entry.FullName.Substring(prefix.Length).Split('/')[0]).ToHashSet();
            var expected = new[] { (AndroidArchitecture.ARM64, "arm64-v8a"), (AndroidArchitecture.ARMv7, "armeabi-v7a") }
                .Where(pair => (preset.Architectures & pair.Item1) != 0).Select(pair => pair.Item2);
            if (!actual.SetEquals(expected))
                throw new BuildFailedException($"{preset.Label} contains unexpected ABIs: {string.Join(", ", actual)}.");
        }

        private static string RequiredEnvironment(string name)
        {
            string value = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(value) ? throw new BuildFailedException($"Set {name} before building.") : value;
        }
    }
}
