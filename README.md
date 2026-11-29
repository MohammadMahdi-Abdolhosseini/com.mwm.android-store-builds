# MWM Android Store Builds

Open **Tools > MWM > Store Setup**. The existing **Android Store Builds** menu opens the same window. With MWM Purchases installed, **Setup** edits the game's Bazaar and Myket billing public keys. **Products** edits the game-owned SKU catalog. **Build** previews artifact names and lets you set the output folder, app version and version code.

## Local builds

Select an Android preset and click **Build Locally**. Unity uses the project's configured signing when available. A local build using Android debug signing shows a warning and ends in `-debug-signed.apk` or `-debug-signed.aab`. Choose a new name or move an existing artifact before rebuilding to the same path.

## GitHub-hosted builds

**Build on GitHub** generates the workflow when missing. Review and commit it, push the current branch, then click again. It pushes a build tag referencing the pushed commit. If the old workflow is already present, move it aside before generating the hosted workflow. Review any custom workflow changes before committing.

The hosted job uses GameCI on Linux. Set the Unity activation secrets appropriate to your license. Private Bazaar support uses the repository variable `MWM_BAZAAR_REVISION` and secret `MWM_BAZAAR_READ_TOKEN`, scoped to read that repository. For the local Bazaar Git pin, the workflow checks out that same commit into its temporary project as an embedded package. The approved commit must first be reachable in the private repository. Make other local dependencies available to the hosted project separately.

Download and extract the unsigned artifact from its Actions run. Keep `build-identity.json` beside it. In **Sign Downloaded APK or AAB**, enter the repository, run ID, and full commit SHA shown by GitHub. The tool checks the download hash and the Android package ID and version against the local project, then runs Android signing tools using the selected local keystore. The keystore and passwords stay on the PC. The **Verify Keystore** button tests the credentials with a disposable signed archive and shows the certificate fingerprint.

[GameCI build configuration](https://game.ci/docs/github/builder/)
