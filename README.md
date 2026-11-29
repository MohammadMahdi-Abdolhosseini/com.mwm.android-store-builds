# MWM Android Store Builds

Install the package and choose **Tools > MWM > Android Store Builds**. Select any combination of Bazaar AAB with ARM64 and ARMv7, Bazaar ARM64 APK, Myket ARM64 APK, and Myket ARMv7 APK. **Build Locally** uses the current Android project, enabled scenes, and Editor signing configuration.

**Build on GitHub** generates the game repository's workflow on your current branch when it is missing. Commit and push that branch yourself, then click again. The Editor pushes only a uniquely named build tag pointing to the current pushed commit. The run uses the workflow in that commit and publishes the validated files as one prerelease in the game repository.

## GitHub runner

Register a Windows self-hosted GitHub Actions runner labeled `unity-android` with PowerShell 7. Install the game's Unity version with Android Build Support, SDK, NDK, JDK, and IL2CPP. Activate the Unity license for the runner account. The workflow finds Unity under the standard Hub install folder or `MWM_UNITY_EDITOR_ROOT` on the runner. Use a runner reserved for trusted game contributors.

Set the game repository's Actions secrets `MWM_ANDROID_KEYSTORE_BASE64`, `MWM_ANDROID_STORE_PASSWORD`, `MWM_ANDROID_KEY_ALIAS`, and `MWM_ANDROID_KEY_PASSWORD`. The keystore is decoded under the runner's temporary directory. The release job uses GitHub's workflow token with repository contents write access.

Commit the game manifest, lockfile, and any embedded packages. The runner must be able to resolve every package from the game checkout or a network source available to it.
