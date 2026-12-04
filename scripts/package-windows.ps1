# Builds the Windows release zip for one runtime identifier.
#
# Usage: ./scripts/package-windows.ps1 -Version 1.8.0 -Rid win-x64 `
#            -BinaryPath publish/win-x64/SimpleXisoDrive.exe -OutputDirectory .

[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $Version,

    [Parameter(Mandatory)]
    [ValidateSet('win-x64', 'win-arm64')]
    [string] $Rid,

    [Parameter(Mandatory)]
    [string] $BinaryPath,

    [Parameter(Mandatory)]
    [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'

if (-not (Test-Path -LiteralPath $BinaryPath -PathType Leaf)) {
    throw "Binary not found: $BinaryPath"
}

$repoRoot = Split-Path -Parent $PSScriptRoot
$staging = Join-Path ([System.IO.Path]::GetTempPath()) "simplexisodrive-$([guid]::NewGuid())"

try {
    New-Item -ItemType Directory -Path $staging -Force | Out-Null
    Copy-Item -LiteralPath $BinaryPath -Destination $staging
    Copy-Item -LiteralPath (Join-Path $repoRoot 'ReadMe.md'), (Join-Path $repoRoot 'WhatsNew.md'),
        (Join-Path $repoRoot 'LICENSE.txt') -Destination $staging

    New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
    $zip = Join-Path $OutputDirectory "release_${Version}_${Rid}.zip"
    Remove-Item -LiteralPath $zip -Force -ErrorAction SilentlyContinue

    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [System.IO.Compression.ZipFile]::CreateFromDirectory(
        $staging,
        $zip,
        [System.IO.Compression.CompressionLevel]::Optimal,
        $false)

    Get-Item -LiteralPath $zip | Select-Object Name, Length
}
finally {
    Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction SilentlyContinue
}
