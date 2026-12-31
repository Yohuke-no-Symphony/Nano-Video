# Build and publish NanoVideo

English · [简体中文](publishing.zh-CN.md)

Run PowerShell 7.2+ at the repository root. Use `osx-arm64` on Apple silicon and `win-x64` on Windows x64. Entry points default to the local RID. `-Rid` aliases `-RuntimeIdentifier`. Specifying a different platform or architecture fails before downloading, building or producing artifacts. Develop, package and verify on the target system.

## First-time setup

Install Git and native-architecture PowerShell. macOS 14+ needs Homebrew and Xcode Command Line Tools selected with `xcode-select`. On Windows install Scoop and WinGet and use a regular user terminal.

```powershell
pwsh -NoProfile -File ./install-dependency.ps1 -Jobs 4
git lfs install --local
git lfs pull
pwsh -NoProfile -File ./build-native.ps1 -CheckEnvironment
```

Only [install-dependency.ps1](../install-dependency.ps1) installs system software as needed. It checks the .NET 10.0.4xx SDK selected by [global.json](../global.json), Git LFS, CMake, Ninja and platform compilers. Windows uses MinGW x64 and 7-Zip and prepares pinned x64 VC runtimes and the selected installer. macOS uses Clang, Meson, pkg-config and system build tools.

The [SDK manifest](../native/sdk-dependencies.json) records URLs, SHA-256 and build options. The [FFmpeg manifest](../native/ffmpeg-toolchain.json) records FFmpeg 9.1 and component ABIs. Mac builds a shared SDK. Windows extracts a pinned shared development package. Downloads use `.dependencies/downloads/` and installs go to `.dependencies/<RID>/<name>/<version>/`. Scripts check recipes and installed file digests in dependency order. Subsequent runs reuse matching packages and rebuild damaged managed caches. Unmanaged directories with the same name are preserved and reported.

Pass `-FfmpegRoot <directory>` at any entry point for a complete custom SDK with `include`, `lib`, `bin` and redistribution licenses. Scripts check headers, link libraries, runtimes, CLI versions, libdav1d software decoding and libx264, libx265 and AAC encoding. An invalid directory is reported without modification or replacement. Host tools alone cannot guarantee GPU availability.

## Native and managed projects

```powershell
pwsh -NoProfile -File ./build-native.ps1 -Configuration Debug -Jobs 4
pwsh -NoProfile -File ./scripts/build.ps1 -Configuration Release
pwsh -NoProfile -File ./Tests/Build/Build.Tests.ps1
```

[build-native.ps1](../build-native.ps1) runs CMake, Ninja and CTest in `native/media`, defaulting to Release. Output goes to `artifacts/native/<RID>/<configuration>/`. Its root holds the media library and dependencies. `tools/` holds ffmpeg, ffprobe and required libraries. `native-manifest.json` records RID, configuration, ABI, SDK versions and file digests. Mac rewrites dependency paths on copies only. The script invokes native entry points to verify ABI and FFmpeg versions.

[scripts/build.ps1](../scripts/build.ps1) completes the native build, then restores, builds and tests `NanoVideo.sln`. Restrict managed tests with `-Filter 'FullyQualifiedName~NanoVideo.Export.Tests'`. Before Rider or direct dotnet commands run the native build for the same configuration. For missing libraries check RID, configuration and installation directory. Rebuild after header or SDK changes.

Script tests verify version rules, cache digests, argument conflicts, release merging and manifest validation in system temporary storage. With makensis available they also compile an empty-payload test installer. Product repository tags and branches remain untouched.

## Debug runtime checks

Use the checkout SDK selected by `global.json`. Check the environment after moving a checkout or changing a lock file. `-CheckEnvironment` only validates prerequisites. On a prepared host, reuse matching native outputs for managed edits. For the full Debug build and test run, use `pwsh -NoProfile -File ./scripts/build.ps1 -Configuration Debug`. To isolate a failure in Rider or a test host, run the relevant steps below in order and stop at the first failure.

```sh
dotnet --version
pwsh -NoProfile -File ./build-native.ps1 -CheckEnvironment
pwsh -NoProfile -File ./build-native.ps1 -Configuration Debug
dotnet restore NanoVideo.sln
dotnet build NanoVideo.sln -c Debug --no-restore
dotnet test Tests/NanoVideo.Desktop.Ui.Tests -c Debug --no-build --filter "FullyQualifiedName~ImportRefreshTests"
dotnet run --project src/NanoVideo.Desktop -c Debug --no-build
```

1. Wait for the native script to finish staging and probing the ABI after CTest. Check `artifacts/native/<RID>/Debug/native-manifest.json`, the media and rendering libraries, and both `tools/ffmpeg` and `tools/ffprobe` with platform extensions.
2. Check the **launch directory** of the desktop or test host. The managed build copies native files by RID and configuration. Rebuild the target after repairing native output. The desktop also needs the export worker, the broker under `mcp/` and translations in `i18n/`.
3. For compiler server stalls retry the managed build with `-m:1 -p:UseSharedCompilation=false`. Distinguish failures to start a test host or open its socket from assertion failures. For packaged project-script failures inspect the [private SDK](#private-script-sdk), the installed `compiler-sdk.json` and the offline probe. A damaged package must surface its own SDK error even when another SDK is on PATH.

## Local portable package

```powershell
pwsh -NoProfile -File ./scripts/publish.ps1
```

[publish.ps1](../scripts/publish.ps1) defaults to `artifacts/releases/` with `NanoVideo-<RID>/`, a matching ZIP and `NanoVideo-<RID>.manifest.json`. Choose another destination with `-OutputDirectory`. Existing targets are protected from overwrite. Development packages require no release tag.

- The main directory includes `NanoVideo.Desktop`, `NanoVideo.Export.Worker` and `NanoVideo.Scripting`. Scripts stage self-contained publications separately with trimming, single-file and AOT off, compare SHA-256 for duplicate names before merging and keep Roslyn dependencies.
- Local service `mcp/NanoVideo.Mcp` separately includes ASP.NET Core and the MCP SDK. `NanoVideo.Mcp.Protocol.dll` in both directories must match byte for byte. The root includes client configuration dependencies and `Skills/nanovideo-mcp/SKILL.md`. Verification compares the Skill source and runs service `--version`. Packaging and version detection leave client registration untouched.
- SDK ffmpeg and ffprobe ship by default. `-ToolsDirectory` selects a compatible tools root or bin. Set `NANOVIDEO_FFMPEG` and `NANOVIDEO_FFPROBE` for explicit runtime tools. Audio playback uses CoreAudio or WASAPI.
- Scripts check product modules including precompiled built-ins that ship with the engine and register automatically, four entry points, native dependencies, language resources, templates, node groups and 30 transitions. All twelve built-in templates use the current project format. Script execution must return 1.75. Then a temporary short production with isolated external tool paths is exported via packaged `--export` and checked for decodable video with three H.264 frames and AAC.
- Distribute the root [LICENSE](../LICENSE) and [third-party notices](../THIRD-PARTY-NOTICES.md). macOS licenses go in `NanoVideo.app/Contents/Resources` and Windows licenses in the release directory. Third-party components of custom SDKs may supply licenses under `share/licenses/<name>/`. Before release check actual dependencies and provision of corresponding source code.

### Private script SDK

[compiler-sdk.json](../scripts/build/compiler-sdk.json) pins the host-specific, complete .NET SDK archives and SHA-512 values from [Microsoft release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json). Update both architectures together within the `global.json` feature band. Publication verifies and reuses `.dependencies/downloads/`, extracts the archive into `Contents/Resources/dotnet/` on macOS or `dotnet/` on Windows, and includes the license, notices and SDK identity in the release. macOS signs nested native code. Windows installers include the SDK in their managed files. The offline `--compiler-probe` uses an empty PATH, compiles a fresh project, then runs it through the execution worker. Installation leaves the system SDK and PATH unchanged.

## Versions and installers

[release.ps1](../release.ps1) uses complete Git history. Official packages require a tag pointing at HEAD in `rel/beta/x.y.z.n` or `rel/stable/x.y.z.n` format with components from 0–65534. Without `-Tag`, exactly one eligible release tag must point at HEAD. `-Version` only checks that the four numbers match. Test packages use explicit `-Tag` and `-Force`. The tag may be absent but cannot point elsewhere. Scripts never create, move or push tags or upload artifacts.

```powershell
pwsh -NoProfile -File ./release.ps1 -Tag rel/beta/1.2.3.4 -Force
pwsh -NoProfile -File ./release.ps1 -Tag rel/stable/1.2.3.5 -Version 1.2.3.5
```

| Item | Beta example | Stable example |
| --- | --- | --- |
| Product version | 1.2.3-beta.4 | 1.2.3 |
| Channel sequence | 4 | 5 |
| Assembly version | 1.2.3.0 | 1.2.3.0 |
| File version with 88 reachable commits | 1.2.3.88 | 1.2.3.88 |
| macOS short version and build | 1.2.3 and 88 | 1.2.3 and 88 |

System build number is `git rev-list --count HEAD`, from 1–65534. Each release defaults to a separate `artifacts/releases/<RID>/<timestamp>-<identifier>/` directory. The manifest includes test-package flag, commit SHA, release tag, channel, sequence, build, dependency versions and digests of binaries, ZIP and installer.

### macOS

Mac produces a portable ZIP and DMG. Sign libraries and internal executables before the complete app and check signature and arm64 architecture. The DMG includes an Applications link. Scripts verify the image, mount read-only, recheck the app and unmount. Local ad hoc signing is the default. Pass `-SigningIdentity` to override. Apple notarization is separate.

```sh
ditto -x -k artifacts/releases/NanoVideo-osx-arm64.zip artifacts/check-mac
codesign --verify --deep --strict artifacts/check-mac/NanoVideo.app
```

### Windows

NSIS 3.11+ is the default. The dependency script can install it with Scoop. For an existing compiler pass `-NsisPath` during setup and release. Nano Installer requires a matching 1.x CLI and Windows x64 template supporting layout 2 and protocol 2. Both commands accept `-NanoInstallerPath` when outside PATH. An unavailable selected compiler stops the build.

```powershell
pwsh -NoProfile -File ./install-dependency.ps1 -Installer nano
pwsh -NoProfile -File ./release.ps1 -Installer nano -Tag rel/beta/1.2.3.4 -Force
```

Both installers use NanoVideo as product identity and default to current user installation. Interactive wizards display the same GPLv3 and require acceptance. Both support per-user and all-user scopes, Start menu shortcuts and optional desktop shortcuts. Uninstall removes registered application files and preserves personal projects and settings.

Nano Installer can migrate a matching NSIS installation using its uninstall entry and `install-state.ini`. For the reverse migration NSIS requests uninstalling the Nano edition first. Nano checks configuration syntax before building and runs verify afterward. Keep matching `.sig.json` files for Nano detached signatures. Default builds lack Windows publisher signatures.

## Delivery verification

Extract the ZIP to a fresh directory. On macOS verify the whole app with `codesign --verify --deep --strict "$APP"`. On Windows check `mcp\NanoVideo.Mcp.exe` and `Skills\nanovideo-mcp\SKILL.md` under the install directory. Upgrade or uninstall should stop if the service remains in use. Run [isolated startup and release verification](mcp.md#isolated-startup-and-release-verification) with the native workbench and real MCP SDK. Store test configuration separately to protect everyday clients and script permissions.

1. Launch from the extracted, mounted or installed directory. Remove developer media tool variables, switch to an unrelated directory and run `NanoVideo.Desktop --export <project-path> <new-file.mp4>`. Check picture, audio, chapters, script authorization and files left after cancellation.
2. Audition a v1 project, scrub and export a clip with transitions. Record device, OS, driver, requested mode, actual backend, first-frame fallback and behavior with GPU unavailable.
3. On Windows use an isolated account to verify both scopes, same-installer upgrades, NSIS-to-Nano migration, reverse migration prompt, in-use files, directories containing Chinese and spaces and preservation of user data after uninstall. Record actual platform and device results separately.
