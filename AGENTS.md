# NanoVideo development guidelines

Communicate with the user in Chinese. Keep API names, commands and error messages in their original form. Write agent instructions and skill files in English. Check the current branch, working tree and [module boundaries](docs/architecture.md) before editing. Commit changes only when the user explicitly requests it.

## Implementation

- Run commands from the repository root using the SDK selected by `global.json`. Keep shared build settings in `Directory.Build.props` and NuGet versions in `Directory.Packages.props`.
- Use Allman braces in C# and always brace control statements. Declare one top-level type per file with an explicit access modifier. Use camelCase for variables, PascalCase for properties and ALL_UPPER for constants.
- Use MVVM and compiled bindings in Avalonia. Views handle layout and interaction. Models and services own project state and calculations.
- Keep reference media, scores, artwork and personal paths local. Product nodes must use only project configuration and input data.

## Verification

Keep tests in `tests/`. Run affected tests first, then follow the [README](README.md) build and test steps appropriate to the scope of the change. Verify UI changes in both headless tests and native windows. Report the test environment and any unverified platforms. Close applications started during verification and remove temporary files.

## Engine and project conventions

- Read the [developer guide](docs/development.md) before adding a built-in feature. Keep product definitions, catalogs and drawing policies in precompiled upper modules. Keep engine data, scheduling, compilation, rendering primitives and lifecycle APIs independent of those modules.
- Register built-ins through the shared host composition path. Preserve stable IDs and ports. Test editor, preview and export behavior and keep per-session state out of registrations.
- Import media into `Assets/`. Preserve GUIDs and metadata, protect original files and reject external project references. Transfer assets with `.nvpackage`, preserving dependencies and variant baselines. Update examples directly.
- Write code comments in English. Maintain English `.md` and Simplified Chinese `.zh-CN.md` documents together with reciprocal language links. Keep agent instructions and skill files in English. Preserve localized UI strings and test data.
