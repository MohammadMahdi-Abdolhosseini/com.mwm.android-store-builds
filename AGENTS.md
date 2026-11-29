# com.mwm.android-store-builds

## Use in a game

Install the package, switch the Editor target to Android, and open **Tools > MWM > Android Store Builds**. Select the target preset and use **Build Locally** with the game's signing and enabled scenes. For CI, follow the README to configure the self-hosted runner and signing secrets, then commit the generated workflow in the game repo. See [README.md](README.md) and [package.json](package.json) for installation and dependencies.

## Current game implementations

Cobal owns `Assets/Editor/StoreAndroidBuildWindow.cs`, `StoreAndroidBuildConfig.cs`, and its Gradle postprocessor. Deck-Fleet has no matching store-build tool under `Assets/Scripts` and retains its Unity project build settings.

Source review of the Deck-Fleet checkout (Unity 6000.4.11f1) and the Cobal checkout (Unity 6000.0.25f1). Neither game lists this package in its UPM manifest or lockfile. Runtime behavior in those projects was not exercised.

## Functional gaps and adoption work

The shared window has fixed presets and lacks Cobal's inline version/version-code controls and billing public-key configuration. Retain game-owned per-store configuration and check local Gradle hooks before enabling the package hooks.

## Verify changes

Compare each exported artifact's package ID, version code, scenes, ABI, signing, storefront symbol, and Gradle dependencies with the game's expected build.
