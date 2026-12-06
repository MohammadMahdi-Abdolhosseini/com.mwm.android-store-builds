using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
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
        [SerializeField] private bool migratedSelection;
        [SerializeField] private List<string> selectedPresetIds = new();
        private static readonly string[] LegacyPresetIds =
            { "bazaar-aab", "bazaar-apk-arm64", "myket-apk-arm64", "myket-apk-armv7" };
        [SerializeField] private int section;
        private Vector2 scroll;
        private string draftVersion;
        private string draftVersionCode;
        private string savedVersion;
        private int savedVersionCode;
        private bool editVersion;
        [SerializeField] private List<string> completedBuilds = new();
        [NonSerialized] private bool busy;
        private static CancellationTokenSource localBuild;
        private const int VisibleLogLines = 6;
        private const int LogLinesPerPoll = 256;
        private const double RepaintInterval = 0.1;
        private readonly Queue<string> buildLog = new();
        private StreamReader logReader;
        [NonSerialized] private string activeLogPath;
        private double busySince;
        private double nextUpdate;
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
            IReadOnlyList<BuildPreset> presets;
            try { presets = BuildPresets.All; }
            catch (Exception error)
            {
                EditorGUILayout.HelpBox(error.Message, MessageType.Error);
                return;
            }
            if (!migratedSelection)
            {
                for (int i = 0; i < LegacyPresetIds.Length; i++)
                    if ((selection & (1 << i)) != 0)
                        selectedPresetIds.Add(LegacyPresetIds[i]);
                migratedSelection = true;
            }
            bool hasSelection = presets.Any(preset => selectedPresetIds.Contains(preset.Id));

            using (new EditorGUI.DisabledScope(busy))
            {
                DrawBuildSettings();
                DrawVersionSettings();
            }

            using (new EditorGUI.DisabledScope(busy))
            {
                EditorGUILayout.LabelField("Android build presets", EditorStyles.boldLabel);
                foreach (var preset in presets)
                {
                    bool wasSelected = selectedPresetIds.Contains(preset.Id);
                    bool selected = EditorGUILayout.ToggleLeft(preset.Label, wasSelected);
                    if (selected && !wasSelected)
                        selectedPresetIds.Add(preset.Id);
                    else if (!selected && wasSelected)
                        selectedPresetIds.Remove(preset.Id);
                }
            }

            using (new EditorGUI.DisabledScope(busy || localBuild != null || editVersion || !hasSelection))
            {
                if (GUILayout.Button("Build Locally"))
                    BuildLocally(cleanBuild: false);
                if (GUILayout.Button("Clean Build Locally"))
                    BuildLocally(cleanBuild: true);
                if (GUILayout.Button("Build on GitHub"))
                    BuildOnGitHub();
            }
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(AndroidStoreBuild.HasLocalKeystore
                    ? "Local signing: custom keystore" : "Local signing: debug");
                using (new EditorGUI.DisabledScope(!hasSelection))
                    if (GUILayout.Button("Filenames", EditorStyles.miniButton, GUILayout.Width(75)))
                        FilenameWindow.Open(Selected().ToArray());
            }

            if (busy)
                DrawBuildProgress();
            if (buildLog.Count > 0)
            {
                using (new EditorGUILayout.VerticalScope(EditorStyles.helpBox))
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        EditorGUILayout.LabelField("Unity build log", EditorStyles.miniBoldLabel);
                        if (GUILayout.Button("Clear Log", EditorStyles.miniButton, GUILayout.Width(72)))
                            buildLog.Clear();
                    }
                    foreach (string line in buildLog)
                        EditorGUILayout.LabelField(line, EditorStyles.miniLabel);
                }
            }
            if (localBuild != null)
            {
                using (new EditorGUI.DisabledScope(localBuild.IsCancellationRequested))
                    if (GUILayout.Button("Cancel Local Build"))
                        CancelLocalBuild();
            }
            if (!string.IsNullOrEmpty(message))
                EditorGUILayout.HelpBox(message, messageType);
            foreach (string result in completedBuilds)
                EditorGUILayout.LabelField(result);
            if (!string.IsNullOrEmpty(link) && GUILayout.Button("Open GitHub Actions"))
                Application.OpenURL(link);
            if (GUILayout.Button("Open Android Signing Tools"))
                LocalArtifactSigningWindow.Open();
        }

        private void DrawVersionSettings()
        {
            if (!editVersion)
                ReadProjectVersion();

            EditorGUI.BeginChangeCheck();
            draftVersion = EditorGUILayout.TextField("Version", draftVersion);
            draftVersionCode = EditorGUILayout.TextField("Version Code", draftVersionCode);
            if (EditorGUI.EndChangeCheck())
                editVersion = draftVersion != savedVersion ||
                    draftVersionCode != savedVersionCode.ToString(CultureInfo.InvariantCulture);

            if (!editVersion)
                return;

            using var row = new EditorGUILayout.HorizontalScope();
            if (GUILayout.Button("Apply Version"))
            {
                if (string.IsNullOrWhiteSpace(draftVersion) ||
                    !int.TryParse(draftVersionCode, NumberStyles.Integer, CultureInfo.InvariantCulture, out int code) ||
                    code <= 0)
                {
                    SetMessage("Enter a version and a positive Android version code.", MessageType.Error);
                }
                else
                {
                    PlayerSettings.bundleVersion = draftVersion.Trim();
                    PlayerSettings.Android.bundleVersionCode = code;
                    AssetDatabase.SaveAssets();
                    ReadProjectVersion();
                    SetMessage("Project version saved. Commit ProjectSettings before building on GitHub.", MessageType.Info);
                }
            }
            if (GUILayout.Button("Revert"))
                ReadProjectVersion();
        }

        private void ReadProjectVersion()
        {
            savedVersion = PlayerSettings.bundleVersion;
            savedVersionCode = PlayerSettings.Android.bundleVersionCode;
            draftVersion = savedVersion;
            draftVersionCode = savedVersionCode.ToString(CultureInfo.InvariantCulture);
            editVersion = false;
        }

        private void DrawBuildProgress()
        {
            double elapsed = Math.Max(0, EditorApplication.timeSinceStartup - busySince);
            var duration = TimeSpan.FromSeconds(elapsed);
            using (new EditorGUILayout.HorizontalScope())
            {
                EditorGUILayout.LabelField(progressLabel, EditorStyles.miniBoldLabel);
                GUILayout.Label($"Busy for {FormatDuration(duration)}", EditorStyles.miniLabel);
            }

            Rect bar = EditorGUILayout.GetControlRect(false, EditorGUIUtility.singleLineHeight);
            if (localBuild == null)
            {
                EditorGUI.ProgressBar(bar, progress, string.Empty);
                return;
            }

            // Unity batch mode does not report a consistent percentage for the active preset.
            // The solid portion shows finished presets and the moving segment shows active work.
            EditorGUI.DrawRect(bar, EditorGUIUtility.isProSkin ? new Color(0.20f, 0.20f, 0.20f) : Color.white);
            var fill = new Color(0.22f, 0.50f, 0.73f);
            float complete = bar.width * progress;
            EditorGUI.DrawRect(new Rect(bar.x, bar.y, complete, bar.height), fill);
            float remaining = bar.width - complete;
            float segment = remaining * 0.22f;
            float offset = (remaining - segment) * Mathf.PingPong((float)elapsed, 1f);
            EditorGUI.DrawRect(new Rect(bar.x + complete + offset, bar.y, segment, bar.height),
                new Color(0.46f, 0.70f, 0.90f));
        }

        private void Update()
        {
            if (!busy || EditorApplication.timeSinceStartup < nextUpdate)
                return;
            nextUpdate = EditorApplication.timeSinceStartup + RepaintInterval;
            ReadBuildLog();
            Repaint();
        }

        private void ReadBuildLog()
        {
            if (string.IsNullOrWhiteSpace(activeLogPath))
                return;

            try
            {
                logReader ??= new StreamReader(new FileStream(activeLogPath, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete));
                for (int i = 0; i < LogLinesPerPoll; i++)
                {
                    string line = logReader.ReadLine();
                    if (line == null)
                        break;
                    line = line.Trim();
                    if (line.Length == 0)
                        continue;
                    if (buildLog.Count == VisibleLogLines)
                        buildLog.Dequeue();
                    buildLog.Enqueue(line);
                }
            }
            catch (IOException)
            {
                // The worker may not have created the log yet.
            }
        }

        private void SetLogPath(string path)
        {
            logReader?.Dispose();
            logReader = null;
            activeLogPath = path;
        }

        private void OnDestroy() => SetLogPath(null);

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

        private async void BuildLocally(bool cleanBuild)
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
            busySince = EditorApplication.timeSinceStartup;
            nextUpdate = busySince;
            buildLog.Clear();
            completedBuilds.Clear();
            localBuild = new CancellationTokenSource();
            AssemblyReloadEvents.beforeAssemblyReload += CancelLocalBuild;
            EditorApplication.quitting += CancelLocalBuild;
            message = null;
            link = null;
            try
            {
                ReportProgress(0, "Preparing local build…");
                await LocalAndroidBuild.RunAsync(presets, output, cleanBuild,
                    new Progress<(float Fraction, string Label)>(stage => ReportProgress(stage.Fraction, stage.Label)),
                    new Progress<string>(SetLogPath),
                    new Progress<(string Label, TimeSpan Elapsed, string Outcome)>(result =>
                    {
                        completedBuilds.Add($"{result.Label}: {result.Outcome} in {FormatDuration(result.Elapsed)}");
                        Repaint();
                    }), localBuild.Token);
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
                ReadBuildLog();
                SetLogPath(null);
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
            busySince = EditorApplication.timeSinceStartup;
            nextUpdate = busySince;
            buildLog.Clear();
            link = null;
            message = null;
            ReportProgress(0, "Checking the current branch…");
            try
            {
                link = await GitHubStoreBuild.StartAsync(Selected().Select(preset => preset.Id).ToArray(),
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
            return BuildPresets.All.Where(preset => selectedPresetIds.Contains(preset.Id));
        }

        private static string FormatDuration(TimeSpan duration) =>
            $"{(int)duration.TotalMinutes:00}:{duration.Seconds:00}";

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
