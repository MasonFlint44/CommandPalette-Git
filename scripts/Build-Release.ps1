<#
.SYNOPSIS
Builds the package a release is installed from, as artifacts\CommandPaletteGit-<version>-<platform>.zip,
and the release's notes from CHANGELOG.md, as artifacts\notes.md.

.PARAMETER Version
The version being released, e.g. 1.2.3. Must match the project, the manifest and the changelog.
#>
param(
    [ValidateSet('x64', 'ARM64')]
    [string]$Platform = 'x64',
    [Parameter(Mandatory)]
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$project = Join-Path $root 'GitExtension'
$artifacts = Join-Path $root 'artifacts'
$work = Join-Path $artifacts "work-$Platform"

$projectVersion = ([xml](Get-Content "$project\GitExtension.csproj" -Raw)).Project.PropertyGroup.AppxPackageVersion | Where-Object { $_ }
$manifestVersion = ([xml](Get-Content "$project\Package.appxmanifest" -Raw)).Package.Identity.Version
if ($projectVersion -ne "$Version.0" -or $manifestVersion -ne "$Version.0") {
    throw "Releasing $Version, but GitExtension.csproj says $projectVersion and Package.appxmanifest says $manifestVersion."
}

$changelog = Get-Content "$root\CHANGELOG.md" -Raw -Encoding UTF8
$notes = [regex]::Match($changelog, "(?ms)^## $([regex]::Escape($Version)) [^\r\n]*\r?\n(.*?)(?=^## |\z)").Groups[1].Value.Trim()
if (-not $notes) {
    throw "CHANGELOG.md has no entry for $Version."
}

if (Test-Path $work) {
    Remove-Item $work -Recurse -Force
}

New-Item $work -ItemType Directory -Force | Out-Null
[IO.File]::WriteAllText("$artifacts\notes.md", "$notes`n")

dotnet publish "$project\GitExtension.csproj" -c Release -p:Platform=$Platform -r "win-$($Platform.ToLowerInvariant())" `
    -p:GenerateAppxPackageOnBuild=true -p:AppxPackageSigningEnabled=false -p:AppxBundle=Never "-p:AppxPackageDir=$work\package\" --nologo
if ($LASTEXITCODE -ne 0) {
    throw 'Build failed.'
}

# Installing an .msix needs a certificate the computer trusts. Its files can be installed from a
# folder in Developer Mode instead, so that's what a release has.
$msix = Get-ChildItem "$work\package" -Recurse -Filter *.msix
if (@($msix).Count -ne 1) {
    throw "Expected one .msix, found $(@($msix).Count)."
}

Copy-Item $msix.FullName "$work\package.zip"
Expand-Archive "$work\package.zip" "$work\files"
Remove-Item -LiteralPath "$work\files\AppxBlockMap.xml", "$work\files\[Content_Types].xml"
$zip = "$artifacts\CommandPaletteGit-$Version-$($Platform.ToLowerInvariant()).zip"
Compress-Archive "$work\files\*" $zip -Force
Remove-Item $work -Recurse -Force
Write-Host "Built $zip"
