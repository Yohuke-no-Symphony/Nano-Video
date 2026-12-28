# NanoVideo development guidelines

Communicate with the user in Chinese. Keep API names, commands and error messages in their original form. Write agent instructions and skill files in English. Check the current branch, working tree and [module boundaries](docs/architecture.md) before editing. Commit changes only when the user explicitly requests it.

## Implementation

- Run commands from the repository root using the SDK selected by `global.json`. Keep shared build settings in `Directory.Build.props` and NuGet versions in `Directory.Packages.props`.
- Use Allman braces in C# and always brace control statements. Declare one top-level type per file with an explicit access modifier. Use camelCase for variables, PascalCase for properties and ALL_UPPER for constants.
- Use MVVM and compiled bindings in Avalonia. Views handle layout and interaction. Models and services own project state and calculations.
- Keep reference media, scores, artwork and personal paths local. Product nodes must use only project configuration and input data.

## Verification

Keep tests in `Tests/`. Run affected tests first, then follow the [README](README.md) build and test steps appropriate to the scope of the change. Verify UI changes in both headless tests and native windows. Report the test environment and any unverified platforms. Close applications started during verification and remove temporary files.
