using System;
using System.IO;
using System.Linq;
using UnityEditor;

namespace Mwm.AndroidStoreBuilds
{
    [FilePath("ProjectSettings/MwmStoreBuilds.asset", FilePathAttribute.Location.ProjectFolder)]
    internal sealed class StoreBuildSettings : ScriptableSingleton<StoreBuildSettings>
    {
        public string outputName = "";
        public string outputFolder = "Builds/Android";

        internal void SaveSettings() => Save(true);

        internal string FileName(BuildPreset preset, string suffix)
        {
            string name = outputName.Trim();
            string version = PlayerSettings.bundleVersion;
            if (name.Length > 0 && (Invalid(name) || Invalid(version)))
                throw new ArgumentException("The build name and version must be valid filename components.");
            string stem = name.Length == 0 ? preset.Id : $"{name}-{version}-{preset.Id}";
            return stem + suffix + Path.GetExtension(preset.FileName);
        }

        private static bool Invalid(string value) =>
            string.IsNullOrWhiteSpace(value) || value.EndsWith(".") || value.EndsWith(" ") ||
            value.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c));
    }
}
