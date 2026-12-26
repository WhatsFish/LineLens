#requires -Version 5.1
[CmdletBinding()]
param([string]$Path)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$project = [xml](Get-Content -LiteralPath "$PSScriptRoot\..\LineLens\LineLens.csproj" -Raw)
$properties = $project.Project.PropertyGroup
$version = "$($properties.VersionPrefix)-$($properties.VersionSuffix)"
if (!$Path) { $Path = "$PSScriptRoot\out\LineLens-$version-win-x64.zip" }
$package = Get-Item -LiteralPath $Path
$hash = (Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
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
    if ($package.Extension -eq '.msix') {
        $inputs = @('AppxManifest.xml')
        $metadata = @('AppxBlockMap.xml', '[Content_Types].xml', 'Assets\Logo44.png', 'Assets\Logo50.png', 'Assets\Logo150.png')
    } else {
        $inputs = @('LineLens.cmd', 'README.txt')
        $metadata = @()
    }
    foreach ($file in $inputs) {
        if ((Get-FileHash -LiteralPath "$test\$file").Hash -ne (Get-FileHash -LiteralPath "$PSScriptRoot\$file").Hash) {
            throw "Unexpected $file"
        }
    }
    Assert-X64 "$test\app\LineLens.exe"
    Assert-X64 "$test\app\coreclr.dll"
    $product = (Get-Item -LiteralPath "$test\app\LineLens.dll").VersionInfo.ProductVersion
    if ($product.Split('+')[0] -ne $version) { throw "Unexpected application version: $product" }
    $options = (Get-Content -LiteralPath "$test\app\LineLens.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions
    $deps = Get-Content -LiteralPath "$test\app\LineLens.deps.json" -Raw | ConvertFrom-Json
    $target = $deps.runtimeTarget.name
    if ($target -ne '.NETCoreApp,Version=v10.0/win-x64' -or
        $options.includedFrameworks.name -notcontains 'Microsoft.NETCore.App' -or
        $options.includedFrameworks.name -notcontains 'Microsoft.WindowsDesktop.App') {
        throw 'Expected self-contained .NET 10 for Windows x64 with WPF.'
    }

    $expected = @{}
    foreach ($name in $inputs + $metadata + @('licenses\LineLens.txt', 'licenses\NETCore.txt',
        'licenses\WindowsDesktop.txt', 'licenses\THIRD-PARTY-NOTICES.TXT', 'licenses\Windows-SDK.txt',
        'app\LineLens.exe', 'app\LineLens.deps.json', 'app\LineLens.runtimeconfig.json', 'app\LineLens.dll',
        'app\hostfxr.dll', 'app\hostpolicy.dll', 'app\coreclr.dll', 'app\System.Private.CoreLib.dll',
        'app\PresentationFramework.dll', 'app\Microsoft.Windows.SDK.NET.dll', 'app\WinRT.Runtime.dll')) {
        $expected[$name] = $true
    }
    foreach ($library in $deps.targets.$target.PSObject.Properties.Value) {
        foreach ($group in 'runtime', 'native') {
            foreach ($name in $library.$group.PSObject.Properties.Name) {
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
