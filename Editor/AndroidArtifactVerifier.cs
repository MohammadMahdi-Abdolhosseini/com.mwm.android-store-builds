using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Build;

namespace Mwm.AndroidStoreBuilds
{
    internal static class AndroidArtifactVerifier
    {
        private static readonly string Tools = Path.Combine(EditorApplication.applicationContentsPath,
            "PlaybackEngines", "AndroidPlayer");
        private static readonly string Jdk = Path.Combine(Tools, "OpenJDK", "bin");
        private static readonly string Java = Executable(Jdk, "java");

        internal static void Verify(string path, bool bundle, bool signed, string certificate,
            IReadOnlyList<AndroidStoreBuild.BillingRule> rules)
        {
            string buildTools = Directory.GetDirectories(Path.Combine(Tools, "SDK", "build-tools"))
                .Where(folder => File.Exists(Executable(folder, "aapt")))
                .OrderByDescending(folder => Version.TryParse(Path.GetFileName(folder), out var version) ? version : new Version())
                .First();
            using var archive = ZipFile.OpenRead(path);
            if (signed && certificate == null && PlayerSettings.Android.useCustomKeystore)
                certificate = ReadKeystoreCertificate();

            string[] identity;
            string[] permissions;
            if (bundle)
            {
                string bundletool = Directory.GetFiles(Path.Combine(Tools, "Tools"), "bundletool-all-*.jar").First();
                var manifest = XElement.Parse(Run(Java, "-jar", bundletool, "dump", "manifest",
                    "--bundle=" + path, "--module=base"));
                XNamespace android = "http://schemas.android.com/apk/res/android";
                identity = new[] { (string)manifest.Attribute("package"), (string)manifest.Attribute(android + "versionCode"),
                    (string)manifest.Attribute(android + "versionName") };
                permissions = manifest.Elements().Where(element => element.Name.LocalName.StartsWith("uses-permission",
                        StringComparison.Ordinal))
                    .Select(element => (string)element.Attribute(android + "name")).ToArray();
                if (signed)
                {
                    if (!Regex.IsMatch(Run(Executable(Jdk, "jarsigner"), "-J-Duser.language=en", "-verify", path),
                        @"(?m)^jar verified\.\r?$"))
                        throw new BuildFailedException("AAB signature verification failed.");
                    if (certificate != null)
                        RequireCertificate(certificate, Fingerprint(Run(Executable(Jdk, "keytool"),
                            "-J-Duser.language=en", "-printcert", "-jarfile", path)));
                }
                else if (archive.Entries.Any(entry => Regex.IsMatch(entry.FullName, @"^META-INF/[^/]+\.(SF|RSA|DSA|EC)$",
                    RegexOptions.IgnoreCase)))
                    throw new BuildFailedException("Expected an unsigned AAB.");
            }
            else
            {
                string[] verifyArgs = { "-jar", Path.Combine(buildTools, "lib", "apksigner.jar"),
                    "verify", "--print-certs", path };
                var verification = RunTool(Java, verifyArgs);
                if (signed && verification.ExitCode != 0)
                    throw new BuildFailedException("APK signature verification failed.");
                if (!signed && (verification.ExitCode == 0 ||
                        !(verification.Output + verification.Error).Contains("Missing META-INF/MANIFEST.MF")))
                    throw new BuildFailedException("Expected an unsigned APK.");
                if (signed && certificate != null)
                    RequireCertificate(certificate, Regex.Match(verification.Output,
                        @"certificate SHA-256 digest:\s*([0-9a-fA-F]+)").Groups[1].Value);

                string badging = Run(Executable(buildTools, "aapt"), "dump", "badging", path);
                var package = Regex.Match(badging, @"(?m)^package: name='([^']+)' versionCode='([^']+)' versionName='([^']*)'");
                identity = package.Groups.Cast<Group>().Skip(1).Select(group => group.Value).ToArray();
                permissions = Regex.Matches(badging, @"(?m)^uses-permission(?:-sdk-\d+)?: name='([^']+)'")
                    .Cast<Match>().Select(match => match.Groups[1].Value).ToArray();
            }

            var expectedIdentity = new[] { PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android),
                PlayerSettings.Android.bundleVersionCode.ToString(CultureInfo.InvariantCulture), PlayerSettings.bundleVersion };
            if (!identity.SequenceEqual(expectedIdentity))
                throw new BuildFailedException("Android application ID, version, or version code differs from the build settings.");
            if (rules.Count != 0)
                VerifyBilling(archive, Executable(buildTools, "dexdump"), permissions, rules);
        }

        private static void VerifyBilling(ZipArchive archive, string dexdump, string[] permissions,
            IReadOnlyList<AndroidStoreBuild.BillingRule> rules)
        {
            var entries = archive.Entries.Where(entry => Regex.IsMatch(entry.FullName, @"^(?:[^/]+/dex/)?classes\d*\.dex$")).ToArray();
            if (entries.Length == 0)
                throw new BuildFailedException("The Android artifact contains no DEX code.");
            string temporary = Path.GetTempFileName();
            try
            {
                var classes = new StringBuilder();
                foreach (var entry in entries)
                {
                    entry.ExtractToFile(temporary, overwrite: true);
                    foreach (Match match in Regex.Matches(Run(dexdump, "-l", "plain", temporary),
                        @"(?m)^\s*Class descriptor\s*:\s*'([^']+)'"))
                        classes.AppendLine(match.Groups[1].Value);
                }
                string descriptors = classes.ToString();
                foreach (var rule in rules)
                {
                    if (rule.dex.Any(marker => descriptors.Contains(marker) != rule.expected) ||
                        rule.permissions.Any(permission => permissions.Contains(permission) != rule.expected))
                        throw new BuildFailedException($"Unexpected billing SDK classes or permissions for '{rule.id}'.");
                }
            }
            finally
            {
                File.Delete(temporary);
            }
        }

        private static string ReadKeystoreCertificate()
        {
            const string passwordVariable = "MWM_ARTIFACT_VERIFY_STORE_PASSWORD";
            string[] args = { "-J-Duser.language=en", "-list", "-v", "-keystore", PlayerSettings.Android.keystoreName,
                "-alias", PlayerSettings.Android.keyaliasName, "-storepass:env", passwordVariable };
            var result = RunTool(Executable(Jdk, "keytool"), args, passwordVariable, PlayerSettings.Android.keystorePass);
            string fingerprint = Fingerprint(result.Output);
            if (result.ExitCode != 0 || fingerprint.Length == 0)
                throw new BuildFailedException("Could not read the configured Android signing certificate.");
            return fingerprint;
        }

        private static string Fingerprint(string output) =>
            Regex.Match(output, @"SHA256:\s*([0-9a-fA-F:]+)").Groups[1].Value.Replace(":", "");

        private static void RequireCertificate(string expected, string actual)
        {
            if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
                throw new BuildFailedException("The artifact signing certificate differs from the configured certificate.");
        }

        private static string Run(string tool, params string[] args)
        {
            var result = RunTool(tool, args);
            if (result.ExitCode != 0)
                throw new BuildFailedException($"{Path.GetFileName(tool)} failed while inspecting the Android artifact (exit {result.ExitCode}).");
            return result.Output;
        }

        private static (int ExitCode, string Output, string Error) RunTool(string tool, string[] args,
            string passwordVariable = null, string password = null)
        {
            var start = new ProcessStartInfo(tool)
            {
                UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true
            };
            foreach (string argument in args)
                start.ArgumentList.Add(argument);
            if (passwordVariable != null)
                start.EnvironmentVariables[passwordVariable] = password;
            using var process = Process.Start(start);
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            process.WaitForExit();
            return (process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult());
        }

        private static string Executable(string directory, string name) =>
            Path.Combine(directory, name + (UnityEngine.Application.platform == UnityEngine.RuntimePlatform.WindowsEditor ? ".exe" : ""));
    }
}
