<#
.SYNOPSIS
Writes the winget manifest for one release of LOTUS.

.DESCRIPTION
The three manifest files go to packaging\winget\manifests\m\MAXIVA11\LOTUS\<version>,
which is the folder layout of microsoft/winget-pkgs. Nothing is sent anywhere.

  .\packaging\winget\new-version.ps1 -Installer dist\LOTUS-Setup.exe
  .\packaging\winget\new-version.ps1 -Version 1.8.0 -Installer C:\Downloads\LOTUS-Setup.exe -ReleaseDate 2026-12-05

The installer has to be the file that is attached to the GitHub release, byte for
byte. winget compares its hash with the download, so a file that was built again
after the release will not do. The safest way is to download it from the release.

.PARAMETER Version
The version of the release. Left out, it is read from Directory.Build.props.

.PARAMETER Installer
LOTUS-Setup.exe of that release. It is only read, never run.

.PARAMETER ReleaseDate
The day the release was published, as yyyy-MM-dd. Left out, it is today.
#>
[CmdletBinding()]
param(
    [string]$Version,
    [Parameter(Mandatory = $true)][string]$Installer,
    [string]$ReleaseDate = (Get-Date -Format 'yyyy-MM-dd'),
    [string]$OutputRoot = ''
)

# Windows PowerShell 5.1 does not know $PSScriptRoot yet where the parameters get their defaults.
if (-not $OutputRoot) { $OutputRoot = Join-Path $PSScriptRoot 'manifests' }

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

# The manifest format microsoft/winget-pkgs asks for. Its pull request template names the current one.
$manifestVersion = '1.28.0'
$identifier = 'MAXIVA11.LOTUS'

if (-not $Version) {
    $props = Join-Path $PSScriptRoot '..\..\Directory.Build.props'
    $Version = ([xml](Get-Content -Raw $props)).Project.PropertyGroup.Version
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "The version has to look like 1.8.0. This is not one: $Version"
}
if ($ReleaseDate -notmatch '^\d{4}-\d{2}-\d{2}$') {
    throw "The release date has to look like 2026-12-05. This is not one: $ReleaseDate"
}
if (-not (Test-Path -LiteralPath $Installer -PathType Leaf)) {
    throw "There is no installer at $Installer"
}
$file = Get-Item -LiteralPath $Installer

# A manifest for 1.8.0 with the hash of the 1.7.0 installer would be refused
# by winget on every computer. The version the file carries has to agree.
$inFile = $file.VersionInfo.FileVersion
if ($inFile -notmatch '^(\d+\.\d+\.\d+)(\.\d+)?$' -or $Matches[1] -ne $Version) {
    throw "The installer says it is version $inFile. The manifest is for $Version."
}

$hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToUpperInvariant()
$url = "https://github.com/MAXIVA11/LOTUS/releases/download/v$Version/LOTUS-Setup.exe"

# What follows describes what Lotus.Setup really does. When setup changes, change this too.
#   InstallerSwitches        Program.cs takes /quiet for a run without a window.
#   ElevationRequirement     setup.manifest asks for administrator rights on every run.
#   AppsAndFeaturesEntries   Installer.RegisterUninstaller writes these values to the
#                            registry key ...\Uninstall\LOTUS, and the name of that key
#                            is what winget calls the ProductCode.
#   Architecture             The programs are .NET Framework files that run as they are
#                            on every kind of processor Windows supports. There is one
#                            installer for all of them, and winget calls that neutral.
#   MinimumOSVersion         Windows 10 version 1607, the first with .NET Framework 4.6.2.
$installerYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.$manifestVersion.schema.json

PackageIdentifier: $identifier
PackageVersion: $Version
MinimumOSVersion: 10.0.14393.0
InstallerType: exe
Scope: machine
InstallModes:
- interactive
- silent
InstallerSwitches:
  Silent: /quiet
  SilentWithProgress: /quiet
UpgradeBehavior: install
ProductCode: LOTUS
ReleaseDate: $ReleaseDate
AppsAndFeaturesEntries:
- DisplayName: LOTUS
  Publisher: LOTUS project
  DisplayVersion: $Version
  ProductCode: LOTUS
ElevationRequirement: elevationRequired
InstallationMetadata:
  DefaultInstallLocation: '%ProgramFiles%\LOTUS'
Installers:
- Architecture: neutral
  InstallerUrl: $url
  InstallerSha256: $hash
ManifestType: installer
ManifestVersion: $manifestVersion
"@

$localeYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.$manifestVersion.schema.json

PackageIdentifier: $identifier
PackageVersion: $Version
PackageLocale: en-US
Publisher: LOTUS project
PublisherUrl: https://github.com/MAXIVA11
PublisherSupportUrl: https://github.com/MAXIVA11/LOTUS/issues
Author: MAXIVA11
PackageName: LOTUS
PackageUrl: https://github.com/MAXIVA11/LOTUS
License: MIT
LicenseUrl: https://github.com/MAXIVA11/LOTUS/blob/v$Version/LICENSE
Copyright: Copyright (c) 2026 MAXIVA11
ShortDescription: Offline USB device control. Removable storage can be allowed, made read-only or blocked, and other USB devices can be limited to a trusted list.
Description: |-
  LOTUS decides which USB devices are allowed to work on a computer. You pick a policy in the app and a Windows service enforces it.
  Removable storage, which covers USB drives, external disks, card readers, phones and cameras, can be allowed, made read-only or blocked.
  Every other USB device can be allowed or limited to a trusted list, and new keyboards and mice can be made to wait for approval.
  The policy is kept in an encrypted store on the computer. LOTUS works offline.
  Nothing is blocked after installation. LOTUS stays disarmed until you choose a policy and switch it on.
Tags:
- badusb
- device-control
- endpoint-security
- removable-storage
- security
- usb
- usb-security
ReleaseNotesUrl: https://github.com/MAXIVA11/LOTUS/releases/tag/v$Version
ManifestType: defaultLocale
ManifestVersion: $manifestVersion
"@

$versionYaml = @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.$manifestVersion.schema.json

PackageIdentifier: $identifier
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $manifestVersion
"@

$folder = Join-Path $OutputRoot "m\MAXIVA11\LOTUS\$Version"
New-Item -ItemType Directory -Force -Path $folder | Out-Null

# UTF-8 without a byte order mark and with plain line feeds, as the files in winget-pkgs are.
$utf8 = New-Object System.Text.UTF8Encoding($false)
$files = [ordered]@{
    "$identifier.installer.yaml"    = $installerYaml
    "$identifier.locale.en-US.yaml" = $localeYaml
    "$identifier.yaml"              = $versionYaml
}
foreach ($name in $files.Keys) {
    $text = ($files[$name] -replace "`r`n", "`n").TrimEnd("`n") + "`n"
    [System.IO.File]::WriteAllText((Join-Path $folder $name), $text, $utf8)
}

Write-Host "Wrote the manifest for LOTUS $Version to $folder"
Write-Host "  Installer  $($file.FullName)"
Write-Host "  SHA-256    $hash"

if (Get-Command winget -ErrorAction SilentlyContinue) {
    winget validate --manifest $folder
    if ($LASTEXITCODE -ne 0) {
        throw "winget validate found a problem with the manifest (exit code $LASTEXITCODE)."
    }
}
else {
    Write-Host "winget is not installed here. Check the manifest with: winget validate --manifest `"$folder`""
}
