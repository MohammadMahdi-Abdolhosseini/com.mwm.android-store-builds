---
name: mwm-android-store-builds
description: Use when building or diagnosing Unity Bazaar and Myket APKs or AABs locally or through GitHub Actions.
---

# MWM Android Store Builds

## How to use

Switch to Android and open **Tools > MWM > Store Setup > Build**. Choose an output folder and the storefront, artifact type, and ABI presets. Edit the version and version code, click **Apply Version**, and check **Filenames** before building. Setup and Products are available with MWM Purchases installed.

## Implementation

- Use **Build Locally** to run the selected presets in the background. Each storefront has its own synced worker and Unity cache. Use **Clean Build Locally** to bypass the incremental player build cache while retaining imports. Read inline errors and the full logs in `Logs/MwmAndroidBuilds`. Canceling skips the remaining presets and keeps completed artifacts.
- For GitHub builds, generate the workflow from Store Setup, review and commit it in the game repo, and push the branch before triggering the build tag. Configure Unity activation and access to any private dependencies. Download the unsigned artifact and build identity, then use **Android Signing Tools** to verify the keystore and sign locally.

## Best practices

Keep app ID, versioning, enabled scenes, and signing in the game. Resolve Unity packages before offline builds and verify the Editor license, Android toolchain, and Gradle cache are ready. Keep store-specific billing dependencies isolated. Identify debug-signed artifacts by their suffix and select a different output path or move an existing artifact before rebuilding to the same filename. For repeated Editor log errors, check the installed package revision and the full worker log for the actual build result.

## Verify

Build each shipped preset and inspect package ID, version code, enabled scenes, ABI, signing, store scripting symbol, and resolved billing libraries in the artifact.

For exact dependencies and supported versions, check the installed package's README and package.json and match them to the project's manifest and lockfile.
