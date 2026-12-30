#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Zip,
    [Parameter(Mandatory)][string]$Iscc,
    [string]$OutputDirectory = "$PSScriptRoot\out",
    [switch]$Sign,
    [string]$SignTool,
    [string]$Thumbprint,
    [string]$TimestampUrl
)

$ErrorActionPreference = 'Stop'
if ($Sign) {
    if (!$SignTool -or $Thumbprint -notmatch '^[0-9a-fA-F]{40}$' -or $TimestampUrl -notmatch '^https://[A-Za-z0-9.-]+(/[A-Za-z0-9./_-]*)?$') {
        throw 'Signing requires a SignTool path, a specific certificate thumbprint and an HTTPS RFC 3161 timestamp URL.'
    }
    $SignTool = (Get-Item -LiteralPath $SignTool).FullName
} elseif ($SignTool -or $Thumbprint -or $TimestampUrl) { throw 'Signing settings require -Sign.' }

$zipFile = Get-Item -LiteralPath $Zip
$compiler = (Get-Item -LiteralPath $Iscc).FullName
$project = [xml](Get-Content -LiteralPath "$PSScriptRoot\..\LineLens\LineLens.csproj" -Raw)
$version = $project.Project.PropertyGroup.VersionPrefix
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw 'Expected a numeric application version.' }
if ((Get-FileHash -LiteralPath $zipFile.FullName).Hash -ne 'ff30de30a5d2a77dde5e1aa0e284e10934f4188f02261cc101a5adc6f078b83e') {
    throw 'Expected the original Windows 0.7.1 preview ZIP; review the release digest before updating this pin.'
}
& "$PSScriptRoot\verify.ps1" -Path $zipFile.FullName

function Write-SetupIcon([string]$Path) {
    Add-Type -AssemblyName System.Drawing
    $folder = Split-Path -Parent $Path
    Copy-Item -LiteralPath "$PSScriptRoot\..\..\Icon.png" -Destination "$folder\Icon.png"
    $source = [Drawing.Image]::FromFile("$folder\Icon.png")
    $writer = [IO.BinaryWriter]::new([IO.File]::Open($Path, 'CreateNew'))
    try {
        # Windows icon directory with PNG images at each shell resolution.
        $sizes = @(16, 24, 32, 48, 64, 128, 256)
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]$sizes.Count)
        $images = @()
        $offset = 6 + 16 * $sizes.Count
        foreach ($size in $sizes) {
            $bitmap = [Drawing.Bitmap]::new($source, $size, $size)
            $stream = [IO.MemoryStream]::new()
            try {
                $bitmap.Save($stream, [Drawing.Imaging.ImageFormat]::Png)
                $images += ,$stream.ToArray()
                $writer.Write([byte[]]@(($size % 256), ($size % 256), 0, 0))
                $writer.Write([uint16]1)
                $writer.Write([uint16]32)
                $writer.Write([int]$stream.Length)
                $writer.Write([int]$offset)
                $offset += $stream.Length
            } finally { $stream.Dispose(); $bitmap.Dispose() }
        }
        foreach ($image in $images) { $writer.Write([byte[]]$image) }
        $panel = [Drawing.Bitmap]::new(328, 628)
        $graphics = [Drawing.Graphics]::FromImage($panel)
        try {
            $graphics.Clear([Drawing.Color]::FromArgb(18, 53, 55))
            $graphics.DrawImage($source, 84, 234, 160, 160)
            $panel.Save("$folder\Finish.png", [Drawing.Imaging.ImageFormat]::Png)
        } finally { $graphics.Dispose(); $panel.Dispose() }
    } finally { $writer.Dispose(); $source.Dispose() }
}

$out = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$name = "LineLens-$version-preview-win-x64"
if (!$Sign) { $name += '-unsigned' }
$name += '-setup'
if ((Test-Path -LiteralPath "$out\$name.exe") -or (Test-Path -LiteralPath "$out\$name.exe.sha256")) { throw 'Choose a fresh output directory.' }
$work = New-Item -ItemType Directory -Path "$out\$([IO.Path]::GetRandomFileName())"
try {
    $stage = $work.FullName
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zipFile.FullName, $stage)
    Write-SetupIcon "$stage\LineLens.ico"
    $options = @('--no-ide-signtools', '--quiet', "--define=Stage=$stage", "--define=Version=$version", "--define=OutputName=$name")
    if ($Sign) {
        $hook = "$PSScriptRoot\sign-setup.ps1"
        $params = @{ Tool = $SignTool; Thumbprint = $Thumbprint; TimestampUrl = $TimestampUrl }
        & $hook @params -Path "$stage\app\LineLens.exe"
        $command = '$q{0}$q -NoProfile -NonInteractive -File $q{1}$q -Tool $q{2}$q -Thumbprint {3} -TimestampUrl $q{4}$q -Path $f' -f `
            "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe".Replace('$','$$'), $hook.Replace('$','$$'), $SignTool.Replace('$','$$'), $Thumbprint, $TimestampUrl
        $options += @('--define=TrustedBuild', "--signtool=LineLensTrusted=$command")
    }
    & $compiler @options "$PSScriptRoot\LineLens.iss"
    if ($LASTEXITCODE -ne 0) { throw "Setup compilation failed ($LASTEXITCODE)." }
    $exe = Get-Item -LiteralPath "$stage\output\$name.exe"
    if ($Sign) { & $hook @params -Path $exe.FullName -VerifyOnly }
    $digest = (Get-FileHash -LiteralPath $exe.FullName).Hash.ToLowerInvariant()
    "$digest  $name.exe" | Set-Content -LiteralPath "$($exe.FullName).sha256" -Encoding ASCII
    Move-Item -LiteralPath $exe.FullName, "$($exe.FullName).sha256" -Destination $out
    Write-Host "$out\$name.exe ($digest)"
} finally {
    Remove-Item -LiteralPath $work.FullName -Recurse -Force
}
