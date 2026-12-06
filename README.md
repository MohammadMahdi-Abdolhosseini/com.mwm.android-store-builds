# MWM Android Store Builds

Open **Tools > MWM > Store Setup**. Use **Setup** and **Products** to configure billing with MWM Purchases installed. In **Build**, set the output folder, version and version code, choose presets, and click **Filenames** to preview their artifact names.

## Preset catalog

Commit `ProjectSettings/MwmAndroidBuildPresets.json` in the game repository. Start with [the default catalog](Editor/DefaultBuildPresets.json) and retain stable IDs so saved selections and build tags keep working. Presets specify a storefront ID, APK or AAB format, supported ABIs, scripting defines, and an optional billing verifier ID. The game still owns its application ID, scenes, versions, and keys. Existing local projects can use the package defaults.

Add this entry to `presets` for a Google Play AAB without a billing adapter.

```json
{
  "id": "play-aab",
  "label": "Google Play AAB (ARM64)",
  "storeId": "play",
  "format": "aab",
  "abis": ["arm64-v8a"],
  "scriptingDefines": ["STORE_PLAY"]
}
```

Set `billingVerifierId` when the selected adapter supplies `Editor/MwmAndroidBillingVerifier.json`. The adapter owns its verifier ID, storefront ID, DEX class markers, and manifest permissions. Remove the verifier ID from copied defaults for storefronts whose billing packages are absent. The builder checks for the selected adapter's markers and rejects markers from other installed adapters.

## Local builds

Select an Android preset and click **Build Locally**. Unity uses the project's configured signing when available. A local build using Android debug signing shows a warning and ends in `-debug-signed.apk` or `-debug-signed.aab`. Artifact names use `<name>_v<version>-<store>-<architecture>` before the signing suffix and extension. The Unity product name is used if **Output name** is blank. Custom-keystore builds have no signing suffix. Choose a new name or move an existing artifact before rebuilding to the same path.

Local builds run in a separate batch-mode Unity process using a synced copy of the saved Assets, Packages, and ProjectSettings. **Cancel Local Build** stops the worker and skips the remaining presets. Completed artifacts stay in the output folder. Worker logs are written to `Logs/MwmAndroidBuilds`. Each preset gets a worker under `Library/MwmAndroidWorker/<preset-id>/<unity-version>`, so presets can reuse their import and build caches without sharing generated Gradle files. Use **Clean Build Locally** to bypass the incremental player build cache while keeping imported assets.

The worker embeds copies of the open project's resolved Unity packages in its worker project, including Git and registry dependencies. Resolve the project packages before going offline. Offline Android builds also require an available Unity license, installed Android tools, and any dependencies the build needs from the local Gradle cache.

## GitHub-hosted builds

**Build on GitHub** generates a missing preset catalog and workflow. Review and commit both, push the current branch, then click again. The Editor checks the pushed commit and rejects uncommitted changes to build inputs before pushing a versioned build tag containing the selected IDs. Update the game's build and billing package pins when migrating an older workflow. Regenerate the workflow or apply its changes to your customized game workflow.

The hosted job uses GameCI on Linux. Set the Unity activation secrets appropriate to your license. Private Bazaar support uses the repository variable `MWM_BAZAAR_REVISION` and secret `MWM_BAZAAR_READ_TOKEN`, scoped to read that repository. For the local Bazaar Git pin, the workflow checks out that same commit into its temporary project as an embedded package. The approved commit must first be reachable in the private repository. Make other local dependencies available to the hosted project separately.

Download and extract the `-unsigned` artifact and `build-identity.json` from its Actions run. Open **Android Signing Tools**, select the APK or AAB, enter the intended preset ID and full commit from the run, and enter your local keystore credentials. The tool checks the hash, storefront, ABI, application ID, version, and version code before signing. It verifies the configured certificate after signing and writes a copy with the `-unsigned` suffix removed. **Verify Keystore** tests the credentials with a disposable signed archive and shows the certificate fingerprint.

[GameCI build configuration](https://game.ci/docs/github/builder/)

## Adoption guide

When diagnosing a failure, check the per-preset worker log and use **Clean Build Locally** to bypass the incremental player build cache.

See the [package skill](.agents/skills/mwm-android-store-builds/SKILL.md) for implementation, migration, and verification guidance.
