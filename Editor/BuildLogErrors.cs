using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

namespace Mwm.AndroidStoreBuilds
{
    internal static class BuildLogErrors
    {
        private const int MaxLines = 10;
        private const int MaxLineLength = 320;

        internal static string Read(string path)
        {
            if (!File.Exists(path))
                return null;

            var gradle = new List<string>();
            var errors = new List<string>();
            bool inGradleFailure = false;
            try
            {
                using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete));
                while (reader.ReadLine() is string raw)
                {
                    string line = raw.Trim();
                    if (line == "* What went wrong:")
                    {
                        inGradleFailure = true;
                        continue;
                    }
                    if (inGradleFailure && (line.Length == 0 || line.StartsWith("* ", StringComparison.Ordinal)))
                        inGradleFailure = false;
                    if (inGradleFailure)
                        AddLine(gradle, line);
                    else if (line.StartsWith("Error:", StringComparison.OrdinalIgnoreCase) ||
                        line.StartsWith("BuildFailedException:", StringComparison.Ordinal) ||
                        line.StartsWith("UnityException:", StringComparison.Ordinal) ||
                        line.StartsWith("An error occurred while resolving packages", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("Could not resolve host:") ||
                        Regex.IsMatch(line, @"\berror CS\d+:"))
                        AddLine(errors, line);
                }
            }
            catch (IOException)
            {
                return null;
            }

            return gradle.Count > 0 ? string.Join("\n", gradle) :
                errors.Count > 0 ? string.Join("\n", errors) : null;
        }

        private static void AddLine(List<string> lines, string line)
        {
            if (line.Length > MaxLineLength)
                line = line.Substring(0, MaxLineLength) + "...";
            if (lines.Count < MaxLines && !lines.Contains(line))
                lines.Add(line);
        }
    }
}
