---
name: mwm-android-store-builds
description: Use when adopting com.mwm.android-store-builds for Bazaar or Myket Android APK/AAB builds from Unity or GitHub Actions.
---

# MWM android store builds

## Implementations

Open **Tools > MWM > Store Setup** after switching to Android. Choose the correct artifact and ABI preset and confirm enabled scenes and signing. For CI use the documented GitHub-hosted runner and game-owned workflow.

## Best practices

Compare existing Android build tooling and Gradle hooks before adopting. Keep package ID, version, signing and billing keys game-owned. Check that the selected storefront matches scripts, Gradle dependencies and the target marketplace.

## Verify the integration

Verify version code, ABI, scenes, signing and the billing libraries in each built artifact.

## Use cases

Build both storefront variants from the Editor. Reproduce a flavor in GitHub Actions using the game-owned workflow and signing configuration.

For complete setup and dependency details, read README.md and package.json from the installed package or its matching Git tag. Check the project manifest and lockfile for the revision actually in use.

Download the unsigned workflow artifact and its build identity file. Verify the keystore and sign locally through Store Setup. Local debug-signed outputs include the debug signing suffix.
