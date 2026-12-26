# Windows x64 preview

**[Windows 0.7.0 public preview](https://github.com/WhatsFish/LineLens/releases/tag/windows-v0.7.0)** ·
[Download the x64 ZIP](https://github.com/WhatsFish/LineLens/releases/download/windows-v0.7.0/LineLens-0.7.0-trial-win-x64.zip) ·
[SHA-256](https://github.com/WhatsFish/LineLens/releases/download/windows-v0.7.0/LineLens-0.7.0-trial-win-x64.zip.sha256)

On Windows 11 22H2 or newer, exit any earlier copy from the tray, use **Extract All**
and double-click `LineLens.cmd` (or `app\LineLens.exe`). Keep the folder intact.
The .NET 10 desktop runtime is included; no SDK or runtime installation is needed.
The preview is unsigned and has no package identity, so [Windows.Media.Ocr is unsupported](https://learn.microsoft.com/uwp/api/windows.media.ocr)
even if it works locally. English (US) OCR is a separate Windows feature.

## Build and check

Only source builds require the SDK. Run from the desired revision at the repository root in Windows PowerShell 5.1.
To reproduce this preview, use tag `windows-v0.7.0` and set `$env:SatelliteResourceLanguages = 'zh-Hans;zh-Hant'` for the build.
The builder uses `%LOCALAPPDATA%\LineLens\dotnet\dotnet.exe` if present, otherwise
`dotnet.exe` on PATH. Use a .NET 10 SDK (tested with 10.0.405). First restore needs
NuGet access; add `-Offline` once the Windows reference and runtime packs are cached.

```powershell
.\windows\packaging\build.ps1
.\windows\packaging\verify.ps1
```

Each build publishes into a fresh directory, verifies the archive and replaces
`windows\packaging\out\LineLens-0.7.0-trial-win-x64.zip` and its `.sha256` sidecar.
To keep an earlier build of the same version, pass `-OutputDirectory` with a new
directory to the builder and `-Path` with its ZIP to the verifier.
The project version determines the filename. Settings shows the version and the
first ten characters of the source revision (or a module ID for source archives).
Only use outputs from a successful run. Verification checks the digest, extracts
into a new path with spaces, and checks the launcher, x64 host and CLR, WPF,
WinRT, application version, dependency files and notices against the expected layout. Run the verifier
from the matching checkout. A checksum detects corruption, not publisher identity.

Local offline builds produced identical ZIPs on repeat runs. The verifier rejected
a bad digest, an x86 host, extra settings or symbols, and a missing WPF assembly.
The verifier does **not** launch the app. The 0.7.0 preview was also checked
with an isolated host loading the extracted runtime and app assemblies for
local sample OCR and follow capture. A clean-machine launcher test without a
preinstalled .NET runtime remains outstanding. The capture hotkey can send text
to a configured model.

## Optional unsigned MSIX

With Windows SDK `MakeAppx.exe` on PATH or in the default x64 SDK tools directory
(tested with 10.0.19041.0), build both formats from the same publish:

```powershell
.\windows\packaging\build.ps1 -Msix
.\windows\packaging\verify.ps1 -Path .\windows\packaging\out\LineLens-win-x64-unsigned.msix
```

MakeAppx validation and a local unpack comparison passed. The app and license
files matched the ZIP. MSIX timestamps can change its digest between builds.
**This unsigned package is not an installer to distribute.** No signing,
installation or packaged OCR test is performed.

Before distribution, replace the placeholder identity in `AppxManifest.xml`,
increment its four-part version and rebuild. For sideloading, `Publisher` must
exactly match the subject of a trusted code-signing certificate. [Sign and verify](https://learn.microsoft.com/windows/msix/package/signing-package-overview)
with SHA-256, then recompute the checksum after signing. For Store distribution,
use the assigned identity and account for the restricted `runFullTrust` capability.
Install and launch via Start, confirm package identity, then test sample OCR,
window capture, settings, upgrade and uninstall on a clean Windows machine.
