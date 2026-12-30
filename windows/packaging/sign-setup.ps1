#requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Path,
    [Parameter(Mandatory)][string]$Tool,
    [Parameter(Mandatory)][ValidatePattern('^[0-9a-fA-F]{40}$')][string]$Thumbprint,
    [Parameter(Mandatory)][ValidatePattern('^https://')][string]$TimestampUrl,
    [switch]$VerifyOnly
)
$ErrorActionPreference = 'Stop'
if (!$VerifyOnly) {
    & $Tool sign /sha1 $Thumbprint /fd SHA256 /tr $TimestampUrl /td SHA256 $Path
    if ($LASTEXITCODE -ne 0) { throw "Signing failed for $Path" }
}
& $Tool verify /pa /all /tw $Path
if ($LASTEXITCODE -ne 0) { throw "Signature verification failed for $Path" }
$signature = Get-AuthenticodeSignature -LiteralPath $Path
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Thumbprint -ne $Thumbprint -or
    !$signature.TimeStamperCertificate) { throw "Expected trusted signer and timestamp on $Path" }
