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
        private string release;
        private MessageType messageType;

        [MenuItem("Tools/MWM/Android Store Builds")]
        private static void ShowWindow() => GetWindow<AndroidStoreBuildWindow>("Android Store Builds");

        private void OnGUI()
        {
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
            if (!string.IsNullOrEmpty(release) && GUILayout.Button("Open Release After Build"))
                Application.OpenURL(release);
        }

        private void BuildLocally()
        {
            string output = EditorUtility.OpenFolderPanel("Android build output", "", "");
            if (string.IsNullOrEmpty(output))
                return;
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
            release = null;
            SetMessage("Checking the current branch…", MessageType.Info);
            try
            {
                (link, release) = await GitHubStoreBuild.StartAsync(selection);
                SetMessage("Build tag pushed. Check GitHub Actions for progress and Releases for completed builds.", MessageType.Info);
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
