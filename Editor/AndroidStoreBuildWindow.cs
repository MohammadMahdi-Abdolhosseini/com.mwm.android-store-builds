using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Mwm.AndroidStoreBuilds
{
    internal sealed class AndroidStoreBuildWindow : EditorWindow
    {
        [SerializeField] private int selection = 1;
        private bool busy;
        private string message;
        private string link;
        private int section;
        private MessageType messageType;

        [MenuItem("Tools/MWM/Store Setup")]
        [MenuItem("Tools/MWM/Android Store Builds")]
        private static void ShowWindow() => GetWindow<AndroidStoreBuildWindow>("Store Setup");

        private void OnGUI()
        {
            section = GUILayout.Toolbar(section, new[] { "Setup", "Products", "Build" });
            if (section != 2)
            {
                DrawBilling(section == 1);
                return;
            }
            DrawBuildSettings();
            using (new EditorGUI.DisabledScope(busy))
            {
                EditorGUI.BeginChangeCheck();
                string version = EditorGUILayout.DelayedTextField("Version", PlayerSettings.bundleVersion);
                int versionCode = EditorGUILayout.DelayedIntField("Version Code", PlayerSettings.Android.bundleVersionCode);
                if (EditorGUI.EndChangeCheck())
                {
                    if (string.IsNullOrWhiteSpace(version) || versionCode <= 0)
                        SetMessage("Enter a version and a positive Android version code.", MessageType.Error);
                    else
                    {
                        PlayerSettings.bundleVersion = version.Trim();
                        PlayerSettings.Android.bundleVersionCode = versionCode;
                        AssetDatabase.SaveAssets();
                        SetMessage("Project version saved. Commit ProjectSettings before building on GitHub.", MessageType.Info);
                    }
                }
            }

            EditorGUILayout.LabelField("Android build presets", EditorStyles.boldLabel);
            for (int i = 0; i < BuildPresets.All.Count; i++)
            {
                int bit = 1 << i;
                bool selected = EditorGUILayout.ToggleLeft(BuildPresets.All[i].Label, (selection & bit) != 0);
                selection = selected ? selection | bit : selection & ~bit;
            }

            using (new EditorGUI.DisabledScope(busy || selection == 0))
            {
                if (GUILayout.Button("Build Locally"))
                    BuildLocally();
                if (GUILayout.Button("Build on GitHub"))
                    BuildOnGitHub();
            }
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, messageType);
            if (!string.IsNullOrEmpty(link) && GUILayout.Button("Open GitHub Actions"))
                Application.OpenURL(link);
            if (GUILayout.Button("Sign Downloaded APK or AAB"))
                LocalArtifactSigningWindow.Open();
        }

        private static void DrawBilling(bool products)
        {
            if (!products)
            {
                var packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
                foreach (string store in new[] { "bazaar", "myket" })
                    EditorGUILayout.LabelField(store, Array.Exists(packages,
                        item => item.name == "com.mwm.purchases." + store) ? "Installed" : "Adapter required");
            }
            var panel = Type.GetType("Mwm.Purchases.StoreCatalogPanel, Mwm.Purchases.Editor");
            if (panel == null)
            {
                EditorGUILayout.HelpBox("Install MWM Purchases and the required store adapters to configure billing.", MessageType.Info);
                if (GUILayout.Button("Open Package Manager"))
                    UnityEditor.PackageManager.UI.Window.Open("com.mwm.purchases");
                return;
            }
            panel.GetMethod("Draw").Invoke(null, new object[] { products });
        }

        private void DrawBuildSettings()
        {
            var settings = StoreBuildSettings.instance;
            EditorGUI.BeginChangeCheck();
            settings.outputName = EditorGUILayout.DelayedTextField("Output name", settings.outputName);
            settings.outputFolder = EditorGUILayout.DelayedTextField("Output folder", settings.outputFolder);
            if (EditorGUI.EndChangeCheck())
                settings.SaveSettings();
            if (GUILayout.Button("Choose Output Folder"))
            {
                string folder = EditorUtility.OpenFolderPanel("Android build output", settings.outputFolder, "");
                if (!string.IsNullOrEmpty(folder))
                {
                    settings.outputFolder = folder;
                    settings.SaveSettings();
                }
            }

            bool debugSigning = !PlayerSettings.Android.useCustomKeystore;
            if (debugSigning)
                EditorGUILayout.HelpBox("Local builds will use Android debug signing.", MessageType.Warning);
            try
            {
                foreach (var preset in Selected())
                    EditorGUILayout.LabelField(settings.FileName(preset, debugSigning ? "-debug-signed" : ""),
                        settings.FileName(preset, "-unsigned"));
            }
            catch (ArgumentException exception)
            {
                EditorGUILayout.HelpBox(exception.Message, MessageType.Error);
            }
        }

        private void BuildLocally()
        {
            string output = StoreBuildSettings.instance.outputFolder;
            if (string.IsNullOrWhiteSpace(output))
            {
                SetMessage("Choose a build output folder.", MessageType.Error);
                return;
            }
            try
            {
                foreach (BuildPreset preset in Selected())
                    AndroidStoreBuild.Build(preset, output, false);
                SetMessage($"Builds saved to {output}", MessageType.Info);
            }
            catch (Exception exception)
            {
                SetMessage(exception.Message, MessageType.Error);
            }
        }

        private async void BuildOnGitHub()
        {
            busy = true;
            link = null;
            SetMessage("Checking the current branchÃ¢â‚¬Â¦", MessageType.Info);
            try
            {
                link = await GitHubStoreBuild.StartAsync(selection);
                SetMessage("Build tag pushed. Download the unsigned artifact from its GitHub Actions run.", MessageType.Info);
            }
            catch (Exception exception)
            {
                SetMessage(exception.Message, MessageType.Error);
            }
            finally
            {
                busy = false;
                Repaint();
            }
        }

        private IEnumerable<BuildPreset> Selected()
        {
            for (int i = 0; i < BuildPresets.All.Count; i++)
                if ((selection & (1 << i)) != 0)
                    yield return BuildPresets.All[i];
        }

        private void SetMessage(string value, MessageType type)
        {
            message = value;
            messageType = type;
            Repaint();
        }
    }
}
