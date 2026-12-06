# Changelog

## [0.1.13] - 2026-12-06

- Use a game-owned preset catalog for local and GitHub builds. Verify Android artifact identity, ABI, billing markers, and signing state.

## [0.1.12] - 2026-12-05

- Update the README and package adoption skill.

- Skip build-log polling when no log path is available and reset transient build state on Editor reload.

## [0.1.11] - 2026-11-30

- Keep version edits in Store Setup until applied, show Gradle and Unity errors inline, and add a clearable log and per-preset elapsed times.

## [0.1.10] - 2026-11-30

- Isolate local Unity build caches by storefront to prevent duplicate Bazaar and Myket billing dependencies when switching presets.

## [0.1.9] - 2026-11-30

- Reuse the local batch worker and its Unity caches, sync changed inputs, and offer a clean build action.

## [0.1.8] - 2026-11-30

- Reuse the open project's resolved Unity packages in the batch worker for offline local builds.

## [0.1.7] - 2026-11-30

- Show live Unity worker logs, elapsed time, and progress during local builds.

## [0.1.6] - 2026-11-30

- Run local Android builds in a separate batch-mode Unity process with in-window progress and cancellation.

## [0.1.5] - 2026-11-30

- Stop queued local presets on cancellation and report Unity build cancellation separately from failure.
- Combine store setup and Android builds in one window with a compact filename preview and inline build status.
Use with MWM Purchases 0.1.5 for the combined Store Setup window. An active local preset still uses UnityÃƒÆ’Ã‚Â¢ÃƒÂ¢Ã¢â‚¬Å¡Ã‚Â¬ÃƒÂ¢Ã¢â‚¬Å¾Ã‚Â¢s build dialog for cancellation when available.

## [0.1.4] - 2026-11-30

- Separate Android Store Builds from Store Setup, use assigned local keystores, and simplify artifact naming and optional signing.

## [0.1.2] - 2026-11-29

- Add Store Setup, output-name previews, hosted unsigned Android builds, and local artifact signing.

## [0.1.1] - 2026-11-29

- Add Android version and version-code editing and validate the values before building.
- Add the package adoption skill and update the integration guidance.

## [0.1.3]

- Add the MIT license for MWM-owned code and documentation.

- Edit and validate Android version and version code in the build window. Local and CI builds use the project settings.

## 0.1.0

- Add four Android presets and a local build window.
- Generate the game workflow in the current checkout and trigger builds with a pushed tag.
