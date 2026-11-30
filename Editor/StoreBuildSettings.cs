using System;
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
            if (name.Length == 0)
                name = string.Concat(PlayerSettings.productName.Trim().Select(c => InvalidCharacter(c) ? '_' : c)).TrimEnd('.', ' ');
            if (string.IsNullOrWhiteSpace(name))
                name = "Android";
            string version = PlayerSettings.bundleVersion;
            if (Invalid(name) || Invalid(version))
                throw new ArgumentException("The build name and version must be valid filename components.");
            return $"{name}_v{version}-{preset.Store}-{preset.ArchitectureName}{suffix}{preset.Extension}";
        }

        private static bool Invalid(string value) =>
            string.IsNullOrWhiteSpace(value) || value.EndsWith(".") || value.EndsWith(" ") ||
            value.Any(InvalidCharacter);

        private static bool InvalidCharacter(char c) => char.IsControl(c) || "<>:\"/\\|?*".Contains(c);
    }
}
