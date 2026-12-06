using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Mwm.AndroidStoreBuilds
{
    internal sealed class LocalArtifactSigningWindow : EditorWindow
    {
        private string artifact = "";
        private string presetId = "";
        private string expectedCommit = "";
        private string keystore = "";
        private string alias = "";
        private string storePassword = "";
        private string keyPassword = "";
        private string message;
        private MessageType messageType;

        internal static void Open() => GetWindow<LocalArtifactSigningWindow>(true, "Android Signing Tools");

        private void OnGUI()
        {
            DrawFile("Unsigned APK or AAB", ref artifact);
            presetId = EditorGUILayout.TextField("Expected preset ID", presetId);
            expectedCommit = EditorGUILayout.TextField("Expected Git commit", expectedCommit);
            DrawFile("Local keystore", ref keystore);
            alias = EditorGUILayout.TextField("Key alias", alias);
            storePassword = EditorGUILayout.PasswordField("Keystore password", storePassword);
            keyPassword = EditorGUILayout.PasswordField("Key password", keyPassword);
            bool verifyKey = GUILayout.Button("Verify Keystore");
            bool signArtifact = GUILayout.Button("Sign and Verify");
            if (verifyKey || signArtifact)
            {
                try
                {
                    if (verifyKey) VerifyKey();
                    else Sign();
                    messageType = MessageType.Info;
                }
                catch (Exception error)
                {
                    message = error.Message;
                    messageType = MessageType.Error;
                }
                finally
                {
                    storePassword = "";
                    keyPassword = "";
                }
            }
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, messageType);
        }

        private static void DrawFile(string label, ref string path)
        {
            using var row = new EditorGUILayout.HorizontalScope();
            path = EditorGUILayout.TextField(label, path);
            if (!GUILayout.Button("Browse", GUILayout.Width(70)))
                return;
            string selected = EditorUtility.OpenFilePanel(label, "", "");
            if (!string.IsNullOrEmpty(selected))
                path = selected;
        }

        private static string AndroidTools => Path.Combine(EditorApplication.applicationContentsPath,
            "PlaybackEngines", "AndroidPlayer");

        private void ValidateKeyInputs()
        {
            if (!File.Exists(keystore) || string.IsNullOrWhiteSpace(alias) ||
                string.IsNullOrEmpty(storePassword) || string.IsNullOrEmpty(keyPassword))
                throw new InvalidOperationException("Select the keystore and enter the alias and passwords.");
        }

        private void VerifyKey()
        {
            ValidateKeyInputs();
            string jdk = Path.Combine(AndroidTools, "OpenJDK", "bin");
            string file = Path.Combine(Path.GetTempPath(), $"mwm-signing-{Guid.NewGuid():N}.jar");
            try
            {
                using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
                {
                    using var writer = new StreamWriter(zip.CreateEntry("signing-check.txt").Open());
                    writer.Write("MWM signing check");
                }
                string jarsigner = Executable(jdk, "jarsigner");
                Run(jarsigner, true, "-keystore", keystore, "-storepass:env", "MWM_STORE_PASSWORD",
                    "-keypass:env", "MWM_KEY_PASSWORD", file, alias);
                string verified = Run(jarsigner, false, "-J-Duser.language=en", "-verify", file);
                if (!verified.Contains("jar verified."))
                    throw new InvalidOperationException("The signature check failed.");
                message = $"Keystore verified. SHA-256 certificate {Certificate(jdk)}.";
            }
            finally
            {
                if (File.Exists(file))
                    File.Delete(file);
            }
        }

        private string Certificate(string jdk)
        {
            string certificate = Run(Executable(jdk, "keytool"), true, "-J-Duser.language=en", "-list", "-v",
                "-keystore", keystore, "-alias", alias, "-storepass:env", "MWM_STORE_PASSWORD");
            string fingerprint = Regex.Match(certificate, @"SHA256:\s*([a-fA-F0-9:]+)").Groups[1].Value;
            if (string.IsNullOrEmpty(fingerprint))
                throw new InvalidOperationException("Could not read the signing certificate.");
            return fingerprint;
        }

        private void Sign()
        {
            ValidateKeyInputs();
            if (!File.Exists(artifact))
                throw new InvalidOperationException("Select an unsigned APK or AAB.");
            string android = AndroidTools;
            string jdk = Path.Combine(android, "OpenJDK", "bin");
            var preset = BuildPresets.Get(presetId.Trim());
            VerifyIdentity(preset);
            AndroidStoreBuild.VerifyArtifact(artifact, preset, signed: false);
            string expectedCertificate = Certificate(jdk).Replace(":", "");
            string tools = Directory.GetDirectories(Path.Combine(android, "SDK", "build-tools"))
                .OrderByDescending(path => Version.TryParse(Path.GetFileName(path), out var version) ? version : new Version())
                .First(path => File.Exists(Path.Combine(path, "lib", "apksigner.jar")));
            string extension = Path.GetExtension(artifact).ToLowerInvariant();
            string stem = Path.GetFileNameWithoutExtension(artifact);
            const string unsignedSuffix = "-unsigned";
            if (!stem.EndsWith(unsignedSuffix, StringComparison.Ordinal))
                throw new InvalidOperationException("Select an artifact with the -unsigned filename suffix.");
            string output = Path.Combine(Path.GetDirectoryName(artifact),
                stem.Substring(0, stem.Length - unsignedSuffix.Length) + extension);
            if (File.Exists(output))
                throw new IOException("A signed output already exists. Move it before signing again.");
            string candidate = Path.Combine(Path.GetDirectoryName(output), $".mwm-sign-{Guid.NewGuid():N}{extension}");
            try
            {
                if (extension == ".apk")
                {
                    string jar = Path.Combine(tools, "lib", "apksigner.jar");
                    string java = Executable(jdk, "java");
                    Run(java, true, "-jar", jar, "sign", "--ks", keystore, "--ks-key-alias", alias,
                        "--ks-pass", "env:MWM_STORE_PASSWORD", "--key-pass", "env:MWM_KEY_PASSWORD",
                        "--out", candidate, artifact);
                }
                else if (extension == ".aab")
                {
                    string jarsigner = Executable(jdk, "jarsigner");
                    Run(jarsigner, true, "-keystore", keystore, "-storepass:env", "MWM_STORE_PASSWORD",
                        "-keypass:env", "MWM_KEY_PASSWORD", "-signedjar", candidate, artifact, alias);
                }
                else throw new InvalidOperationException("Select an APK or AAB.");
                VerifyIdentity(preset);
                AndroidStoreBuild.VerifyArtifact(candidate, preset, signed: true, expectedCertificate);
                File.Move(candidate, output);
                message = $"Signed with SHA-256 certificate {expectedCertificate}. Saved to {output}";
            }
            finally
            {
                if (File.Exists(candidate))
                    File.Delete(candidate);
            }
        }

        private static string Executable(string folder, string name) =>
            Path.Combine(folder, Application.platform == RuntimePlatform.WindowsEditor ? name + ".exe" : name);

        [Serializable]
        private sealed class BuildIdentity
        {
            public string commit;
            public string preset;
            public string filename;
            public string sha256;
            public AndroidStoreBuild.BuildContext context;
        }

        private void VerifyIdentity(BuildPreset preset)
        {
            string commit = expectedCommit.Trim();
            if (!Regex.IsMatch(commit, @"\A[0-9a-fA-F]{40}\z"))
                throw new InvalidOperationException("Enter the full Git commit from the intended Actions run.");
            string identityPath = Path.Combine(Path.GetDirectoryName(artifact), "build-identity.json");
            if (!File.Exists(identityPath))
                throw new InvalidOperationException("Keep build-identity.json beside the extracted artifact.");
            var identity = JsonUtility.FromJson<BuildIdentity>(File.ReadAllText(identityPath));
            if (identity?.context == null || !string.Equals(identity.commit, commit, StringComparison.OrdinalIgnoreCase) ||
                identity.preset != preset.Id || identity.context.preset != preset.Id || identity.context.store != preset.Store ||
                identity.filename != Path.GetFileName(artifact) || identity.context.version != PlayerSettings.bundleVersion ||
                identity.context.versionCode != PlayerSettings.Android.bundleVersionCode ||
                identity.context.applicationId != PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android) ||
                identity.context.scenes == null || !identity.context.scenes.SequenceEqual(
                    EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path)) ||
                identity.context.scriptingDefines == null || preset.ScriptingDefines.Except(identity.context.scriptingDefines).Any())
                throw new InvalidOperationException("The artifact identity differs from the intended commit, preset, or game settings.");

            using var source = File.OpenRead(artifact);
            using var sha256 = SHA256.Create();
            string digest = BitConverter.ToString(sha256.ComputeHash(source)).Replace("-", "");
            if (!string.Equals(digest, identity.sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The artifact SHA-256 differs from build-identity.json.");
        }

        private string Run(string executable, bool credentials, params string[] args)
        {
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(executable)
                {
                    UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
                    CreateNoWindow = true
                }
            };
            foreach (var arg in args)
                process.StartInfo.ArgumentList.Add(arg);
            if (credentials)
            {
                process.StartInfo.EnvironmentVariables["MWM_STORE_PASSWORD"] = storePassword;
                process.StartInfo.EnvironmentVariables["MWM_KEY_PASSWORD"] = keyPassword;
            }
            process.Start();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var stderr = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            _ = stderr.GetAwaiter().GetResult();
            if (process.ExitCode != 0)
                throw new InvalidOperationException($"{Path.GetFileName(executable)} failed. Check the artifact, signing key, and alias.");
            return stdout.GetAwaiter().GetResult();
        }
    }
}
