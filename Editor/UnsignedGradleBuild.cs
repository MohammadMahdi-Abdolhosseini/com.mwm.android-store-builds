#if UNITY_ANDROID
using System.IO;
using UnityEditor.Android;

namespace Mwm.AndroidStoreBuilds
{
    internal sealed class UnsignedGradleBuild : IPostGenerateGradleAndroidProject
    {
        public int callbackOrder => int.MaxValue;

        public void OnPostGenerateGradleAndroidProject(string unityLibrary)
        {
            string launcher = Path.Combine(unityLibrary, "..", "launcher", "build.gradle");
            const string marker = "// MWM unsigned-build configuration";
            const string configuration = @"
android.buildTypes.release.signingConfig = null

// Unity reads launcher-release.apk even when Gradle emits an unsigned APK.
def mwmExposeUnsignedApk = layout.buildDirectory.file('outputs/apk/release/launcher-release-unsigned.apk')
def mwmUnityApk = layout.buildDirectory.file('outputs/apk/release/launcher-release.apk')
tasks.matching { it.name == 'assembleRelease' }.configureEach {
    doLast {
        java.nio.file.Files.copy(mwmExposeUnsignedApk.get().asFile.toPath(),
            mwmUnityApk.get().asFile.toPath(), java.nio.file.StandardCopyOption.REPLACE_EXISTING)
    }
}
";
            string original = File.ReadAllText(launcher);
            int previous = original.IndexOf(marker, System.StringComparison.Ordinal);
            string updated = previous < 0 ? original : original.Substring(0, previous);
            if (AndroidStoreBuild.UnsignedBuild)
                updated += marker + configuration;
            if (updated != original)
                File.WriteAllText(launcher, updated);
        }
    }
}
#endif
