# MWM Android Store Builds

Open **Tools > MWM > Store Setup**. Use **Setup** and **Products** to configure billing with MWM Purchases installed. In **Build**, set the output folder, version and version code, choose presets, and click **Filenames** to preview their artifact names.

## Local builds

Select an Android preset and click **Build Locally**. Unity uses the project's configured signing when available. A local build using Android debug signing shows a warning and ends in `-debug-signed.apk` or `-debug-signed.aab`. Artifact names use `<name>_v<version>-<store>-<architecture>` before the signing suffix and extension. The Unity product name is used if **Output name** is blank. Custom-keystore builds have no signing suffix. Choose a new name or move an existing artifact before rebuilding to the same path.

Local builds run in a separate batch-mode Unity process using a synced copy of the saved Assets, Packages, and ProjectSettings. The Build tab shows the current preset and **Cancel Local Build** stops the worker and skips the remaining presets. Completed artifacts stay in the output folder. Worker logs are written to `Logs/MwmAndroidBuilds` in the original project. The first build for each store imports assets into its own worker under `Library/MwmAndroidWorker/<store>/<unity-version>`. Later builds for that store sync changed files and reuse its Unity import and build caches. Separate workers keep generated Bazaar and Myket billing dependencies isolated. Use **Clean Build Locally** to bypass the incremental player build cache while keeping imported assets. The worker cache remains on disk between builds.

The worker embeds copies of the open project's resolved Unity packages in its worker project, including Git and registry dependencies. Resolve the project packages before going offline. Offline Android builds also require an available Unity license, installed Android tools, and any dependencies the build needs from the local Gradle cache.

## GitHub-hosted builds

**Build on GitHub** generates the workflow when missing. Review and commit it, push the current branch, then click again. It pushes a build tag referencing the pushed commit. If the old workflow is already present, move it aside before generating the hosted workflow. Review any custom workflow changes before committing.

The hosted job uses GameCI on Linux. Set the Unity activation secrets appropriate to your license. Private Bazaar support uses the repository variable `MWM_BAZAAR_REVISION` and secret `MWM_BAZAAR_READ_TOKEN`, scoped to read that repository. For the local Bazaar Git pin, the workflow checks out that same commit into its temporary project as an embedded package. The approved commit must first be reachable in the private repository. Make other local dependencies available to the hosted project separately.

Download and extract the `-unsigned` artifact from its Actions run. To sign it locally, open **Android Signing Tools**, select the unsigned APK or AAB, and enter your local keystore credentials. The tool checks the Android package ID, version and version code against the local project, verifies the resulting signature, and writes a copy with the `-unsigned` suffix removed. **Verify Keystore** tests the credentials with a disposable signed archive and shows the certificate fingerprint.

[GameCI build configuration](https://game.ci/docs/github/builder/)

## Adoption guide

If the Build window has no log path yet, it now waits without polling. When diagnosing a failure, check the per-store worker log and use **Clean Build Locally** to bypass the incremental player build cache.

See the [package skill](.agents/skills/mwm-android-store-builds/SKILL.md) for implementation, migration, and verification guidance.
