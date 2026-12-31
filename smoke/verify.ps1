#requires -Version 5.1
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:TEST_ENVIRONMENT -ne 'github-hosted' -or
    $env:GITHUB_REPOSITORY -ne 'WhatsFish/LineLens' -or $env:GITHUB_REF -ne 'refs/heads/verify/windows-090-2727e56') {
    throw 'Disposable GitHub-hosted runner only'
}
$root = $env:GITHUB_WORKSPACE
$sha = '2727e56f1320d92ff769e7a326a565c9128dc3ec'
if ((git -C "$root\source" rev-parse HEAD) -ne $sha -or (git -C "$root\source" status --porcelain)) { throw 'Wrong checkout' }
$os = Get-CimInstance Win32_OperatingSystem
Write-Host "$($os.Caption) $($os.Version) $($os.OSArchitecture); source $sha"
$dest = "$env:LOCALAPPDATA\Programs\LineLens"
$data = "$env:LOCALAPPDATA\LineLens"
$reg = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\studio.linelens.windows_is1'
$start = Join-Path ([Environment]::GetFolderPath('Programs')) 'LineLens.lnk'
foreach ($item in $dest,$data,$reg,$start,"$env:LOCALAPPDATA\Denied") { if (Test-Path -LiteralPath $item) { throw 'Runner not fresh' } }
$zip = "$root\original\LineLens-0.9.0-preview-win-x64.zip"
$zipHash = '2da87712b28e01c885cbaadec528298576ea36f05ac7b9896657033b1561acc1'
$old = "$root\LineLens-0.8.5-preview-win-x64-unsigned-setup.exe"
$oldHash = 'f3f7347dba338dcc47f67dbe6032e92ec8b44da9b926c5660f45da775738d3d2'
$setup = "$root\tested\LineLens-0.9.0-preview-win-x64-unsigned-setup.exe"
function Assert-Hash($path, $digest) {
    if ((Get-FileHash -LiteralPath $path).Hash -ne $digest) { throw "Invalid digest: $path" }
}
function Download($url, $path, $digest) {
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $path -TimeoutSec 180
    Assert-Hash $path $digest
}
function Run-Installer($path, $label, $lang) {
    $log = "$env:RUNNER_TEMP\$label.log"
    $params = @('/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/LOG=`"$log`"")
    if ($lang) { $params += "/LANG=$lang" }
    $p = Start-Process -FilePath $path -ArgumentList $params -Wait -PassThru
    if ($p.ExitCode -ne 0) {
        if (Test-Path $log) { Get-Content $log -Tail 15 }
        throw "$label failed: $($p.ExitCode)"
    }
}
function Install($version, $label, $lang) {
    if ($version -eq '0.8.5') {
        Assert-Hash $old $oldHash
        Run-Installer $old $label $lang
        $revision = 'abf3765f44960372a3724ab09c236a9c41181ce1'
    } else {
        Assert-Hash $setup $setupHash
        Run-Installer $setup $label $lang
        $revision = $sha
    }
    $entry = Get-ItemProperty -LiteralPath $reg
    if ($entry.DisplayVersion -ne $version -or ($entry.DisplayName -match 'Unsigned preview') -ne ($lang -eq 'en') -or
        @(Get-ChildItem "$dest\unins*.exe").Count -ne 1 -or !(Test-Path -LiteralPath $start)) { throw "Invalid installation: $label" }
    foreach ($file in 'LineLens.dll','LineLens.exe') {
        $info = (Get-Item -LiteralPath "$dest\app\$file").VersionInfo
        if ($info.ProductVersion -cne "$version-preview+$revision" -or $info.FileVersion -ne "$version.0") { throw "Wrong $file version" }
    }
    if ($version -eq '0.9.0') {
        foreach ($file in Get-ChildItem "$root\payload\app","$root\payload\licenses" -File -Recurse) {
            $relative = $file.FullName.Substring("$root\payload\".Length)
            Assert-Hash "$dest\$relative" (Get-FileHash $file.FullName).Hash
        }
    }
    Write-Host "PASS $label $($entry.DisplayName), $revision, Start shortcut, single uninstall entry"
}
function Remove-TestApp($label) {
    Run-Installer "$dest\unins000.exe" $label ''
    if ((Test-Path $reg) -or (Test-Path "$dest\app\LineLens.exe") -or (Test-Path $start)) { throw 'Uninstall incomplete' }
    Write-Host "PASS $label"
}
function Launch($label) {
    $p = Start-Process "$dest\app\LineLens.exe" -WorkingDirectory "$dest\app" -PassThru
    try {
        for ($i = 0; $i -lt 60; $i++) {
            Start-Sleep -Milliseconds 500
            $p.Refresh()
            if ($p.HasExited) { throw "Application exited: $($p.ExitCode)" }
            if ($p.MainWindowHandle -ne 0 -and $p.MainWindowTitle -like 'LineLens*') { break }
        }
        Start-Sleep -Seconds 2
        $p.Refresh()
        if ($p.HasExited -or !$p.Responding -or $p.MainWindowHandle -eq 0 -or $p.MainWindowTitle -notlike 'LineLens*' -or
            $p.Path -ne "$dest\app\LineLens.exe") { throw "No responsive installed window: $label" }
        Write-Host "PASS $label responsive main window $($p.MainWindowTitle)"
    } finally {
        if (!$p.HasExited) {
            [void]$p.CloseMainWindow()
            if (!$p.WaitForExit(3000)) { Stop-Process -Id $p.Id -Force; $p.WaitForExit() }
        }
    }
}
function Probe($version, $label) {
    $out = "$root\host$version"
    if (!(Test-Path "$out\Checks.exe")) {
        $app = New-Item -ItemType Directory -Path "$PSScriptRoot\$version\app"
        Copy-Item -Path "$dest\app\*.dll" -Destination $app.FullName
        & dotnet build "$PSScriptRoot\probe\Checks.csproj" -c Release "-p:Payload=$version" --artifacts-path "$root\obj$version" -o $out
        if ($LASTEXITCODE) { throw 'Probe build failed' }
    }
    Assert-Hash "$out\LineLens.dll" (Get-FileHash "$dest\app\LineLens.dll").Hash
    & "$out\Checks.exe" $env:LOCALAPPDATA "$root\$label.log"
    $rc = $LASTEXITCODE
    Get-Content "$root\$label.log" -Encoding UTF8
    if ($rc) { throw "Profile check failed: $label" }
}
function Snapshot {
    $files = foreach ($folder in 'LineLens','Denied') {
        foreach ($item in 'model.dat','Notebook.sqlite','shortcuts.json','extraction.json') { "$env:LOCALAPPDATA\$folder\$item" }
    }
    $hashes = Get-FileHash -LiteralPath $files
    if ($hashes.Count -ne 8) { throw 'Missing settings or notebook' }
    $hashes.Hash -join ';'
}
Assert-Hash $zip $zipHash
Download 'https://github.com/jrsoftware/issrc/releases/download/is-7_1_1/innosetup-7.1.1-x64.exe' "$root\compiler.exe" '8a5a6711c3766a6e5fb74f280ba0e3551e719ce94538d901fdbd1f8f9920b3f0'
$compiler = Start-Process "$root\compiler.exe" -ArgumentList @('/PORTABLE=1','/CURRENTUSER','/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART',"/DIR=`"$root\Inno`"") -Wait -PassThru
if ($compiler.ExitCode) { throw 'Inno setup failed' }
$base = 'https://github.com/WhatsFish/LineLens/releases/download/windows-v0.8.5/LineLens-0.8.5-preview-win-x64-unsigned-setup.exe'
Download $base $old $oldHash
Download "$base.sha256" "$old.sha256" '325e1eef92c543d16bb7a826f08886c587d54ca90138e48285cf1a6a0b7ad1b9'
if ((Get-Content "$old.sha256") -cne "$oldHash  $([IO.Path]::GetFileName($old))") { throw 'Old sidecar mismatch' }
Write-Host "PASS official 0.8.5 $oldHash"
& "$root\source\windows\packaging\build-setup.ps1" -Zip $zip -ZipSha256 $zipHash -Iscc "$root\Inno\ISCC.exe" -OutputDirectory "$root\tested"
$setupHash = (Get-FileHash $setup).Hash.ToLowerInvariant()
if ((Get-Content "$setup.sha256") -cne "$setupHash  $([IO.Path]::GetFileName($setup))") { throw 'Unexpected sidecar' }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[IO.Compression.ZipFile]::ExtractToDirectory($zip,"$root\payload")
New-Item -ItemType Directory -Path $data | Out-Null
New-Item -ItemType File -Path "$data\manual-updates" | Out-Null
Install '0.9.0' 'clean' ''
Launch 'clean'
Remove-TestApp 'clean removal'
Install '0.8.5' 'original' en
Probe '0.8.5' 'seed'
Launch 'original'
$before = Snapshot
Install '0.9.0' 'upgrade' ''
if ($before -ne (Snapshot)) { throw 'Profiles changed during upgrade' }
Launch 'upgraded'
Probe '0.9.0' 'reopen'
Probe '0.9.0' 'restart'
Remove-TestApp 'upgrade removal'
if ($before -ne (Snapshot)) { throw 'Profiles changed on launch or removal' }
Assert-Hash $setup $setupHash
Write-Host "PASS eight fixture hashes unchanged; tested EXE $setupHash size $((Get-Item $setup).Length)"
