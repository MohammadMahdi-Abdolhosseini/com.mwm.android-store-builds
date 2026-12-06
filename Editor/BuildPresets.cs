using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace Mwm.AndroidStoreBuilds
{
    internal sealed class BuildPreset
    {
        internal BuildPreset(string id, string label, string store, bool bundle, AndroidArchitecture architectures,
            string[] scriptingDefines, string billingVerifierId)
        {
            Id = id;
            Label = label;
            Store = store;
            Bundle = bundle;
            Architectures = architectures;
            ScriptingDefines = scriptingDefines;
            BillingVerifierId = billingVerifierId;
        }

        internal string Id { get; }
        internal string Label { get; }
        internal string Store { get; }
        internal bool Bundle { get; }
        internal AndroidArchitecture Architectures { get; }
        internal string[] ScriptingDefines { get; }
        internal string BillingVerifierId { get; }
        internal string Extension => Bundle ? ".aab" : ".apk";
        internal string ArchitectureName =>
            Architectures == (AndroidArchitecture.ARM64 | AndroidArchitecture.ARMv7) ? "arm64-armv7" :
            Architectures == AndroidArchitecture.ARM64 ? "arm64" : "armv7";
    }

    internal static class BuildPresets
    {
        internal const string CatalogPath = "ProjectSettings/MwmAndroidBuildPresets.json";
        private const string DefaultsPath = "Packages/com.mwm.android-store-builds/Editor/DefaultBuildPresets.json";
        internal const string IdPattern = @"\A[a-z0-9][a-z0-9-]{0,39}\z";

        internal static IReadOnlyList<BuildPreset> All => Parse(File.Exists(CatalogPath)
            ? File.ReadAllText(CatalogPath) : DefaultsText());

        internal static string DefaultsText()
        {
            var asset = AssetDatabase.LoadAssetAtPath<TextAsset>(DefaultsPath);
            return asset ? asset.text : throw new InvalidOperationException("The default Android preset catalog is missing.");
        }

        internal static BuildPreset Get(string id) => All.FirstOrDefault(preset => preset.Id == id)
            ?? throw new ArgumentException($"Unknown Android preset '{id}'.");

        internal static IReadOnlyList<BuildPreset> Parse(string json)
        {
            var catalog = JsonUtility.FromJson<Catalog>(json);
            if (catalog?.schemaVersion != 1 || catalog.presets == null || catalog.presets.Length == 0)
                throw new ArgumentException("Expected a nonempty Android preset catalog with schemaVersion 1.");

            var ids = new HashSet<string>(StringComparer.Ordinal);
            return Array.AsReadOnly(catalog.presets.Select(row =>
            {
                if (row == null || !ValidId(row.id) || !ids.Add(row.id) || !ValidId(row.storeId) ||
                    string.IsNullOrWhiteSpace(row.label) || (row.format != "apk" && row.format != "aab") ||
                    (!string.IsNullOrEmpty(row.billingVerifierId) && !ValidId(row.billingVerifierId)))
                    throw new ArgumentException($"Invalid or duplicate Android preset '{row?.id}'.");
                if (row.abis == null || row.abis.Length == 0 ||
                    row.abis.Distinct(StringComparer.Ordinal).Count() != row.abis.Length)
                    throw new ArgumentException($"Set unique Android ABIs for '{row.id}'.");

                var architectures = AndroidArchitecture.None;
                foreach (string abi in row.abis)
                    architectures |= abi switch
                    {
                        "arm64-v8a" => AndroidArchitecture.ARM64,
                        "armeabi-v7a" => AndroidArchitecture.ARMv7,
                        _ => throw new ArgumentException($"Unsupported Android ABI '{abi}' in '{row.id}'.")
                    };

                var defines = row.scriptingDefines ?? Array.Empty<string>();
                if (defines.Any(value => value == null || !Regex.IsMatch(value, @"\A[A-Za-z_][A-Za-z0-9_]*\z")) ||
                    defines.Distinct(StringComparer.Ordinal).Count() != defines.Length ||
                    defines.Count(value => value.StartsWith("STORE_", StringComparison.Ordinal)) > 1)
                    throw new ArgumentException($"Invalid or conflicting scripting defines in '{row.id}'.");

                return new BuildPreset(row.id, row.label, row.storeId, row.format == "aab", architectures,
                    defines, row.billingVerifierId);
            }).ToArray());
        }

        private static bool ValidId(string value) => value != null && Regex.IsMatch(value, IdPattern);

        [Serializable]
        private sealed class Catalog
        {
            public int schemaVersion;
            public Entry[] presets;
        }

        [Serializable]
        private sealed class Entry
        {
            public string id;
            public string label;
            public string storeId;
            public string format;
            public string[] abis;
            public string[] scriptingDefines;
            public string billingVerifierId;
        }
    }
}
