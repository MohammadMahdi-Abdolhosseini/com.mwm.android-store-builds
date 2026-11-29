using System;
using System.Diagnostics;
using System.Globalization;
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
        [Serializable]
        private sealed class BuildIdentity
        {
            public string commit;
            public string runId;
            public string repository;
            public string filename;
            public string sha256;
        }

        private string artifact = "";
        private string keystore = "";
        private string alias = "";
        private string storePassword = "";
        private string keyPassword = "";
        private string repository = "";
        private string run = "";
        private string commit = "";
        private string message;
        private MessageType messageType;

        internal static void Open() => GetWindow<LocalArtifactSigningWindow>(true, "Sign Android Artifact");

        private void OnGUI()
        {
            DrawFile("Downloaded APK or AAB", ref artifact);
            DrawFile("Local keystore", ref keystore);
            alias = EditorGUILayout.TextField("Key alias", alias);
            storePassword = EditorGUILayout.PasswordField("Keystore password", storePassword);
            keyPassword = EditorGUILayout.PasswordField("Key password", keyPassword);
            repository = EditorGUILayout.TextField("Expected GitHub repository", repository);
            run = EditorGUILayout.TextField("Expected GitHub run ID", run);
            commit = EditorGUILayout.TextField("Expected commit SHA", commit);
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
                throw new InvalidOperationException("Select the downloaded artifact.");
            if (!Regex.IsMatch(repository, @"^[\w.-]+/[\w.-]+$") ||
                !Regex.IsMatch(run, @"^\d+$") || !Regex.IsMatch(commit, @"^[a-fA-F0-9]{40}$"))
                throw new InvalidOperationException("Enter the repository, run ID and full commit SHA from GitHub Actions.");
            var identity = JsonUtility.FromJson<BuildIdentity>(
                File.ReadAllText(Path.Combine(Path.GetDirectoryName(artifact), "build-identity.json")));
            using var stream = File.OpenRead(artifact);
            using var sha = SHA256.Create();
            string digest = BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
            stream.Close();
            if (identity == null || identity.runId != run ||
                !string.Equals(identity.repository, repository, StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(identity.commit, commit, StringComparison.OrdinalIgnoreCase) ||
                identity.filename != Path.GetFileName(artifact) ||
                !string.Equals(identity.sha256, digest, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The downloaded file does not match the expected run metadata.");

            string android = AndroidTools;
            string jdk = Path.Combine(android, "OpenJDK", "bin");
            string tools = Directory.GetDirectories(Path.Combine(android, "SDK", "build-tools"))
                .OrderByDescending(path => Version.TryParse(Path.GetFileName(path), out var version) ? version : new Version())
                .First(path => File.Exists(Path.Combine(path, "lib", "apksigner.jar")));
            string extension = Path.GetExtension(artifact).ToLowerInvariant();
            string stem = Path.GetFileNameWithoutExtension(artifact);
            const string unsignedSuffix = "-unsigned";
            if (!stem.EndsWith(unsignedSuffix, StringComparison.Ordinal))
                throw new InvalidOperationException("Select the unsigned artifact from the GitHub build.");
            string output = Path.Combine(Path.GetDirectoryName(artifact),
                stem.Substring(0, stem.Length - unsignedSuffix.Length) + "-release-signed" + extension);
            if (File.Exists(output))
                throw new IOException("A signed output already exists. Move it before signing again.");
            string candidate = output + ".tmp";
            try
            {
                if (extension == ".apk")
                {
                    string badging = Run(Executable(tools, "aapt"), false, "dump", "badging", artifact);
                    VerifyManifest(badging, "versionCode='", "versionName='", "name='");
                    string jar = Path.Combine(tools, "lib", "apksigner.jar");
                    string java = Executable(jdk, "java");
                    Run(java, true, "-jar", jar, "sign", "--ks", keystore, "--ks-key-alias", alias,
                        "--ks-pass", "env:MWM_STORE_PASSWORD", "--key-pass", "env:MWM_KEY_PASSWORD",
                        "--out", candidate, artifact);
                    string verified = Run(java, false, "-jar", jar, "verify", "--print-certs", candidate);
                    string fingerprint = Regex.Match(verified, @"certificate SHA-256 digest:\s*([a-fA-F0-9]+)").Groups[1].Value;
                    if (string.IsNullOrEmpty(fingerprint))
                        throw new InvalidOperationException("APK verification did not return a signing certificate.");
                    message = $"Signed with SHA-256 certificate {fingerprint}.";
                }
                else if (extension == ".aab")
                {
                    string bundletool = Directory.GetFiles(Path.Combine(android, "Tools"), "bundletool-all-*.jar").First();
                    string manifest = Run(Executable(jdk, "java"), false, "-jar", bundletool, "dump", "manifest",
                        "--bundle=" + artifact, "--module=base");
                    VerifyManifest(manifest, "android:versionCode=\"", "android:versionName=\"", "package=\"");
                    string jarsigner = Executable(jdk, "jarsigner");
                    Run(jarsigner, true, "-keystore", keystore, "-storepass:env", "MWM_STORE_PASSWORD",
                        "-keypass:env", "MWM_KEY_PASSWORD", "-signedjar", candidate, artifact, alias);
                    string verified = Run(jarsigner, false, "-J-Duser.language=en", "-verify", candidate);
                    if (!verified.Contains("jar verified."))
                        throw new InvalidOperationException("AAB signature verification failed.");
                    message = $"Signed with SHA-256 certificate {Certificate(jdk)}.";
                }
                else throw new InvalidOperationException("Select an APK or AAB.");
                File.Move(candidate, output);
                message += $" Saved to {output}";
            }
            finally
            {
                if (File.Exists(candidate))
                    File.Delete(candidate);
            }
        }

        private static string Executable(string folder, string name) =>
            Path.Combine(folder, Application.platform == RuntimePlatform.WindowsEditor ? name + ".exe" : name);

        private static void VerifyManifest(string manifest, string versionCodePrefix, string versionPrefix, string idPrefix)
        {
            string code = PlayerSettings.Android.bundleVersionCode.ToString(CultureInfo.InvariantCulture);
            string id = PlayerSettings.GetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android);
            bool Matches(string prefix, string value) => manifest.Contains(prefix + value + prefix.Last());
            if (!Matches(idPrefix, id) || !Matches(versionPrefix, PlayerSettings.bundleVersion) ||
                !Matches(versionCodePrefix, code))
                throw new InvalidOperationException("The artifact package ID, version, or version code differs from this project.");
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
