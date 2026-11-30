using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using UnityEditor.SceneManagement;
using UnityEditor;
using UnityEngine;

namespace Mwm.AndroidStoreBuilds
{
    internal sealed class AndroidStoreBuildWindow : EditorWindow
    {
        [SerializeField] private int selection = 1;
        [SerializeField] private int section;
        private Vector2 scroll;
        private bool busy;
        private static CancellationTokenSource localBuild;
        private float progress;
        private string progressLabel;
        private string message;
        private string link;
        private MessageType messageType;

        [MenuItem("Tools/MWM/Store Setup")]
        private static void ShowWindow() => GetWindow<AndroidStoreBuildWindow>("Store Setup");

        private void OnGUI()
        {
            section = GUILayout.Toolbar(section, new[] { "Setup", "Products", "Build" });
            using var view = new EditorGUILayout.ScrollViewScope(scroll);
            scroll = view.scrollPosition;
            if (section == 2)
                DrawBuild();
            else
                DrawBilling(section == 1);
        }

        private void DrawBuild()
        {
            using (new EditorGUI.DisabledScope(busy))
            {
                DrawBuildSettings();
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

            using (new EditorGUI.DisabledScope(busy))
            {
                EditorGUILayout.LabelField("Android build presets", EditorStyles.boldLabel);
                for (int i = 0; i < BuildPresets.All.Count; i++)
                {
                    int bit = 1 << i;
                    bool selected = EditorGUILayout.ToggleLeft(BuildPresets.All[i].Label, (selection & bit) != 0);
                    selection = selected ? selection | bit : selection & ~bit;
                }
            }

            using (new EditorGUI.DisabledScope(busy || localBuild != null || selection == 0))
            {
                if (GUILayout.Button("Build Locally"))
                    BuildLocally();
                if (GUILayout.Button("Build on GitHub"))
                    BuildOnGitHub();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(AndroidStoreBuild.HasLocalKeystore
                    ? "Local signing: custom keystore" : "Local signing: debug");
                using (new EditorGUI.DisabledScope(selection == 0))
                    if (GUILayout.Button("Filenames", EditorStyles.miniButton, GUILayout.Width(75)))
                        FilenameWindow.Open(Selected().ToArray());
            }

            if (busy)
                EditorGUI.ProgressBar(EditorGUILayout.GetControlRect(), progress, progressLabel);
            if (localBuild != null)
            {
                using (new EditorGUI.DisabledScope(localBuild.IsCancellationRequested))
                    if (GUILayout.Button("Cancel Local Build"))
                        CancelLocalBuild();
            }
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, messageType);
            if (!string.IsNullOrEmpty(link) && GUILayout.Button("Open GitHub Actions"))
                Application.OpenURL(link);
            if (GUILayout.Button("Open Android Signing Tools"))
                LocalArtifactSigningWindow.Open();
        }

        private static void DrawBilling(bool products)
        {
            var panel = Type.GetType("Mwm.Purchases.StoreCatalogPanel, Mwm.Purchases.Editor");
            if (panel == null)
            {
                EditorGUILayout.HelpBox("Install MWM Purchases to configure billing and products.", MessageType.Info);
                if (GUILayout.Button("Open Package Manager"))
                    UnityEditor.PackageManager.UI.Window.Open("com.mwm.purchases");
                return;
            }

            if (!products)
            {
                var packages = UnityEditor.PackageManager.PackageInfo.GetAllRegisteredPackages();
                foreach (string store in new[] { "bazaar", "myket" })
                    EditorGUILayout.LabelField(store, Array.Exists(packages,
                        item => item.name == "com.mwm.purchases." + store) ? "Installed" : "Adapter required");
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

        }

        private sealed class FilenameWindow : EditorWindow
        {
            [SerializeField] private string[] names;
            private Vector2 scroll;

            internal static void Open(BuildPreset[] presets)
            {
                var window = CreateInstance<FilenameWindow>();
                window.titleContent = new GUIContent("Build Filenames");
                window.minSize = new Vector2(300, 85);
                window.position = new Rect(GUIUtility.GUIToScreenPoint(Event.current.mousePosition),
                    new Vector2(480, Mathf.Min(220, 35 + presets.Length * 42)));
                var settings = StoreBuildSettings.instance;
                try
                {
                    window.names = presets.SelectMany(preset => new[]
                    {
                        "Local    " + settings.FileName(preset, AndroidStoreBuild.LocalSigningSuffix),
                        "GitHub   " + settings.FileName(preset, "-unsigned")
                    }).ToArray();
                }
                catch (ArgumentException exception)
                {
                    window.names = new[] { exception.Message };
                }
                window.ShowUtility();
            }

            private void OnGUI()
            {
                using var view = new EditorGUILayout.ScrollViewScope(scroll);
                scroll = view.scrollPosition;
                foreach (string name in names ?? Array.Empty<string>())
                {
                    float width = EditorStyles.label.CalcSize(new GUIContent(name)).x + 12;
                    EditorGUILayout.SelectableLabel(name, EditorStyles.label,
                        GUILayout.MinWidth(width), GUILayout.Height(EditorGUIUtility.singleLineHeight));
                }
            }
        }

        private async void BuildLocally()
        {
            string output = StoreBuildSettings.instance.outputFolder;
            if (string.IsNullOrWhiteSpace(output))
            {
                SetMessage("Choose a build output folder.", MessageType.Error);
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            AssetDatabase.SaveAssets();
            var presets = Selected().ToArray();
            busy = true;
            localBuild = new CancellationTokenSource();
            AssemblyReloadEvents.beforeAssemblyReload += CancelLocalBuild;
            EditorApplication.quitting += CancelLocalBuild;
            message = null;
            link = null;
            try
            {
                ReportProgress(0, "Preparing local build…");
                await LocalAndroidBuild.RunAsync(presets, output,
                    new Progress<(float Fraction, string Label)>(stage => ReportProgress(stage.Fraction, stage.Label)),
                    localBuild.Token);
                SetMessage($"Builds saved to {output}", MessageType.Info);
            }
            catch (OperationCanceledException)
            {
                SetMessage("Local builds canceled. Completed artifacts are kept.", MessageType.Info);
            }
            catch (Exception exception)
            {
                SetMessage(exception.Message, MessageType.Error);
            }
            finally
            {
                AssemblyReloadEvents.beforeAssemblyReload -= CancelLocalBuild;
                EditorApplication.quitting -= CancelLocalBuild;
                localBuild.Dispose();
                localBuild = null;
                busy = false;
                Repaint();
            }
        }

        private static void CancelLocalBuild() => localBuild?.Cancel();

        private async void BuildOnGitHub()
        {
            busy = true;
            link = null;
            message = null;
            ReportProgress(0, "Checking the current branch…");
            try
            {
                link = await GitHubStoreBuild.StartAsync(selection,
                    new Progress<(float Fraction, string Label)>(stage => ReportProgress(stage.Fraction, stage.Label)));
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

        private void ReportProgress(float fraction, string label)
        {
            progress = fraction;
            progressLabel = label;
            Repaint();
        }

        private void SetMessage(string value, MessageType type)
        {
            message = value;
            messageType = type;
            Repaint();
        }
    }
}
