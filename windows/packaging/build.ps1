#requires -Version 5.1
[CmdletBinding()]
param([switch]$Offline, [switch]$Msix, [string]$OutputDirectory = "$PSScriptRoot\out", [string]$VCRedist,
    [ValidateNotNullOrEmpty()][string]$StoreZip, [switch]$Store)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem

$dotnet = "$env:LOCALAPPDATA\LineLens\dotnet\dotnet.exe"
if (!(Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet.exe' }
$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$isStore = $Store -or $StoreZip

function Complete-Package($Path) {
    $hash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $([IO.Path]::GetFileName($Path))" | Set-Content -LiteralPath "$Path.sha256" -Encoding ASCII
    & "$PSScriptRoot\verify.ps1" -Path $Path -RequireVCRedist:([bool]$VCRedist) -Store:$isStore
    Move-Item -LiteralPath $Path, "$Path.sha256" -Destination $out -Force:(!$isStore)
    Write-Host "Verified SHA-256: $hash  $([IO.Path]::GetFileName($Path))"
}

function New-DesktopPackage {
    $name = 'LineLens-win-x64-unsigned.msix'
    if ($isStore) {
        $packageVersion = if ($Store) { $sourceStoreVersion } else { '1.7.1.0' }
        $manifest = Get-StoreManifest $packageVersion
        $name = "LineLens-Store-$packageVersion-x64.msix"
        if ((Test-Path -LiteralPath "$out\$name") -or (Test-Path -LiteralPath "$out\$name.sha256")) {
            throw 'Choose a fresh output directory for the Store candidate.'
        }
        [IO.File]::WriteAllText("$stage\AppxManifest.xml", $manifest, [Text.UTF8Encoding]::new($false))
    } else {
        Copy-Item -LiteralPath "$PSScriptRoot\AppxManifest.xml" -Destination $stage
    }
    if (!$Store) { Remove-Item -LiteralPath "$stage\LineLens.cmd", "$stage\README.txt" }
    Add-Type -AssemblyName System.Drawing
    $assets = New-Item -ItemType Directory -Path "$work\resources\Assets"
    $icon = [Drawing.Image]::FromFile("$PSScriptRoot\..\..\Icon.png")
    try {
        foreach ($item in (Get-MsixLogos $isStore).GetEnumerator()) {
            $logo = [Drawing.Bitmap]::new($icon, $item.Value, $item.Value)
            try { $logo.Save("$assets\$($item.Key)", [Drawing.Imaging.ImageFormat]::Png) }
            finally { $logo.Dispose() }
        }
    } finally { $icon.Dispose() }

    if ($isStore) {
        $makePri = Join-Path (Split-Path -Parent $makeAppx) 'MakePri.exe'
        $configPath = "$work\pri.xml"
        & $makePri createconfig /cf $configPath /dq zh-CN /pv 10.0.0 | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'MakePri createconfig failed.' }
        # Index only the artwork, keeping all scales together in one x64 package.
        $pri = [xml](Get-Content -LiteralPath $configPath -Raw -Encoding UTF8)
        [void]$pri.resources.RemoveChild($pri.resources.packaging)
        $pri.Save($configPath)
        & $makePri new /pr "$work\resources" /cf $configPath /mn "$stage\AppxManifest.xml" /of "$stage\resources.pri" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw 'MakePri indexing failed.' }
    }
    Move-Item -LiteralPath $assets.FullName -Destination $stage
    $package = "$work\$name"
    $log = & $makeAppx pack /d $stage /p $package /h SHA256 /no
    if ($LASTEXITCODE -ne 0) { throw "MakeAppx failed:`n$($log -join "`n")" }
    Complete-Package $package
}

if ($Msix -or $isStore) {
    . "$PSScriptRoot\msix-assets.ps1"
    if ($VCRedist) { throw 'The standalone VC++ installer is only for ZIP deployments.' }
    if (($Msix -and $isStore) -or ($Store -and $StoreZip)) { throw 'Choose exactly one MSIX source.' }
    $makeAppx = (Get-Command MakeAppx.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    if (!$makeAppx) {
        $makeAppx = Get-ChildItem "${env:ProgramFiles(x86)}\Windows Kits\10\bin\10.*\x64\MakeAppx.exe" -File |
            Sort-Object { [version]$_.Directory.Parent.Name } -Descending | Select-Object -First 1 -ExpandProperty FullName
    }
    if (!$makeAppx) { throw 'MSIX requires MakeAppx.exe from the Windows SDK.' }
}

$work = New-Item -ItemType Directory -Path "$out\$([IO.Path]::GetRandomFileName())"
$stage = "$work\stage"
$previousCertificate = $env:DOTNET_GENERATE_ASPNET_CERTIFICATE
$previousTelemetry = $env:DOTNET_CLI_TELEMETRY_OPTOUT
$previousWorkloadCheck = $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE
try {
    if ($StoreZip) {
        $source = Get-Item -LiteralPath $StoreZip
        & "$PSScriptRoot\verify.ps1" -Path $source.FullName -ReleaseZip
        [IO.Compression.ZipFile]::ExtractToDirectory($source.FullName, $stage)
        New-DesktopPackage
        return
    }
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
    $sdk = & $dotnet --version
    if ($LASTEXITCODE -ne 0 -or $sdk -notmatch '^10\.') { throw 'A .NET 10 SDK is required to build.' }
    $restore = @()
    if ($Offline) {
        # An empty feed leaves only the local NuGet package cache available.
        $feed = New-Item -ItemType Directory -Path "$work\feed"
        $restore = @('--source', $feed.FullName, '-p:OcrOffline=true')
    }
    if ($Store) { $restore += @("-p:VersionPrefix=$sourceStorePrefix", "-p:VersionSuffix=$sourceStoreSuffix") }
    & $dotnet publish "$PSScriptRoot\..\LineLens\LineLens.csproj" -c Release -r win-x64 --self-contained true `
        --artifacts-path "$work\build" -o "$stage\app" -p:DebugType=None -p:DebugSymbols=false `
        -p:ContinuousIntegrationBuild=true -p:OcrEvaluation=false @restore
    if ($LASTEXITCODE -ne 0) { throw 'LineLens publish failed.' }

    $projectAssets = Get-Content -LiteralPath "$work\build\obj\LineLens\project.assets.json" -Raw -Encoding UTF8 | ConvertFrom-Json
    $cache = $projectAssets.project.restore.packagesPath
    $config = Get-Content -LiteralPath "$stage\app\LineLens.runtimeconfig.json" -Raw | ConvertFrom-Json
    $versions = @{}
    foreach ($framework in $config.runtimeOptions.includedFrameworks) { $versions[$framework.name] = $framework.version }
    $core = "$cache\microsoft.netcore.app.runtime.win-x64\$($versions['Microsoft.NETCore.App'])"
    $desktop = "$cache\microsoft.windowsdesktop.app.runtime.win-x64\$($versions['Microsoft.WindowsDesktop.App'])"
    $licenses = New-Item -ItemType Directory -Path "$stage\licenses"
    Copy-Item -LiteralPath "$PSScriptRoot\..\..\LICENSE" -Destination "$licenses\LineLens.txt"
    Copy-Item -LiteralPath "$core\LICENSE.TXT" -Destination "$licenses\NETCore.txt"
    Copy-Item -LiteralPath "$core\THIRD-PARTY-NOTICES.TXT" -Destination $licenses
    Copy-Item -LiteralPath "$desktop\LICENSE" -Destination "$licenses\WindowsDesktop.txt"
    $ort = "$cache\microsoft.ml.onnxruntime\1.24.4"
    $tensors = "$cache\system.numerics.tensors\9.0.0"
    Copy-Item -LiteralPath "$ort\LICENSE" -Destination "$licenses\OnnxRuntime.txt"
    Copy-Item -LiteralPath "$ort\ThirdPartyNotices.txt" -Destination "$licenses\OnnxRuntime-Notices.txt"
    Copy-Item -LiteralPath "$ort\Privacy.md" -Destination "$licenses\OnnxRuntime-Privacy.md"
    Copy-Item -LiteralPath "$tensors\LICENSE.TXT" -Destination "$licenses\Tensors.txt"
    Copy-Item -LiteralPath "$tensors\THIRD-PARTY-NOTICES.TXT" -Destination "$licenses\Tensors-Notices.txt"
    Copy-Item -LiteralPath "$PSScriptRoot\PaddleOCR.txt" -Destination $licenses
    if ($VCRedist) {
        $prerequisites = New-Item -ItemType Directory -Path "$stage\prerequisites"
        Copy-Item -LiteralPath $VCRedist -Destination "$prerequisites\VC_redist.x64.exe"
    }
    'Microsoft.Windows.SDK.NET.Ref (Microsoft.Windows.SDK.NET.dll and WinRT.Runtime.dll): https://aka.ms/WinSDKLicenseURL' |
        Set-Content -LiteralPath "$licenses\Windows-SDK.txt" -Encoding ASCII
    if ($Store) {
        New-DesktopPackage
        return
    }
    Copy-Item -LiteralPath "$PSScriptRoot\LineLens.cmd", "$PSScriptRoot\README.txt" -Destination $stage

    $version = (Get-Item -LiteralPath "$stage\app\LineLens.dll").VersionInfo.ProductVersion.Split('+')[0]
    $zip = "$work\LineLens-$version-win-x64.zip"
    $archive = [IO.Compression.ZipFile]::Open($zip, 'Create')
    try {
        # Stable order and times keep repeat builds comparable on the same toolchain.
        foreach ($file in Get-ChildItem -LiteralPath $stage -File -Recurse -Force | Sort-Object FullName) {
            $name = $file.FullName.Substring($stage.Length + 1).Replace('\', '/')
            $entry = $archive.CreateEntry($name)
            $entry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
            $stream = $entry.Open()
            try {
                $source = $file.OpenRead()
                try { $source.CopyTo($stream) } finally { $source.Dispose() }
            } finally { $stream.Dispose() }
        }
    } finally { $archive.Dispose() }
    Complete-Package $zip

    if ($Msix) { New-DesktopPackage }
} finally {
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = $previousCertificate
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = $previousTelemetry
    $env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = $previousWorkloadCheck
    Remove-Item -LiteralPath $work.FullName -Recurse -Force
}
