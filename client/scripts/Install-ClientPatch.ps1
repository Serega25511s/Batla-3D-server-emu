[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$GameDirectory = 'C:\Program Files (x86)\Steam\steamapps\common\Batla',
    [string]$PatchedAssembly = '',
    [switch]$Restore
)

$ErrorActionPreference = 'Stop'
$knownOriginalHash = '4661A11AF0922FA86CB3593EF73DA2ED933EB4416B8AA2650716C779549E121C'

function Get-Sha256([string]$LiteralPath) {
    $stream = [System.IO.File]::OpenRead($LiteralPath)
    try {
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try {
            return [System.BitConverter]::ToString($sha.ComputeHash($stream)).Replace('-', '')
        }
        finally {
            $sha.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }
}

if ([string]::IsNullOrWhiteSpace($PatchedAssembly)) {
    $PatchedAssembly = Join-Path $PSScriptRoot '..\artifacts\client\Assembly-CSharp.dll'
}

$resolvedGameDirectory = [System.IO.Path]::GetFullPath($GameDirectory)
$managedDirectory = [System.IO.Path]::GetFullPath((Join-Path $resolvedGameDirectory 'Batla_Data\Managed'))
$targetAssembly = [System.IO.Path]::GetFullPath((Join-Path $managedDirectory 'Assembly-CSharp.dll'))
$backupAssembly = "$targetAssembly.batla-original.bak"

if (-not $targetAssembly.StartsWith($managedDirectory + [System.IO.Path]::DirectorySeparatorChar, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Safety check failed: target is outside the game's Managed directory: $targetAssembly"
}

if (-not (Test-Path -LiteralPath $targetAssembly -PathType Leaf)) {
    throw "Game assembly not found: $targetAssembly"
}

if ($Restore) {
    if (-not (Test-Path -LiteralPath $backupAssembly -PathType Leaf)) {
        throw "Backup not found: $backupAssembly"
    }

    $backupHash = Get-Sha256 $backupAssembly
    if ($backupHash -ne $knownOriginalHash) {
        throw "Backup hash is unexpected ($backupHash); refusing to restore it automatically."
    }

    if ($PSCmdlet.ShouldProcess($targetAssembly, "Restore verified original from $backupAssembly")) {
        Copy-Item -LiteralPath $backupAssembly -Destination $targetAssembly -Force
        Write-Host "Original client assembly restored. Backup retained at: $backupAssembly"
    }
    return
}

$resolvedPatch = [System.IO.Path]::GetFullPath($PatchedAssembly)
if (-not (Test-Path -LiteralPath $resolvedPatch -PathType Leaf)) {
    throw "Patched assembly not found: $resolvedPatch. Run Batla.Patcher first."
}

$currentHash = Get-Sha256 $targetAssembly
$patchHash = Get-Sha256 $resolvedPatch

if ($currentHash -eq $patchHash) {
    Write-Host 'That patch is already installed.'
    return
}

if (Test-Path -LiteralPath $backupAssembly) {
    $backupHash = Get-Sha256 $backupAssembly
    if ($backupHash -ne $knownOriginalHash) {
        throw "Existing backup has an unexpected hash ($backupHash); refusing to continue. Restore Assembly-CSharp.dll through Steam, delete the backup, and run this again."
    }
}
elseif ($currentHash -ne $knownOriginalHash) {
    throw "The installed Assembly-CSharp.dll is not the original Steam build ($currentHash) and no verified backup exists. Restore it through Steam before patching; refusing to save a modified assembly as the original."
}
elseif ($PSCmdlet.ShouldProcess($backupAssembly, 'Create verified original backup')) {
    Copy-Item -LiteralPath $targetAssembly -Destination $backupAssembly
}

if ($PSCmdlet.ShouldProcess($targetAssembly, "Install patched assembly $resolvedPatch")) {
    Copy-Item -LiteralPath $resolvedPatch -Destination $targetAssembly -Force
    Write-Host "Client patch installed from $resolvedPatch"
    Write-Host "Original backup: $backupAssembly"
}
