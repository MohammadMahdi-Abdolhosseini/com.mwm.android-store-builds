using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace Mwm.AndroidStoreBuilds
{
    internal sealed class BuildPreset
    {
        internal BuildPreset(string id, string label, string store, bool bundle, AndroidArchitecture architectures)
        {
            Id = id;
            Label = label;
            Store = store;
            Bundle = bundle;
            Architectures = architectures;
        }

        internal string Id { get; }
        internal string Label { get; }
        internal string Store { get; }
        internal bool Bundle { get; }
        internal AndroidArchitecture Architectures { get; }
        internal string Extension => Bundle ? ".aab" : ".apk";
        internal string ArchitectureName =>
            Architectures == (AndroidArchitecture.ARM64 | AndroidArchitecture.ARMv7) ? "arm64-armv7" :
            Architectures == AndroidArchitecture.ARM64 ? "arm64" : "armv7";
    }

    internal static class BuildPresets
    {
        internal static readonly IReadOnlyList<BuildPreset> All = Array.AsReadOnly(new[]
        {
            new BuildPreset("bazaar-aab", "Bazaar AAB (ARM64 + ARMv7)", "bazaar", true,
                AndroidArchitecture.ARM64 | AndroidArchitecture.ARMv7),
            new BuildPreset("bazaar-apk-arm64", "Bazaar APK (ARM64)", "bazaar", false, AndroidArchitecture.ARM64),
            new BuildPreset("myket-apk-arm64", "Myket APK (ARM64)", "myket", false, AndroidArchitecture.ARM64),
            new BuildPreset("myket-apk-armv7", "Myket APK (ARMv7)", "myket", false, AndroidArchitecture.ARMv7)
        });

        internal static BuildPreset Get(string id) => All.FirstOrDefault(preset => preset.Id == id)
            ?? throw new ArgumentException($"Unknown Android preset '{id}'.");
    }
}
