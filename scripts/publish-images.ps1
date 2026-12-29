<#
.SYNOPSIS
  Builds the Docker images of a release and publishes them under the new and the former names.

.DESCRIPTION
  Without -Push it only builds, so the images can be tested first. With -Push it uploads the images built before, and
  refuses if they are missing or were built from another commit.

  Every version from 2.0 up to 3.0 is also published as ikemyle/knocktwice-api and -web, so that installations from before
  the renaming to Ruentis keep getting updates (Phase 152). Both names are the same image. Release candidates never become
  "latest".

.EXAMPLE
  ./scripts/publish-images.ps1 -Version 2.0.0
  ./scripts/publish-images.ps1 -Version 2.0.0 -Push
#>
param(
  [Parameter(Mandatory)] [string] $Version,
  [switch] $Push
)
$ErrorActionPreference = 'Continue'
$root = Split-Path $PSScriptRoot -Parent

if ($Version -notmatch '^(\d+)\.\d+\.\d+(-[0-9A-Za-z.]+)?$') { throw "'$Version' is not a version such as 2.0.0 or 2.0.0-rc.1." }
$major = [int] $Matches[1]
$candidate = [bool] $Matches[2]
if ($major -lt 2) { throw 'This script is for 2.0 and later.' }

[xml] $props = Get-Content (Join-Path $root 'Directory.Build.props') -Raw
$stated = "$($props.Project.PropertyGroup.Version)".Trim()
if ($stated -ne $Version) { throw "Directory.Build.props says $stated. Run: node scripts/prepare-release.mjs $Version" }
if (& git -C $root status --porcelain) { throw 'There are changes that are not committed. A release is built from a commit.' }
$commit = "$(& git -C $root rev-parse HEAD)".Trim()

$names = @('audorix/ruentis')
if ($major -lt 3) { $names += 'ikemyle/knocktwice' }
$tags = @($Version)
if (-not $candidate) { $tags += 'latest' }

foreach ($part in 'api', 'web') {
  $image = "audorix/ruentis-${part}:$Version"
  if ($Push) {
    # Read as JSON: Windows PowerShell drops the quotes that a --format for this label needs.
    $found = & docker image inspect $image 2>$null | Out-String | ConvertFrom-Json
    $built = "$($found.Config.Labels.'org.opencontainers.image.revision')".Trim()
    if ($built -ne $commit) { throw "$image is missing or was not built from $commit. Run this script without -Push first." }
    continue
  }
  & docker build -f (Join-Path $root "docker/$part.Dockerfile") -t $image `
    --label "org.opencontainers.image.version=$Version" --label "org.opencontainers.image.revision=$commit" $root
  if ($LASTEXITCODE -ne 0) { throw "Building $image failed." }
}

# All names are set before the first upload.
foreach ($part in 'api', 'web') {
  foreach ($name in $names) {
    foreach ($tag in $tags) {
      & docker tag "audorix/ruentis-${part}:$Version" "$name-${part}:$tag"
      if ($LASTEXITCODE -ne 0) { throw "Tagging $name-${part}:$tag failed." }
    }
  }
}

# "latest" goes last: whoever follows it gets both images of the new version.
foreach ($tag in $tags) {
  foreach ($name in $names) {
    foreach ($part in 'api', 'web') {
      if (-not $Push) { Write-Host "ready      $name-${part}:$tag"; continue }
      & docker push "$name-${part}:$tag"
      if ($LASTEXITCODE -ne 0) { throw "Uploading $name-${part}:$tag failed. Run the same command again: finished uploads are skipped." }
    }
  }
}
if ($Push) { Write-Host "Published $Version. Now push the commit and update the pages in docker/hub/." }
else { Write-Host "Built $Version. Test it, then run this script again with -Push." }
