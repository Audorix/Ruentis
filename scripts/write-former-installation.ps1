<#
.SYNOPSIS
  Lets an older version set up an installation and packs it for the upgrade tests.

.DESCRIPTION
  Checks out the older version in a temporary folder, adds
  tests/Audorix.Ruentis.IntegrationTests/Upgrade/FormerInstallation.cs to its tests under the names of that version, and runs it
  there. The packed installation then holds what that version really wrote: database, files and secrets, all made up. UpgradeTests
  upgrades every file in Upgrade/Installations and checks it.

  Needed only for a new older version, not for running the tests.

.EXAMPLE
  ./scripts/write-former-installation.ps1 -Commit v1.2.1 -Name 1.2.1
#>
param(
  [Parameter(Mandatory)] [string] $Commit,
  [Parameter(Mandatory)] [string] $Name
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$tests = Join-Path $root 'tests/Audorix.Ruentis.IntegrationTests'
$target = Join-Path $tests "Upgrade/Installations/$Name.zip"
$folder = Join-Path ([IO.Path]::GetTempPath()) "ruentis-former-$([Guid]::NewGuid().ToString('N').Substring(0, 8))"
$utf8 = New-Object Text.UTF8Encoding $false

& git -C $root worktree add --detach $folder $Commit
if ($LASTEXITCODE -ne 0) { throw "Checking out $Commit failed." }
try {
  $old = Get-ChildItem (Join-Path $folder 'tests') -Directory -Filter '*.IntegrationTests' | Select-Object -First 1
  $product = $old.Name -replace '\.IntegrationTests$', ''
  $source = [IO.File]::ReadAllText((Join-Path $tests 'Upgrade/FormerInstallation.cs')).Replace('Audorix.Ruentis', $product)
  if (Test-Path (Join-Path $old.FullName 'Support/ChatXApiFactory.cs')) { $source = $source.Replace('RuentisApiFactory', 'ChatXApiFactory') }
  [IO.File]::WriteAllText((Join-Path $old.FullName 'FormerInstallation.cs'), $source, $utf8)

  # The stand-ins for outside services were private to their tests.
  Get-ChildItem $old.FullName -Filter "*.cs" | Where-Object Name -Match "^(AiTests|AppSignInTests|DriveTests|FileStoreTests|TicketTests)" | ForEach-Object {
    $text = [IO.File]::ReadAllText($_.FullName)
    $open = $text -replace 'private (sealed (?:partial )?class Fake(?:Ai|Provider|Zendesk|Microsoft|Drives)\b|sealed record Received|static object Own\(|static (?:async )?Task<HttpResponseMessage> (?:SetupAsync|SharePointAsync)|static async Task ConnectAsync\(ApiSession|static async Task<string> OidcAsync|static async Task<\w+ApiFactory> StartAsync|const string Verifier|static string Challenge)', 'internal $1'
    if ($open -ne $text) { [IO.File]::WriteAllText($_.FullName, $open, $utf8) }
  }

  $build = @('build', $old.FullName, '-c', 'Release', '-v', 'q', '-nologo', '-p:TreatWarningsAsErrors=false', '-p:NuGetAudit=false')
  if (-not (Test-Path (Join-Path $old.FullName 'TicketTests.cs'))) { $build += '-p:DefineConstants=VERSION_1_2_1' }
  & dotnet @build
  if ($LASTEXITCODE -ne 0) { throw 'Building the older version failed.' }

  New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
  $env:RUENTIS_WRITE_INSTALLATION = $target
  $program = Get-ChildItem (Join-Path $old.FullName 'bin/Release') -Recurse -Filter "$product.IntegrationTests.dll" | Select-Object -First 1
  & dotnet $program.FullName -class "$product.IntegrationTests.Upgrade.FormerInstallation"
  if ($LASTEXITCODE -ne 0) { throw 'The older version could not set up the installation.' }
}
finally {
  Remove-Item Env:RUENTIS_WRITE_INSTALLATION -ErrorAction SilentlyContinue
  & git -C $root worktree remove --force $folder
}
Write-Host "Written: $target"
