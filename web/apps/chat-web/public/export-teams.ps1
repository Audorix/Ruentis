<#
.SYNOPSIS
  Saves the channels of Microsoft Teams in one ZIP file that Ruentis can import.

.DESCRIPTION
  You run this yourself, on your own computer. It signs in at Microsoft, only reads, and sends nothing
  to anyone: the result is a ZIP file next to it. Chats between people are not read.

  Needed once:
    Install-Module Microsoft.Graph.Authentication -Scope CurrentUser
    Unblock-File .\export-teams.ps1

  Microsoft asks an administrator to agree the first time, because the script reads channel messages.

  Your teams (the ones you are a member of):
    .\export-teams.ps1

  Only some of them:
    .\export-teams.ps1 -Team "Sales", "Support"

  Every team, with an app registration of your own that has the application permissions Team.ReadBasic.All,
  TeamSettings.Read.All, Channel.ReadBasic.All, ChannelMessage.Read.All, TeamMember.Read.All and
  ChannelMember.Read.All:
    Connect-MgGraph -ClientId <app> -TenantId <tenant> -CertificateThumbprint <thumbprint>
    .\export-teams.ps1

  If it stops, run it again with the same folder: channels that are complete are not read again.
  The folder and the ZIP file hold your company's messages. Delete both after the import.

.PARAMETER Team
  Names or ids of teams. Without it, all teams that can be read.

.PARAMETER Folder
  Where the files are collected. The ZIP file gets the same name.
#>
#requires -Version 5.1
[CmdletBinding()]
param(
    [string[]] $Team = @(),
    [string] $Folder = 'teams-export'
)

Set-StrictMode -Version 2.0
$ErrorActionPreference = 'Stop'

function Get-Property($Item, [string] $Name) {
    if ($null -ne $Item -and $Item.PSObject.Properties.Name -contains $Name) { return $Item.$Name }
    return $null
}

# Times stay the text Microsoft sent, whichever version of PowerShell reads them.
function ConvertTo-Time($Value) {
    if ($Value -is [datetime]) { return $Value.ToUniversalTime().ToString('o') }
    return $Value
}

# The answer as text. Waits and tries again when Microsoft asks to slow down or has a problem.
function Get-Answer([string] $Uri) {
    for ($try = 1; ; $try++) {
        try {
            return [string] (Invoke-MgGraphRequest -Method GET -Uri $Uri -Headers @{ Prefer = 'include-unknown-enum-members' } -OutputType Json)
        }
        catch {
            $response = Get-Property $_.Exception 'Response'
            $status = 0
            if ($null -ne $response) { $status = [int] $response.StatusCode }
            if ($try -ge 8 -or ($status -ge 400 -and $status -lt 500 -and $status -ne 429 -and $status -ne 408)) { throw }
            $wait = [Math]::Min(120, [Math]::Pow(2, $try))
            $header = Get-Property $response 'Headers'
            $after = Get-Property $header 'RetryAfter'
            $delta = Get-Property $after 'Delta'
            if ($null -ne $delta) { $wait = [Math]::Max($wait, [Math]::Min(600, $delta.TotalSeconds)) }
            Write-Host "    Microsoft asks to wait. Trying again in $([int] $wait) seconds."
            Start-Sleep -Seconds ([int] $wait)
        }
    }
}

function Get-List([string] $Uri) {
    while ($Uri) {
        $page = Get-Answer $Uri | ConvertFrom-Json
        foreach ($item in @(Get-Property $page 'value')) { if ($null -ne $item) { $item } }
        $Uri = Get-Property $page '@odata.nextLink'
    }
}

function Save-Text([string] $Path, [string] $Text) {
    [IO.File]::WriteAllText($Path, $Text, (New-Object Text.UTF8Encoding $false))
}

# All messages of a channel, exactly as Microsoft sends them, with their replies. Returns how many files.
function Save-Messages([string] $Uri, [string] $Path) {
    $script:page = 0
    $next = $Uri
    while ($next) {
        $text = Get-Answer $next
        $script:page++
        Save-Text (Join-Path $Path ('{0:d6}.json' -f $script:page)) $text
        $answer = $text | ConvertFrom-Json
        foreach ($message in @(Get-Property $answer 'value')) {
            # A long thread does not fit into one answer.
            $more = Get-Property $message 'replies@odata.nextLink'
            while ($more) {
                $text = Get-Answer $more
                $script:page++
                Save-Text (Join-Path $Path ('{0:d6}.json' -f $script:page)) $text
                $more = Get-Property ($text | ConvertFrom-Json) '@odata.nextLink'
            }
        }
        $next = Get-Property $answer '@odata.nextLink'
        Write-Host "    Parts so far: $($script:page)" -NoNewline
        Write-Host "`r" -NoNewline
    }
}

if (-not (Get-Command Invoke-MgGraphRequest -ErrorAction SilentlyContinue)) {
    throw 'Install the Microsoft Graph module first: Install-Module Microsoft.Graph.Authentication -Scope CurrentUser'
}

$Folder = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Folder)
$zipPath = "$Folder.zip"
if (Test-Path -LiteralPath $zipPath) { throw "There is already a file $zipPath. Move or delete it first." }

$context = Get-MgContext
$connected = $false
if ($null -eq $context) {
    Connect-MgGraph -NoWelcome -ContextScope Process -Scopes 'Team.ReadBasic.All', 'TeamSettings.Read.All', 'Channel.ReadBasic.All',
        'ChannelMessage.Read.All', 'TeamMember.Read.All', 'ChannelMember.Read.All' | Out-Null
    $connected = $true
    $context = Get-MgContext
}

try {
    New-Item -ItemType Directory -Force -Path (Join-Path $Folder 'channels') | Out-Null

    $source = '/v1.0/me/joinedTeams'
    if ((Get-Property $context 'AuthType') -eq 'AppOnly') { $source = '/v1.0/teams' }
    $found = @(Get-List $source)
    if ($Team.Count -gt 0) {
        foreach ($wanted in $Team) {
            if (@($found | Where-Object { $_.displayName -eq $wanted -or $_.id -eq $wanted }).Count -eq 0) { throw "There is no team called '$wanted' that you can read." }
        }
        $found = @($found | Where-Object { $Team -contains $_.displayName -or $Team -contains $_.id })
    }

    $people = @{}
    function Get-Members([string] $Uri) {
        foreach ($member in @(Get-List $Uri)) {
            $id = Get-Property $member 'userId'
            if ($id) {
                if (-not $people.ContainsKey($id) -or -not $people[$id].email) {
                    $people[$id] = [ordered]@{ id = $id; name = Get-Property $member 'displayName'; email = Get-Property $member 'email' }
                }
                $id
            }
        }
    }

    $failed = @()
    $teams = @()
    foreach ($entry in $found) {
        Write-Host $entry.displayName
        $channels = @()
        $details = $entry
        $everyone = @()
        try {
            $details = Get-Answer "/v1.0/teams/$($entry.id)" | ConvertFrom-Json
            $everyone = @(Get-Members "/v1.0/teams/$($entry.id)/members?`$top=999")
            $list = @(Get-List "/v1.0/teams/$($entry.id)/channels")
        }
        catch {
            Write-Warning "$($entry.displayName) could not be read: $($_.Exception.Message)"
            $failed += $entry.displayName
            continue
        }

        foreach ($channel in $list) {
            Write-Host "  $($channel.displayName)"
            # A short name that is the same the next time: the ids of channels have signs that files cannot have.
            $hash = [Security.Cryptography.SHA256]::Create()
            $name = -join ($hash.ComputeHash([Text.Encoding]::UTF8.GetBytes($channel.id))[0..11] | ForEach-Object { $_.ToString('x2') })
            $hash.Dispose()
            $path = Join-Path (Join-Path $Folder 'channels') $name
            $uri = "/v1.0/teams/$($entry.id)/channels/$([Uri]::EscapeDataString($channel.id))"
            $kind = Get-Property $channel 'membershipType'
            $problem = $false
            $members = $everyone
            try {
                if ($kind -ne 'standard') { $members = @(Get-Members "$uri/members?`$top=999") }
                if (-not (Test-Path -LiteralPath $path)) {
                    # Under another name until it is complete.
                    $unfinished = "$path.part"
                    if (Test-Path -LiteralPath $unfinished) { Remove-Item -LiteralPath $unfinished -Recurse -Force }
                    New-Item -ItemType Directory -Path $unfinished | Out-Null
                    Save-Messages "$uri/messages?`$top=50&`$expand=replies" $unfinished
                    Move-Item -LiteralPath $unfinished -Destination $path
                }
            }
            catch {
                Write-Warning "$($entry.displayName) - $($channel.displayName) could not be read: $($_.Exception.Message)"
                $failed += "$($entry.displayName) - $($channel.displayName)"
                $problem = $true
            }

            $channels += [ordered]@{
                id = $channel.id; name = $channel.displayName; description = Get-Property $channel 'description'; type = $kind
                created = ConvertTo-Time (Get-Property $channel 'createdDateTime'); archived = [bool] (Get-Property $channel 'isArchived')
                folder = $name; failed = $problem; members = @($members)
            }
        }

        $teams += [ordered]@{
            id = $entry.id; name = $entry.displayName; visibility = Get-Property $details 'visibility'
            archived = [bool] (Get-Property $details 'isArchived'); channels = @($channels)
        }
    }

    if ($teams.Count -eq 0) { throw 'No team could be read.' }
    $index = [ordered]@{ format = 'ruentis-teams'; version = 1; exported = [datetime]::UtcNow.ToString('o'); people = @($people.Values); teams = @($teams) }
    $indexPath = Join-Path $Folder 'ruentis-teams.json'
    Save-Text $indexPath (ConvertTo-Json -InputObject $index -Depth 8)

    Write-Host 'Making the ZIP file'
    if (Test-Path -LiteralPath "$zipPath.part") { Remove-Item -LiteralPath "$zipPath.part" -Force }
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::Open("$zipPath.part", [IO.Compression.ZipArchiveMode]::Create)
    try {
        [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $indexPath, 'ruentis-teams.json')
        foreach ($one in @($teams | ForEach-Object { $_.channels } | Where-Object { -not $_.failed })) {
            foreach ($file in Get-ChildItem -LiteralPath (Join-Path (Join-Path $Folder 'channels') $one.folder) -Filter '*.json') {
                [void] [IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip, $file.FullName, "channels/$($one.folder)/$($file.Name)")
            }
        }
    }
    finally {
        $zip.Dispose()
    }
    Move-Item -LiteralPath "$zipPath.part" -Destination $zipPath

    Write-Host ''
    Write-Host "Done: $zipPath"
    Write-Host 'Upload it in Ruentis under Organization > Settings > Import. Delete the ZIP file and the folder after the import.'
    if ($failed.Count -gt 0) {
        Write-Warning "$($failed.Count) could not be read and are not in the file: $($failed -join ', ')"
        Write-Warning 'You see only channels you are a member of. To try again, delete the ZIP file and run the script once more.'
    }
}
finally {
    if ($connected) { Disconnect-MgGraph | Out-Null }
}
