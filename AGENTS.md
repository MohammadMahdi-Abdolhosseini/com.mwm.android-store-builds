# com.mwm.android-store-builds

## Use in a game

Install the package, switch the Editor target to Android, and open **Tools > MWM > Android Store Builds**. Select the target preset and use **Build Locally** with the game's signing and enabled scenes. For CI, follow the README to configure the self-hosted runner and signing secrets, then commit the generated workflow in the game repo. See [README.md](README.md) and [package.json](package.json) for installation and dependencies.

## Functional gaps and adoption work

The shared window edits the Android version and version code. Store-specific billing public keys belong to game composition. Retain game-owned per-store configuration and check local Gradle hooks before enabling the package hooks.

## Verify changes

Compare each exported artifact's package ID, version code, scenes, ABI, signing, storefront symbol, and Gradle dependencies with the game's expected build.
