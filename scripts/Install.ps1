<#
.SYNOPSIS
Installs the latest release for the current user, or updates to it. Settings are kept.

.DESCRIPTION
Needs Windows Developer Mode (Settings > System > For developers), which allows installing an
unsigned package from a folder.

.PARAMETER Version
A release to install instead of the latest, e.g. 1.2.3.

.PARAMETER Zip
A release's zip that's already downloaded, to install instead.

.PARAMETER Uninstall
Removes the extension instead.
#>
param(
    [string]$Version,
    [string]$Zip,
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue' # Windows PowerShell downloads far slower while showing it
$packageName = 'MasonFlint44.CommandPaletteGit'
$repo = 'MasonFlint44/CommandPalette-Git'
$installRoot = Join-Path $env:LOCALAPPDATA 'Programs\CommandPaletteGit'

if ($Uninstall) {
    Get-AppxPackage $packageName | Remove-AppxPackage
    if (Test-Path $installRoot) {
        Remove-Item $installRoot -Recurse -Force
    }

    Write-Host "Uninstalled $packageName."
    return
}

$devMode = Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock' -Name AllowDevelopmentWithoutDevLicense -ErrorAction SilentlyContinue
if ($devMode.AllowDevelopmentWithoutDevLicense -ne 1) {
    throw 'Developer Mode is off. Turn it on in Settings > System > For developers, then run this again.'
}

$download = $null
if (-not $Zip) {
    $platform = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64' -or $env:PROCESSOR_ARCHITEW6432 -eq 'ARM64') { 'arm64' } else { 'x64' }
    $which = if ($Version) { "tags/v$Version" } else { 'latest' }
    $release = Invoke-RestMethod "https://api.github.com/repos/$repo/releases/$which"
    $asset = $release.assets | Where-Object { $_.name -like "*-$platform.zip" } | Select-Object -First 1
    if (-not $asset) {
        throw "Release $($release.tag_name) has no $platform download."
    }

    Write-Host "Downloading $($asset.name)..."
    $download = Join-Path ([IO.Path]::GetTempPath()) "$([guid]::NewGuid()).zip"
    Invoke-WebRequest $asset.browser_download_url -OutFile $download -UseBasicParsing
    $Zip = $download
}

# The package runs from its folder, so each install gets a new one and the old ones go once
# nothing runs from them
$folder = Join-Path $installRoot ([guid]::NewGuid().ToString('N').Substring(0, 8))
try {
    Expand-Archive -LiteralPath $Zip $folder
    $manifest = Join-Path $folder 'AppxManifest.xml'

    # Registering the version that's already installed succeeds but keeps running it from its old
    # folder, so remove that registration first
    $installed = Get-AppxPackage $packageName
    if ($installed -and $installed.Version -eq ([xml](Get-Content -LiteralPath $manifest -Raw)).Package.Identity.Version) {
        Remove-AppxPackage $installed.PackageFullName -PreserveApplicationData
    }

    Add-AppxPackage -Register $manifest -ForceApplicationShutdown -ForceUpdateFromAnyVersion

    # The old folders are deleted below, so be sure the package doesn't still run from one
    $location = (Get-AppxPackage $packageName).InstallLocation
    if (-not $location -or (Split-Path $location -Leaf) -ne (Split-Path $folder -Leaf)) {
        throw "Windows didn't switch $packageName to the new install in $folder. Uninstall it in Settings > Apps, then run this again."
    }
}
catch {
    Remove-Item $folder -Recurse -Force -ErrorAction SilentlyContinue
    throw
}
finally {
    if ($download) {
        Remove-Item $download -ErrorAction SilentlyContinue
    }
}

Get-ChildItem $installRoot -Directory | Where-Object FullName -ne $folder | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "Installed version $((Get-AppxPackage $packageName).Version)."
Write-Host "Now run Command Palette's 'Reload' command. Until then it can list the old version too."
