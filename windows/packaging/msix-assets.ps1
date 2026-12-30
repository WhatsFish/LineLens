#requires -Version 5.1
$sourceStoreVersion = '1.7.3.0'
$sourceStorePrefix = '0.8.0'
$sourceStoreSuffix = 'store.3'

function Get-StoreManifest([string]$PackageVersion) {
    $manifest = Get-Content -LiteralPath "$PSScriptRoot\AppxManifest.Store.xml" -Raw -Encoding UTF8
    if (([xml]$manifest).Package.Identity.Version -ne '1.7.1.0') { throw 'Unexpected archive identity.' }
    return $manifest.Replace('Version="1.7.1.0"', "Version=`"$PackageVersion`"")
}

function Get-MsixLogos([bool]$Store) {
    $logos = @{}
    foreach ($base in 44, 50, 150) {
        $logos["Logo$base.png"] = $base
        if ($Store) {
            foreach ($scale in 125, 150, 200, 400) {
                $logos["Logo$base.scale-$scale.png"] = [int][Math]::Ceiling($base * $scale / 100)
            }
        }
    }
    if ($Store) {
        foreach ($size in 16, 20, 24, 30, 32, 36, 40, 44, 48, 60, 64, 72, 80, 96, 256) {
            foreach ($theme in '', '_altform-unplated', '_altform-lightunplated') {
                $logos["Logo44.targetsize-$size$theme.png"] = $size
            }
        }
    }
    return $logos
}
