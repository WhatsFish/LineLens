# Windows x64 preview

**[Windows 0.10.0 x64 preview](https://github.com/WhatsFish/LineLens/releases/tag/stable-0.10.0)** · [Unsigned Setup](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64-unsigned-setup.exe) · [Setup SHA-256](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64-unsigned-setup.exe.sha256) · [Fallback ZIP](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64.zip) · [ZIP SHA-256](https://github.com/WhatsFish/LineLens/releases/download/stable-0.10.0/LineLens-0.10.0-preview-win-x64.zip.sha256)

On Windows 11 22H2 or newer, exit any earlier copy from the tray and run
Setup (Simplified Chinese by default, English available). For the ZIP, use
**Extract All**, double-click `app\LineLens.exe` and keep the folder intact.
The .NET 10 desktop runtime is included. Install [Microsoft Visual C++ x64](https://aka.ms/vs/17/release/vc_redist.x64.exe)
14.44 or later if missing. The public ZIP does not include that installer.
The preview is unsigned and has no package identity. The optional [Windows.Media.Ocr fallback](https://learn.microsoft.com/uwp/api/windows.media.ocr)
is unsupported in unpackaged apps and requires the separate English (US) OCR feature.

**Bundled offline OCR.** Windows 0.10.0 ships PP-OCRv6
Tiny detection, Small recognition and the embedded character dictionary. CPU
inference uses Microsoft ONNX Runtime 1.24.4. No OCR pack, Windows package
identity or runtime model download is needed. The original system reader remains
an explicit fallback under the local capture menu.

## Build and check

Only source builds require the SDK. Run from the desired revision at the repository root in Windows PowerShell 5.1.
To reproduce the archived 0.7.1 preview, use tag `windows-v0.7.1` and set `$env:SatelliteResourceLanguages = 'zh-Hans;zh-Hant'` for the build.
The builder uses `%LOCALAPPDATA%\LineLens\dotnet\dotnet.exe` if present, otherwise
`dotnet.exe` on PATH. Use a .NET 10 SDK (tested with 10.0.405). First restore needs
NuGet access and downloads the pinned [model files and license](../ocr/Models.props)
to `windows\ocr\assets`. Build-time checks reject mismatched hashes. If a cached
file is damaged, remove just that file before rebuilding online. Use `-Offline`
once NuGet and model caches are populated. It disables both external feeds and
model downloads. Evaluation-only recognizers are never included by the builder.

```powershell
.\windows\packaging\build.ps1
.\windows\packaging\verify.ps1
```

Each build publishes into a fresh directory, verifies the archive and replaces
`windows\packaging\out\LineLens-X.Y.Z-preview-win-x64.zip` and its `.sha256` sidecar.
To keep an earlier build of the same version, pass `-OutputDirectory` with a new
directory to the builder and `-Path` with its ZIP to the verifier.
The project version determines the filename. Settings shows the version and the
first ten characters of the source revision (or a module ID for source archives).
Only use outputs from a successful run. Verification checks the digest, extracts
into a new path with spaces, and checks the launcher, x64 host and CLR, WPF,
WinRT, application version, model, dictionary, runtime hashes, dependency files and notices against the expected layout. Run the verifier
from the matching checkout. Source builds with the shared model catalog must
include its original `models.dev-LICENSE.txt`. The pinned 0.7.1 preview predates
the catalog. A checksum detects corruption, not publisher identity.

The CPU DLL imports MSVCP140, MSVCP140_1, VCRUNTIME140 and VCRUNTIME140_1.
Use the [Microsoft x64 redistributable](https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist)
14.44 or newer. Never copy DLLs from System32. For an offline ZIP, where
[redistribution terms](https://learn.microsoft.com/cpp/windows/redistributing-visual-cpp-files)
permit, pass `-VCRedist <path-to-VC_redist.x64.exe>` to `build.ps1`. Only the
[pinned Microsoft installer 14.44.35211.0](https://download.visualstudio.microsoft.com/download/pr/ced55bd0-7b56-4221-832d-ba87f2f40e8c/CC0FF0EB1DC3F5188AE6300FAEF32BF5BEEBA4BDD6E8E445A9184072096B713B/VC_redist.x64.exe)
is accepted. Verify its Microsoft Authenticode signature before use. Check that
variant with `verify.ps1 -Path <zip> -RequireVCRedist`. Neither script nor the
app installs the prerequisite. MSIX builds do not include this installer.

Local offline builds produced identical ZIPs on repeat runs. The verifier rejected
a bad digest, an x86 host, extra settings or symbols, and a missing WPF assembly.
The verifier does **not** launch the app. The 0.7.0 preview was also checked
with an isolated host loading the extracted runtime and app assemblies for
local sample OCR and follow capture. A clean-machine launcher test without a
preinstalled .NET runtime remains outstanding. The capture hotkey can send text
to a configured model.

## Standalone Windows preview installer

For a joint release, run the Windows release ZIP workflow with the installer option enabled. It builds Setup from the verified ZIP, checks the installed revision, repeats installation and tests uninstall on the hosted runner.

For local packaging, use Windows PowerShell 5.1 and [Inno Setup 7.1.1](https://jrsoftware.org/isdl.php)
with its official Simplified Chinese translation and English defaults. From
the frozen release commit, use the matching `LineLens-X.Y.Z-preview-win-x64.zip`
and adjacent `.zip.sha256` from the verified build above. Pass the 64 hex digits
recorded by that build as `$approvedZipSha256`, not a digest computed from an
untrusted download. The installer builder does not rebuild the app. It checks
the approved digest, sidecar, project version, filename, host/DLL revisions,
file version and dependencies. The 0.7.1 pin remains for `-StoreZip` only.

```powershell
$version = ([xml](Get-Content .\windows\LineLens\LineLens.csproj -Raw)).Project.PropertyGroup.VersionPrefix
$zip = ".\windows\packaging\out\LineLens-$version-preview-win-x64.zip"
.\windows\packaging\build-setup.ps1 -Zip $zip -ZipSha256 $approvedZipSha256 -Iscc $iscc
```

For a joint `stable-X.Y.Z` release or a Windows-only `windows-vX.Y.Z`
prerelease (`--prerelease --latest=false`), attach the fallback ZIP and
`LineLens-X.Y.Z-preview-win-x64-unsigned-setup.exe`, each with `.sha256`
appended to the complete filename for its checksum. Use only one installer:
`-Sign` removes `unsigned-`. Use `-OutputDirectory` for repeat builds;
existing installer outputs are never replaced. The default is an **unsigned preview**, not a Store
bootstrapper. Windows or organizational policy may block it. Never advise
users to disable protections. Preserve the [Inno Setup license](https://jrsoftware.org/isinfo.php)
notices in the compiler's original wizard and uninstaller.
Each interactive run starts with Simplified Chinese selected. Choose English
in the opening dialog, or use `/LANG=en` or `/LANG=zh` for a specific language.
This choice applies to Setup and uninstall, not the app.
The wizard installs under `%LOCALAPPDATA%\Programs\LineLens`, creates a Start
menu shortcut and optionally a desktop shortcut, and opens `app\LineLens.exe`
directly. Exit old copies from the tray first. Re-run the installer to update;
the fixed `AppId` keeps a single uninstall log. Remove via Settings → Apps →
Installed apps. Neither operation owns the settings or notebook in the separate
`%LOCALAPPDATA%\LineLens` directory. Existing portable folders are not removed.

The installer checks the machine's x64 runtime registration and four native
VC++ DLL versions before writing the application. If necessary it asks before
downloading the pinned Microsoft x64 installer, verifies SHA-256 and waits for
Microsoft's interactive setup. This step may need elevation. A declined,
failed or incomplete prerequisite stops installation; silent mode never installs
prerequisites. For offline machines, install the official prerequisite separately.
There is no VC++ redistributable inside this EXE.

Only after an approved signing identity and timestamp service are available,
pass `-Sign -SignTool $sdkSignTool -Thumbprint $approvedSigner -TimestampUrl $httpsRfc3161`.
This path signs a staged copy of the app, then uses Inno's `SignTool` callback
for the uninstaller, temporary setup binaries and installer. The thumbprint
identifies one certificate, not the file digest algorithm. File and RFC 3161
digests use SHA-256. Failed signing, invalid trust, a missing timestamp, or a
different signer aborts the build. Do not place private keys, PINs or passwords
in these scripts or on the command line. A hash is not proof of publisher identity.

For release testing use a disposable Windows 11 x64 account or VM to verify
installation with and without the runtime, cancellation and retry, both
shortcut choices, in-place upgrade, a locked application, launch and uninstall.
Check the actual Installed apps entry, retained test data and the app, Setup
and installed uninstaller signatures. Do not use a real profile for smoke tests.
Test both languages, including Chinese by default after an English install.
Compare hashes of synthetic `shortcuts.json`, `extraction.json` and
`Notebook.sqlite` with the app closed before and after upgrading and removing.
Finally test the actual in-app handoff from an older update-capable build;
the public 0.8.0 ZIP requires manual installation.

## Optional unsigned MSIX

With Windows SDK `MakeAppx.exe` on PATH or in the default x64 SDK tools directory
(tested with 10.0.19041.0), build both formats from the same publish. The
`-Msix` flag uses the **developer** manifest, not the reserved Store identity:

```powershell
.\windows\packaging\build.ps1 -Msix
.\windows\packaging\verify.ps1 -Path .\windows\packaging\out\LineLens-win-x64-unsigned.msix
```

MakeAppx validation and a local unpack comparison passed. The app and license
files matched the ZIP. MSIX timestamps can change its digest between builds.
**This unsigned package is not an installer to distribute.** No signing,
installation or packaged OCR test is performed.

For sideloading, `Publisher` in the developer manifest must
exactly match the subject of a trusted code-signing certificate. [Sign and verify](https://learn.microsoft.com/windows/msix/package/signing-package-overview)
with SHA-256, then recompute the checksum after signing.

## Local Microsoft Store candidate

Use `-Store` for a **local verification build**. It publishes directly
from source, not from the previously released ZIP. The Windows SDK's
`MakeAppx.exe` and `MakePri.exe` must be in the same directory. No installation,
registration, signing or submission is performed.

```powershell
$env:SatelliteResourceLanguages = 'zh-Hans;zh-Hant'
.\windows\packaging\build.ps1 -Store -Offline -OutputDirectory $newOutput
.\windows\packaging\verify.ps1 -Store -Path "$newOutput\LineLens-Store-1.7.3.0-x64.msix"
```

The Store package has its own [manifest](AppxManifest.Store.xml). Do not
substitute a rebuild for an existing submission:

| Store version | Application | Input |
| --- | --- | --- |
| `1.7.1.0` | `0.7.1-preview` | `-StoreZip $zip`: pinned original GitHub ZIP and sidecar, no text-sharing control |
| `1.7.2.0` | `0.7.1-store.2` | Original unsigned submission, with consent but before the shared catalog. Verify only: `verify.ps1 -Store -Path $originalMsix` checks its exact digest. |
| `1.7.3.0` | `0.8.0-store.3` | `-Store`: current source with consent and the shared catalog. Local builds do not change the submission or release. |

Use a fresh output directory. Keep the first field positive and the final
field zero; increase the [source package version](msix-assets.ps1) for
updates. The Store app prefix and suffix are pinned there separately from
standalone previews. The expected family is `WhatsFish.LineLens_a8q7rksj5cjv2`. The
entry point is the WPF `app\LineLens.exe` at medium integrity, not a script.
Only the original application, licenses, visual assets, resource index and
package metadata are included. The `.sha256` is for local verification only.

Use the [Desktop VCLibs framework](https://learn.microsoft.com/troubleshoot/developer/visualstudio/cpp/libraries/c-runtime-packages-desktop-bridge)
through the package graph, not a VC installer or copied runtime DLLs.
`14.0.33728.0` is the tested framework package version, **not** a DLL file
version. Its four VC libraries are `14.40.33728.0` here. All direct VC imports
resolved and off-screen OCR worked with those modules in an isolated component
test. The bundled ONNX Runtime was linked with 14.44. This does not establish
[toolset support](https://learn.microsoft.com/cpp/porting/binary-compat-2015-2017)
or prove that a clean Store installation will load the same modules. Resolve
that compatibility question before release; do not assume an installed
system-wide redistributable will fix a packaged dependency.

Before submitting, follow the [Store checklist](https://learn.microsoft.com/windows/apps/publish/store-readiness-checklist).
Verify Store dependency resolution and activation on a clean test device,
including first OCR, selected-window capture, hotkeys, tray, local settings,
notebook persistence, upgrade and removal. Run WACK, keyboard and accessibility
checks. Explain `runFullTrust` for the desktop WPF process, tray, registered
hotkeys and user-initiated window capture; no elevation is requested.
Provide a privacy policy URL, accurate screenshots, listing, age rating and
reviewer instructions for the local sample without an AI account. The Store
signs accepted packages. This unsigned candidate is not a sideload installer.
