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
        private MessageType messageType;

        [MenuItem("Tools/MWM/Android Store Builds")]
        private static void ShowWindow() => GetWindow<AndroidStoreBuildWindow>("Android Store Builds");

        private void OnGUI()
        {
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

            DrawOutputPreviews();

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
            if (GUILayout.Button("Open Android Signing Tools"))
                LocalArtifactSigningWindow.Open();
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

        }

        private void DrawOutputPreviews()
        {
            bool debugSigning = !AndroidStoreBuild.HasLocalKeystore;
            if (debugSigning)
                EditorGUILayout.HelpBox("Local builds will use Android debug signing.", MessageType.Warning);
            try
            {
                var settings = StoreBuildSettings.instance;
                foreach (var preset in Selected())
                {
                    EditorGUILayout.LabelField("Local", EditorStyles.miniBoldLabel);
                    EditorGUILayout.SelectableLabel(settings.FileName(preset, AndroidStoreBuild.LocalSigningSuffix),
                        GUILayout.Height(EditorGUIUtility.singleLineHeight));
                    EditorGUILayout.LabelField("GitHub", EditorStyles.miniBoldLabel);
                    EditorGUILayout.SelectableLabel(settings.FileName(preset, "-unsigned"),
                        GUILayout.Height(EditorGUIUtility.singleLineHeight));
                }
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
            SetMessage("Checking the current branch…", MessageType.Info);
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
