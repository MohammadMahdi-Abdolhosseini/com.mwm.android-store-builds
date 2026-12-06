# com.mwm.android-store-builds

## Use in a game

Install the package, switch to Android, and open **Tools > MWM > Store Setup**. In **Build**, select a preset and use **Build Locally** with the game's signing and enabled scenes. For CI, commit the game-owned preset catalog and generated workflow. Configure GameCI activation and use local signing for its unsigned artifacts. See [README.md](README.md) and [package.json](package.json) for installation and dependencies.

## Functional gaps and adoption work

The shared window edits the Android version and version code. Store-specific billing public keys belong to game composition. Retain game-owned per-store configuration and check local Gradle hooks before enabling the package hooks.

## Verify changes

Compare each exported artifact's package ID, version code, scenes, ABI, signing, storefront symbol, and Gradle dependencies with the game's expected build.
