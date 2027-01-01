#requires -Version 5.1
[CmdletBinding()]
param([string]$Path, [switch]$RequireVCRedist, [switch]$Store, [switch]$ReleaseZip,
    [ValidatePattern('^[0-9a-fA-F]{64}$')][string]$SetupZipSha256)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$project = [xml](Get-Content -LiteralPath "$PSScriptRoot\..\LineLens\LineLens.csproj" -Raw)
$properties = $project.Project.PropertyGroup
$version = "$($properties.VersionPrefix)-$($properties.VersionSuffix)"
if (!$Path) { $Path = "$PSScriptRoot\out\LineLens-$version-win-x64.zip" }
$package = Get-Item -LiteralPath $Path
$hash = (Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$isReleaseZip = $package.Extension -eq '.zip' -and
    $hash -eq 'ff30de30a5d2a77dde5e1aa0e284e10934f4188f02261cc101a5adc6f078b83e'
if ($ReleaseZip -and !$isReleaseZip) {
    throw 'Expected the original Windows 0.7.1 preview ZIP; review the release digest before updating this pin.'
}
if ($SetupZipSha256) {
    if ($isReleaseZip -or $ReleaseZip -or $Store -or $package.Name -cne "LineLens-$version-win-x64.zip") {
        throw 'Setup requires the current preview ZIP, not a Store or archived package.'
    }
    if ($hash -ne $SetupZipSha256) { throw 'Setup input does not match the approved ZIP SHA-256.' }
}
if ($Store -and ($package.Extension -ne '.msix' -or $RequireVCRedist)) {
    throw 'Store validation requires an MSIX without an installer.'
}
$checksum = Get-Content -LiteralPath "$($package.FullName).sha256" -Raw
if ($checksum.TrimEnd() -ne "$hash  $($package.Name)") { throw "SHA-256 mismatch: $($package.Name)" }

function Assert-X64($File) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($File))
    try {
        $reader.BaseStream.Position = 0x3c
        $reader.BaseStream.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) {
            throw "Not an x64 PE file: $File"
        }
    } finally { $reader.Dispose() }
}

$test = New-Item -ItemType Directory -Path "$PSScriptRoot\out\Extract test $([IO.Path]::GetRandomFileName())"
try {
    [IO.Compression.ZipFile]::ExtractToDirectory($package.FullName, $test.FullName)
    $isSubmission = $false
    $isArchive = $isReleaseZip
    if ($package.Extension -eq '.msix') {
        . "$PSScriptRoot\msix-assets.ps1"
        $inputs = @('AppxManifest.xml')
        $metadata = @('AppxBlockMap.xml', '[Content_Types].xml')
        if ($Store) {
            $manifest = Get-Content -LiteralPath "$test\AppxManifest.xml" -Raw -Encoding UTF8
            $packageVersion = ([xml]$manifest).Package.Identity.Version
            switch ($packageVersion) {
                '1.7.1.0' { $isArchive = $true }
                '1.7.2.0' {
                    # This version is reserved for the exact unsigned submission, not a rebuild.
                    if ($hash -ne '3757137b05b48eba70b3c6de28a10e9369fe9bc684128d7668a3d5a100418824') {
                        throw 'Not the original 1.7.2.0 Store submission.'
                    }
                    $isSubmission = $true
                    $version = '0.7.1-store.2'
                }
                $sourceStoreVersion { $version = "$sourceStorePrefix-$sourceStoreSuffix" }
                default { throw "Unexpected Store version: $packageVersion" }
            }
            if ($manifest -cne (Get-StoreManifest $packageVersion)) { throw 'Unexpected Store manifest.' }
            $metadata += $inputs
            $inputs = @()
            $metadata += 'resources.pri'
            $map = [xml](Get-Content -LiteralPath "$test\AppxBlockMap.xml" -Raw -Encoding UTF8)
            if ($map.BlockMap.HashMethod -cne 'http://www.w3.org/2001/04/xmlenc#sha256') { throw 'Expected SHA-256 block map.' }
        }
        Add-Type -AssemblyName System.Drawing
        foreach ($item in (Get-MsixLogos $Store.IsPresent).GetEnumerator()) {
            $file = "Assets\$($item.Key)"
            $metadata += $file
            $image = [Drawing.Image]::FromFile("$test\$file")
            try {
                if ($image.RawFormat.Guid -ne [Drawing.Imaging.ImageFormat]::Png.Guid -or
                    $image.Width -ne $item.Value -or $image.Height -ne $item.Value) { throw "Invalid $file" }
            } finally { $image.Dispose() }
        }
    } else {
        $inputs = @('LineLens.cmd', 'README.txt')
        $metadata = @()
    }
    foreach ($file in $inputs) {
        # The pinned archive already authenticates its pre-consent quick start.
        if ($isReleaseZip -and $file -eq 'README.txt') { continue }
        if ((Get-FileHash -LiteralPath "$test\$file").Hash -ne (Get-FileHash -LiteralPath "$PSScriptRoot\$file").Hash) {
            throw "Unexpected $file"
        }
    }
    Assert-X64 "$test\app\LineLens.exe"
    Assert-X64 "$test\app\coreclr.dll"
    $product = (Get-Item -LiteralPath "$test\app\LineLens.dll").VersionInfo.ProductVersion
    if ($isArchive) { $version = '0.7.1-preview' }
    if ($product.Split('+')[0] -ne $version) { throw "Unexpected application version: $product" }
    if ($isArchive -and $product -cne '0.7.1-preview+0b1a51d4ede4401a9ca9c7777f7de34196bcfabc') {
        throw 'Unexpected application revision in archived preview.'
    }
    if (($Store -or $SetupZipSha256) -and ($product -cnotmatch '\+[0-9a-f]{40}$' -or
        $product -cne (Get-Item -LiteralPath "$test\app\LineLens.exe").VersionInfo.ProductVersion)) {
        throw 'Expected matching app host and DLL revisions.'
    }
    if ($SetupZipSha256 -and (Get-Item -LiteralPath "$test\app\LineLens.exe").VersionInfo.FileVersion -ne "$($properties.VersionPrefix).0") {
        throw 'Unexpected application file version for in-place upgrades.'
    }
    $options = (Get-Content -LiteralPath "$test\app\LineLens.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions
    $deps = Get-Content -LiteralPath "$test\app\LineLens.deps.json" -Raw | ConvertFrom-Json
    $target = $deps.runtimeTarget.name
    if ($target -ne '.NETCoreApp,Version=v10.0/win-x64' -or
        $options.includedFrameworks.name -notcontains 'Microsoft.NETCore.App' -or
        $options.includedFrameworks.name -notcontains 'Microsoft.WindowsDesktop.App') {
        throw 'Expected self-contained .NET 10 for Windows x64 with WPF.'
    }

    $expected = @{}
    $models = [xml](Get-Content -LiteralPath "$PSScriptRoot\..\ocr\Models.props" -Raw)
    $digests = @{
        'app\Microsoft.ML.OnnxRuntime.dll' = '5e83437cb5c97d17fc959f35982ce1f0e90281515dafbacbc158b27bc2e972a3'
        'app\System.Numerics.Tensors.dll' = '9d96dc759fdb54cbc3c26ee65cfd78ff32e3745f418119cc0811e63d3f29ecb9'
        'licenses\PaddleOCR.txt' = (Get-FileHash -LiteralPath "$PSScriptRoot\PaddleOCR.txt").Hash
    }
    if (!$isArchive -and !$isSubmission) {
        $digests['app\ECDICT.sqlite'] = (Get-FileHash -LiteralPath "$PSScriptRoot\..\..\shared\ECDICT.sqlite").Hash
        $digests['app\ECDICT-LICENSE.txt'] = (Get-FileHash -LiteralPath "$PSScriptRoot\..\..\shared\ECDICT-LICENSE.txt").Hash
        $digests['app\models.dev-LICENSE.txt'] = (Get-FileHash -LiteralPath "$PSScriptRoot\..\..\shared\models.dev-LICENSE.txt").Hash
        $digests['app\provider-icons-LICENSE.txt'] = (Get-FileHash -LiteralPath "$PSScriptRoot\..\..\shared\provider-icons\LICENSE.txt").Hash
    }
    foreach ($asset in $models.Project.ItemGroup[0].OcrNative) {
        $digests["app\$($asset.Include)"] = $asset.Sha256
    }
    foreach ($asset in $models.Project.ItemGroup[0].OcrFile) {
        $digests["app\ocr\$($asset.Include)"] = $asset.Sha256
    }
    $vc = 'prerequisites\VC_redist.x64.exe'
    if ($RequireVCRedist -or ($package.Extension -eq '.zip' -and (Test-Path -LiteralPath "$test\$vc"))) {
        $digests[$vc] = 'cc0ff0eb1dc3f5188ae6300faef32bf5beeba4bdd6e8e445a9184072096b713b'
    }
    foreach ($name in $digests.Keys) {
        if ((Get-FileHash -LiteralPath "$test\$name").Hash -ne $digests[$name]) { throw "Unexpected package dependency: $name" }
        $expected[$name] = $true
    }
    Assert-X64 "$test\app\onnxruntime.dll"
    if (!$deps.libraries.'Microsoft.ML.OnnxRuntime.Managed/1.24.4' -or !$deps.libraries.'System.Numerics.Tensors/9.0.0') {
        throw 'Unexpected managed OCR dependencies.'
    }
    foreach ($name in $inputs + $metadata + @('licenses\LineLens.txt', 'licenses\NETCore.txt',
        'licenses\OnnxRuntime.txt', 'licenses\OnnxRuntime-Notices.txt', 'licenses\OnnxRuntime-Privacy.md',
        'licenses\Tensors.txt', 'licenses\Tensors-Notices.txt',
        'licenses\WindowsDesktop.txt', 'licenses\THIRD-PARTY-NOTICES.TXT', 'licenses\Windows-SDK.txt',
        'app\LineLens.exe', 'app\LineLens.deps.json', 'app\LineLens.runtimeconfig.json', 'app\LineLens.dll',
        'app\hostfxr.dll', 'app\hostpolicy.dll', 'app\coreclr.dll', 'app\System.Private.CoreLib.dll',
        'app\PresentationFramework.dll', 'app\Microsoft.Windows.SDK.NET.dll', 'app\WinRT.Runtime.dll')) {
        $expected[$name] = $true
    }
    foreach ($library in $deps.targets.$target.PSObject.Properties.Value) {
        foreach ($group in 'runtime', 'native') {
            foreach ($name in $library.$group.PSObject.Properties.Name) {
                # NuGet records these by package path; publish flattens both DLLs listed above.
                if ($group -eq 'runtime' -and $name -in @('lib/net8.0/Microsoft.ML.OnnxRuntime.dll',
                    'lib/net9.0/System.Numerics.Tensors.dll')) { continue }
                if ($name -notmatch '^([\w.-]+\.dll|createdump\.exe)$') { throw "Unexpected dependency: $name" }
                $expected["app\$name"] = $true
            }
        }
    }
    foreach ($file in Get-ChildItem -LiteralPath $test.FullName -Recurse -Force -File) {
        $name = $file.FullName.Substring($test.FullName.Length + 1)
        if (!$file.Length) { throw "Empty file: $name" }
        # WPF satellite assemblies aren't listed in the app's deps.json.
        if ($name -match '^app\\[a-z]{2}(-[a-z]+)?\\[\w.]+\.resources\.dll$') { continue }
        if (!$expected.ContainsKey($name)) { throw "Unexpected file: $name" }
        $expected.Remove($name)
    }
    if ($expected.Count) { throw "Missing files: $($expected.Keys -join ', ')" }
    Write-Host "Verified $($package.Name) ($hash)"
} finally {
    Remove-Item -LiteralPath $test.FullName -Recurse -Force
}
