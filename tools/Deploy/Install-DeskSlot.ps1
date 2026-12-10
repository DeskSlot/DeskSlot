#Requires -Version 5.1
<#
.SYNOPSIS
    Richt DeskSlot in op een Windows Server met IIS, controleert de installatie, werkt hem bij of verwijdert hem.

.DESCRIPTION
    Vier soorten gebruik (TECHNISCHE-NASLAG 8.6):
      (geen schakelaar)  Installeren: controles vooraf, mappen, strenge rechten, app pool, site met https, de IP-beperking
                         van het beheernetwerk, de eerste beheerder en tot slot de controles van -Verify. Herhaalbaar: wat
                         al goed staat, blijft staan ("Er is niets te wijzigen.").
      -Verify            Alleen controleren, zonder iets te wijzigen; per controle OK, LET OP of MISLUKT.
      -Update            Een nieuw pakket over de programmamap heen; data, backup, keys en logs blijven staan. Vooraf een
                         kopie van de database en van de programmamap; daarna de controles van -Verify.
      -Remove            Alleen de site en de app pool weg. Met -RemoveProgramFiles (en een tweede bevestiging) ook de
                         programmabestanden. Gegevens (data, backup, keys, logs) verwijdert het script nooit.
    Eerst alle controles en vragen, dan de lijst met wat er gaat veranderen en één vraag "Doorgaan? (J/N)". -Yes draait
    zonder vraag, -Confirm vraagt per stap, -WhatIf toont alleen de lijst. Draai als administrator in Windows PowerShell
    5.1 (powershell.exe), zonder internet. Wachtwoorden komen nooit in een parameter, het logbestand of de uitvoer.
    Afsluitcode: 0 gelukt (ook "niets te wijzigen" en -WhatIf), 1 gestopt (controle vooraf, fout, niet bevestigd),
    2 een of meer controles van -Verify mislukt.

.PARAMETER Package          Het zip-bestand van Publish-DeskSlot.ps1 (Install en Update). Het .sha256-bestand moet ernaast staan.
.PARAMETER ExpectedSha256   De controlesom van de zip zoals die apart is doorgegeven; wint van het .sha256-bestand.
.PARAMETER ProgramFolder    De programmamap, bijvoorbeeld D:\DeskSlot\app.
.PARAMETER DataFolder       Optioneel: een aparte datamap, bijvoorbeeld D:\DeskSlot\data (anders <programmamap>\data).
.PARAMETER LogFolder        Optioneel: de map voor het stdout-log en het log van dit script (anders <programmamap>\logs).
.PARAMETER SiteName         Naam van de site in IIS (standaard DeskSlot). Ook de naam van de app pool, tenzij -AppPoolName.
.PARAMETER HostName         De vaste hostnaam, bijvoorbeeld deskslot.voorbeeld.nl.
.PARAMETER Port             De https-poort (standaard 443).
.PARAMETER CertificateThumbprint  Vingerafdruk van het certificaat in de computeropslag (Persoonlijk). Zonder: kiezen uit een lijst.
.PARAMETER CreateTestCertificate  Alleen voor een testomgeving: maakt een zelfondertekend certificaat voor de hostnaam (90 dagen).
.PARAMETER AppPoolIdentity  ApplicationPoolIdentity (standaard), DOMEIN\gmsa$ (aanbevolen voor Exchange) of DOMEIN\account
                            (dan vraagt het script het wachtwoord, verborgen).
.PARAMETER AdminNetwork     De IP-range(s) van het beheernetwerk, bijvoorbeeld 192.0.2.0/24 (meerdere met komma's).
.PARAMETER AdminUser        Gebruikersnaam van de eerste lokale beheerder; leeg laten bij de vraag = overslaan.
.PARAMETER SkipFirstAdmin   Geen vraag naar een eerste beheerder.
.PARAMETER AllowClientWindows     Alleen voor een proef op Windows 10/11 met IIS.
.PARAMETER SettingsFile     Optioneel: een .psd1-bestand met de waarden hierboven (zelfde namen, zonder streepje), bijvoorbeeld
                            instellingen.psd1. Een waarde op de opdrachtregel gaat voor. Nooit een wachtwoord in dit bestand.
.PARAMETER CheckPackage     Alleen het pakket controleren (controlesom, manifest, inhoud, uitpakken); wijzigt niets en vraagt geen
                            administratorrechten. De bestandslijst staat in het logbestand.
.PARAMETER Yes              Zonder vraag uitvoeren (voor een herhaalbare of geplande uitvoer). -Confirm:$false betekent hetzelfde.
                            De tweede bevestiging bij -RemoveProgramFiles blijft.

.EXAMPLE
    .\Install-DeskSlot.ps1 -Package .\deskslot-0.1.0-abc1234.zip -WhatIf
.EXAMPLE
    .\Install-DeskSlot.ps1 -Update -Package .\deskslot-0.1.1-def5678.zip
.EXAMPLE
    .\Install-DeskSlot.ps1 -Verify
#>
# PositionalBinding off: a parameter name typed without its dash (ProgramFolder instead of -ProgramFolder) gives a clear
# PowerShell error instead of being taken as the value of another parameter.
# SupportsShouldProcess only for the common parameters -WhatIf and -Confirm: the script asks its own Dutch question
# and never calls ShouldProcess, so PowerShell never asks its English one.
[CmdletBinding(SupportsShouldProcess = $true, PositionalBinding = $false)]
param(
    [string]$Package,
    [string]$ExpectedSha256,
    [string]$ProgramFolder,
    [string]$DataFolder,
    [string]$LogFolder,
    [string]$SiteName = 'DeskSlot',
    [string]$AppPoolName,
    [string]$HostName,
    [int]$Port = 443,
    [string]$CertificateThumbprint,
    [switch]$CreateTestCertificate,
    [string]$AppPoolIdentity,
    [string]$AdminNetwork,
    [string]$AdminUser,
    [switch]$SkipFirstAdmin,
    [switch]$AllowClientWindows,
    [switch]$Verify,
    [switch]$Update,
    [switch]$Remove,
    [switch]$RemoveProgramFiles,
    [switch]$CheckPackage,
    [string]$SettingsFile,
    [switch]$Yes
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
# -WhatIf may only stop changes. In Windows PowerShell 5.1, $WhatIfPreference also stops reading commands in this
# script (Get-FileHash, Import-Module, ...), so they return nothing. The script therefore keeps -WhatIf in its own
# flag and switches the preference off. -Confirm the same: its own question per step, and no English question of a
# cmdlet. -Confirm:$false (used by older calls) means: no question, like -Yes.
$script:WhatIfMode = [bool]$WhatIfPreference
$WhatIfPreference = $false
$script:ConfirmEach = $PSBoundParameters.ContainsKey('Confirm') -and [bool]$PSBoundParameters['Confirm']
$script:AssumeYes = [bool]$Yes -or ($PSBoundParameters.ContainsKey('Confirm') -and -not [bool]$PSBoundParameters['Confirm'])
$ConfirmPreference = 'None'
Import-Module (Join-Path $PSScriptRoot 'DeskSlot.Deploy.psm1') -Force

$script:Started = Get-Date
$script:Log = New-Object System.Collections.Generic.List[string]
$script:LogFile = $null
$script:TempFolder = $null
$script:TestCertificateName = 'DeskSlot-testcertificaat (alleen voor een testomgeving)'
$script:RightsRoots = @()   # the folders of this installation; icacls only inside them (Invoke-Icacls)
$inetsrv = Join-Path $env:windir 'System32\inetsrv'
$script:Bound = @{} + $PSBoundParameters
if (-not $AppPoolName) { $AppPoolName = $SiteName }

function Initialize-RunState {
    # The state of a run: the header, the checks before the list, the notes of the current check or step,
    # the failure and the result lines. A function, so the tests can start a run with fake steps.
    $script:Title = ''
    $script:HeaderRows = [ordered]@{}
    $script:IntroShown = $false
    $script:Checks = New-Object System.Collections.Generic.List[object]
    $script:CurrentCheck = $null
    $script:Notes = $null
    $script:Failure = @()
    $script:FailureShown = $false
    $script:FailCode = 1
    $script:StepSkipped = ''
    $script:ResultLines = @()
    $script:ResultWithLog = $false
    $script:AfterLines = @()
    $script:Cert = $null
    $script:Since = $null
    $script:PackageFileCount = 0
    $script:StepWarnings = 0
    $script:SettingsRow = ''
}
Initialize-RunState

# ------------------------------------------------------------------ output and log

function T([string]$Key, [object[]]$Arguments = @()) { return (Get-DeployText -Key $Key -Arguments $Arguments) }
function Write-Log([string]$Text) { $script:Log.Add(('{0:HH:mm:ss} {1}' -f (Get-Date), $Text)) }
function Write-Screen([string]$Text, [string]$Color = '', [switch]$NoNewline) {
    # Write-Host with a colour also works in a remote session (Enter-PSSession) and in the ISE.
    $p = @{ Object = $Text }
    if ($Color) { $p.ForegroundColor = $Color }
    if ($NoNewline) { $p.NoNewline = $true }
    Write-Host @p
}
function Write-Line([string]$Text, [string]$Color = '') { Write-Log $Text; Write-Screen $Text $Color }
# Details only in the log: file lists, folders, commits, checksums, the output of icacls and IIS.
function Info([string]$Text) { Write-Log "   $Text" }
# A note under the line of the current check or step: Note keeps OK, Warn makes it LET OP.
function Note([string]$Text) {
    Write-Log "   $Text"
    if ($null -ne $script:Notes) { $script:Notes.Add([pscustomobject]@{ Text = $Text; Warn = $false }) } else { Write-Screen "      $Text" }
}
function Warn([string]$Text) {
    Write-Log "   Let op: $Text"
    if ($null -ne $script:Notes) { $script:Notes.Add([pscustomobject]@{ Text = $Text; Warn = $true }) } else { Write-Screen "      Let op: $Text" 'Yellow' }
}
function Get-LogTarget {
    $target = $script:LogFile
    if (-not $target -or -not (Test-Path -LiteralPath (Split-Path $target -Parent))) {
        $target = Join-Path $env:TEMP ('deskslot-uitrolscript-{0:yyyyMMdd-HHmmss}.log' -f $script:Started)
    }
    return $target
}
function Save-Log([string]$Target) {
    try { [System.IO.File]::AppendAllLines($Target, $script:Log, (New-Object System.Text.UTF8Encoding($true))) }
    catch { Write-Screen "Het logbestand kon niet worden geschreven ($Target)." 'Yellow' }
}
function Stop-Script([string]$Text, [string[]]$Detail = @()) {
    # Stops the check or step that is running. The text (and at most three detail lines) is shown under its line.
    Write-Log "   $Text"
    foreach ($d in @($Detail)) { Write-Log "   $d" }
    $script:Failure = @($Text) + @(@($Detail) | Select-Object -First 3)
    if ($script:CurrentCheck) { Close-Check -Failed }
    throw (New-Object System.OperationCanceledException $Text)
}

# ------------------------------------------------------------------ checks, plan and steps

function Start-Check([string]$Name) {
    # A check before the list: everything until Complete-Check (or a Stop-Script) belongs to it.
    $script:CurrentCheck = $Name
    $script:Notes = New-Object System.Collections.Generic.List[object]
    Write-Log ">> Controle vooraf: $Name"
}
function Close-Check([switch]$Failed) {
    $notes = @(); if ($null -ne $script:Notes) { $notes = $script:Notes.ToArray() }
    $warn = @($notes | Where-Object { $_.Warn }).Count
    $status = Get-StepStatus -Failed ([bool]$Failed) -Skipped $false -Warnings $warn
    $texts = @($notes | ForEach-Object { $_.Text })
    if ($Failed) { $texts += @($script:Failure); $script:FailureShown = $true }
    $script:Checks.Add([pscustomobject]@{ Name = $script:CurrentCheck; Status = $status; Notes = $texts })
    Write-Log "   $($script:CurrentCheck): $status"
    $script:CurrentCheck = $null
    $script:Notes = $null
}
function Complete-Check { if ($script:CurrentCheck) { Close-Check } }

function Show-Intro {
    # The header (what the script does, the versions, the site and the log file) and the checks before the list.
    if ($script:IntroShown) { return }
    $script:IntroShown = $true
    if (-not $script:Title) { return }
    $rows = [ordered]@{}
    foreach ($k in @($script:HeaderRows.Keys)) { $rows[$k] = $script:HeaderRows[$k] }
    if ($script:SettingsRow) { $rows[(T RowSettings)] = $script:SettingsRow }
    $log = $script:LogFile
    if (-not $log) { $log = Get-LogTarget }
    $rows[(T RowLog)] = $log
    Write-Screen ''
    foreach ($l in (Format-Header $script:Title $rows)) { Write-Line $l }
    $checks = $script:Checks.ToArray()
    if ($checks.Count -eq 0) { return }
    Write-Screen ''
    # Only on the screen: the log has every check already, where it ran (">> Controle vooraf: ...").
    Write-Screen (T ChecksHeading)
    $width = Get-DottedWidth @($checks | ForEach-Object { "  $($_.Name)" })
    foreach ($c in $checks) {
        Write-Screen (Format-DottedLine "  $($c.Name)" $width) -NoNewline
        Write-Screen " $($c.Status)" (Get-StatusColor $c.Status)
        foreach ($n in @($c.Notes)) { Write-Screen "      $n" }
    }
}

function New-Step([string]$Title, [scriptblock]$Action, [switch]$Optional, [switch]$Interactive, [switch]$ReadOnly, [string[]]$OnFailure = @()) {
    # A change in the list. Optional: declining it with -Confirm skips it. Interactive: the app asks something during the
    # step (the password of the first administrator), so the line comes after it. ReadOnly: the step only reads (the
    # checks of -Verify), so -Confirm does not ask for it. OnFailure: what to do then, in words.
    [pscustomobject]@{ Title = $Title; Action = $Action; Optional = [bool]$Optional; Interactive = [bool]$Interactive; ReadOnly = [bool]$ReadOnly; OnFailure = @($OnFailure) }
}

function Test-CanAsk {
    # Can the script ask a question? Not without a user (a scheduled task, a service, -NonInteractive), so the script
    # stops with a clear message instead of hanging. A remote session (Enter-PSSession) can ask.
    if ($Host.Name -eq 'Default Host') { return $false }
    foreach ($a in [Environment]::GetCommandLineArgs()) { if ($a -match '^[-/](?i:noni)') { return $false } }
    if ($Host.Name -eq 'ServerRemoteHost') { return $true }
    return [Environment]::UserInteractive
}

function Read-AdminUser([string]$Given) {
    # The name of the first administrator: a name with a colon or brackets is refused, like the app does.
    # A given name (-AdminUser or the settings file) that is refused stops the script before the list; a typed name is
    # asked again, at most three times. Enter = skip (an empty name).
    if ($Given) {
        $refused = Test-AdminName $Given
        if ($refused) { Stop-Script (T AdminNameGiven @($refused, $Given)) }
        return $Given
    }
    $max = Get-MaxAdminAttempts
    for ($i = 1; $i -le $max; $i++) {
        $v = Read-Value 'Gebruikersnaam van de eerste lokale beheerder (Enter = overslaan; later met --create-admin)' ''
        if (-not $v) { return '' }
        $refused = Test-AdminName $v
        if (-not $refused) { return $v }
        if ($i -lt $max) { Write-Line ('      ' + (T AdminNameRetry @($refused, ($i + 1), $max))) 'Yellow' }
    }
    Stop-Script (T AdminNameGaveUp @($max))
}

function Read-YesNo([string]$Question) {
    # The question is written by the script itself (also visible when the answer comes from redirected input); only J
    # or j goes on.
    if (-not (Test-CanAsk)) { Stop-Script (T CannotAsk) }
    Write-Screen $Question -NoNewline
    try { $answer = Read-Host } catch { Write-Screen ''; Stop-Script (T CannotAsk) }
    if ($null -eq $answer) { Write-Screen '' }
    Write-Log "$Question$answer"
    return (Test-YesAnswer $answer)
}

function Read-Value([string]$Prompt, [string]$Current) {
    if ($Current) { return $Current }
    if (-not (Test-CanAsk)) { Stop-Script "Waarde ontbreekt en er kan niet worden gevraagd: $Prompt" }
    $v = Read-Host "   $Prompt"
    Write-Log "   ${Prompt}: $v"
    return "$v".Trim()
}

function Invoke-Step($Step, [int]$Index, [int]$Count, [int]$Width) {
    $label = Format-StepLabel $Index $Count $Step.Title
    Write-Log ">> $label"
    $script:Notes = New-Object System.Collections.Generic.List[object]
    $script:StepSkipped = ''
    $failed = $false
    if ($Step.Interactive) { Write-Screen "${label}:" } else { Write-Screen (Format-DottedLine $label $Width) -NoNewline }
    try { $null = & $Step.Action; Write-Log "   Uitgevoerd: $($Step.Title)" }
    catch [System.OperationCanceledException] { $failed = $true }
    catch {
        $failed = $true
        Write-UnexpectedError $_
        $script:Failure = @(T Unexpected $_.Exception.Message)
    }
    $notes = @(); if ($null -ne $script:Notes) { $notes = $script:Notes.ToArray() }
    $status = Get-StepStatus -Failed $failed -Skipped ([bool]$script:StepSkipped) -Warnings (@($notes | Where-Object { $_.Warn }).Count)
    if ($Step.Interactive) { Write-Screen (Format-DottedLine $label $Width) -NoNewline }
    if ($status -eq (T StatusWarning)) { $script:StepWarnings++ }
    Write-Screen " $status" (Get-StatusColor $status)
    Write-Log "   ${label}: $status"
    foreach ($n in $notes) { Write-Screen "      $($n.Text)" }
    if ($script:StepSkipped) { Write-Line "      $($script:StepSkipped)" }
    if ($failed) {
        foreach ($l in @($script:Failure) + @($Step.OnFailure)) { Write-Line "      $l" }
        $script:FailureShown = $true
    }
    $script:Notes = $null
    return (-not $failed)
}

function Invoke-Run([object[]]$Steps, [string]$Success, [string[]]$After = @()) {
    # The header and the checks, then the list of what will really change, one question, and the numbered steps.
    Show-Intro
    $list = @($Steps)
    Write-Screen ''
    if ($list.Count -eq 0) {
        Write-Line (T NothingToDo)
        $script:ResultLines = @(T ResultNothing)
        return 0
    }
    Write-Line (T PlanHeading)
    foreach ($l in (Format-PlanList @($list | ForEach-Object { $_.Title }))) { Write-Line $l }
    # -WhatIf ends here; Write-Result writes the one empty line before "Resultaat:".
    if ($script:WhatIfMode) { $script:ResultLines = @(T ResultWhatIf); return 0 }
    Write-Screen ''
    if ($script:AssumeYes) { Write-Log 'Zonder vraag uitgevoerd (-Yes of -Confirm:$false).' }
    elseif (-not $script:ConfirmEach) {
        if (-not (Read-YesNo (T ConfirmQuestion))) {
            Write-Screen ''
            Write-Line (T NotConfirmed)
            $script:ResultLines = @(T ResultNothing)
            return 1
        }
        Write-Screen ''
    }
    $count = $list.Count
    $labels = @()
    for ($i = 0; $i -lt $count; $i++) { $labels += (Format-StepLabel ($i + 1) $count $list[$i].Title) }
    $width = Get-DottedWidth $labels
    for ($i = 0; $i -lt $count; $i++) {
        $s = $list[$i]
        $n = $i + 1
        if ($script:ConfirmEach -and -not $s.ReadOnly -and -not (Read-YesNo (T StepQuestion $labels[$i]))) {
            if ($s.Optional) {
                Write-Screen (Format-DottedLine $labels[$i] $width) -NoNewline
                Write-Screen " $(T StatusSkipped)" (Get-StatusColor (T StatusSkipped))
                Write-Log "   $($labels[$i]): niet bevestigd, overgeslagen"
                continue
            }
            if ($n -eq 1) { Write-Line (T NotConfirmed); $script:ResultLines = @(T ResultStoppedFirst) }
            else { $script:ResultLines = @(T ResultStopped $n, ($n - 1)); $script:ResultWithLog = $true }
            return 1
        }
        if (-not (Invoke-Step $s $n $count $width)) {
            $script:ResultLines = @(T ResultFailedStep $n)
            $script:ResultWithLog = $true
            return $script:FailCode
        }
    }
    $script:ResultLines = @(Add-ResultWarnings $Success $script:StepWarnings)
    $script:AfterLines = @($After)
    return 0
}

function Write-UnexpectedError($ErrorRecord) {
    # Only in the log: the line, the type and the stack.
    Write-Log "   Onverwachte fout: $($ErrorRecord.Exception.Message)"
    Write-Log "   (regel $($ErrorRecord.InvocationInfo.ScriptLineNumber) in $($ErrorRecord.InvocationInfo.ScriptName); $($ErrorRecord.Exception.GetType().FullName))"
    foreach ($frame in "$($ErrorRecord.ScriptStackTrace)".Split("`n")) { if ($frame.Trim()) { Write-Log "   bij $($frame.Trim())" } }
}

# ------------------------------------------------------------------ system helpers


function Test-IsAdministrator {
    $p = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
    return $p.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Get-LocalAccountName([string]$Sid) {
    return (New-Object Security.Principal.SecurityIdentifier $Sid).Translate([Security.Principal.NTAccount]).Value
}

function Test-AccountExists([string]$Account) {
    try { [void](New-Object Security.Principal.NTAccount $Account).Translate([Security.Principal.SecurityIdentifier]); return $true } catch { return $false }
}

function Get-ServerManager {
    $dll = Join-Path $inetsrv 'Microsoft.Web.Administration.dll'
    if (-not ('Microsoft.Web.Administration.ServerManager' -as [type])) { Add-Type -Path $dll }
    return New-Object Microsoft.Web.Administration.ServerManager
}

function Invoke-NativeCapture([string]$File, [string[]]$Arguments) {
    # Windows PowerShell 5.1 turns stderr of a program into a (terminating) error under ErrorActionPreference Stop;
    # here stderr is just text.
    $old = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { $lines = @(& $File @Arguments 2>&1 | ForEach-Object { "$_" }); $code = $LASTEXITCODE }
    finally { $ErrorActionPreference = $old }
    [pscustomobject]@{ Code = $code; Lines = $lines }
}

function Invoke-Icacls([string]$Path, [string[]]$Arguments, [switch]$Contents) {
    # The only way this script runs icacls: the path is checked first (Test-RightsTarget). -Contents: everything in the
    # folder (<path>\*), never the folder above.
    $check = Test-RightsTarget -Path $Path -AllowedRoots $script:RightsRoots
    if (-not $check.Ok) { Stop-Script $check.Message }
    $target = $check.Message
    if ($Contents) { $target = [System.IO.Path]::Combine($target, '*') }
    return (Invoke-NativeCapture 'icacls.exe' (@($target) + @($Arguments)))
}

function Invoke-Robocopy([string[]]$Arguments) {
    & robocopy.exe @Arguments /NFL /NDL /NJH /NJS /NP /R:2 /W:2 | Out-Null
    if ($LASTEXITCODE -ge 8) { Stop-Script "Kopiëren mislukt (robocopy, code $LASTEXITCODE): $($Arguments[0]) -> $($Arguments[1])" }
}

function Get-IisFeatures {
    # Web-Server, Web-AppInit and Web-Dir-Browsing on Windows Server; the optional features with other names on Windows 10/11.
    $result = [ordered]@{ WebServer = $false; AppInit = $false; DirBrowsing = $false }
    if (Get-Command Get-WindowsFeature -ErrorAction SilentlyContinue) {
        $f = @(Get-WindowsFeature Web-Server, Web-AppInit, Web-Dir-Browsing | Where-Object { $_ })
        $result.WebServer = [bool]($f | Where-Object { $_.Name -eq 'Web-Server' -and $_.Installed })
        $result.AppInit = [bool]($f | Where-Object { $_.Name -eq 'Web-AppInit' -and $_.Installed })
        $result.DirBrowsing = [bool]($f | Where-Object { $_.Name -eq 'Web-Dir-Browsing' -and $_.Installed })
    }
    else {
        $result.WebServer = (Get-WindowsOptionalFeature -Online -FeatureName IIS-WebServerRole).State -eq 'Enabled'
        $result.AppInit = (Get-WindowsOptionalFeature -Online -FeatureName IIS-ApplicationInit).State -eq 'Enabled'
        $result.DirBrowsing = (Get-WindowsOptionalFeature -Online -FeatureName IIS-DirectoryBrowsing).State -eq 'Enabled'
    }
    return [pscustomobject]$result
}

function Get-FolderRightsProblems($Expected) {
    if (-not (Test-Path -LiteralPath $Expected.Path)) { return @("$($Expected.Path): de map bestaat niet") }
    $lines = (Invoke-Icacls -Path $Expected.Path -Arguments @()).Lines
    $problems = @(Compare-FolderRights -Entries (ConvertFrom-IcaclsOutput -Lines $lines -Path $Expected.Path) -Expected $Expected)
    if ($Expected.CheckChildren) {
        # Everything in the data folder (database, backup, keys) only inherits from the folder.
        foreach ($item in Get-ChildItem -LiteralPath $Expected.Path -Recurse -Force -ErrorAction SilentlyContinue) {
            $own = @((Get-Acl -LiteralPath $item.FullName).Access | Where-Object { -not $_.IsInherited })
            if ($own.Count -gt 0) { $problems += Get-DeployText AclChildExplicit $Expected.Path, (Get-RelativePath $Expected.Path $item.FullName) }
        }
    }
    return @($problems)
}

function Set-FolderRights($Expected) {
    $problems = @(Get-FolderRightsProblems $Expected)
    if ($problems.Count -eq 0) { Info "Rechten $($Expected.Role) kloppen al: $($Expected.Path)"; return }
    $problems | ForEach-Object { Info $_ }
    $summary = ($Expected.Entries | ForEach-Object { "$($_.Account) ($($_.Rights))" }) -join ', '
    Info "Rechten $($Expected.Role) instellen: geen overerving; alleen $summary"
    $grant = Invoke-Icacls -Path $Expected.Path -Arguments @(Get-IcaclsGrantArguments $Expected | Select-Object -Skip 1)
    $grant.Lines | ForEach-Object { Info "icacls: $_" }
    if ($grant.Code -ne 0) { Stop-Script "icacls kon de rechten van $($Expected.Path) niet instellen (code $($grant.Code))." }
    $expectedNames = @($Expected.Entries | ForEach-Object { $_.Account.ToLowerInvariant() })
    $lines = (Invoke-Icacls -Path $Expected.Path -Arguments @()).Lines
    foreach ($e in ConvertFrom-IcaclsOutput -Lines $lines -Path $Expected.Path) {
        if ($expectedNames -contains $e.Account.ToLowerInvariant()) { continue }
        $who = $e.Account
        if ($who -match '^S-1-') { $who = '*' + $who }
        [void](Invoke-Icacls -Path $Expected.Path -Arguments @('/remove:g', $who, '/q'))
    }
    if ($Expected.CheckChildren -and @(Get-ChildItem -LiteralPath $Expected.Path -Force).Count -gt 0) {
        [void](Invoke-Icacls -Path $Expected.Path -Arguments @('/reset', '/t', '/c', '/q') -Contents)
    }
    $after = @(Get-FolderRightsProblems $Expected)
    if ($after.Count -gt 0) { $after | ForEach-Object { Info $_ }; Stop-Script "De rechten van $($Expected.Path) kloppen na het instellen nog niet." -Detail $after }
    Info "Rechten $($Expected.Role) ingesteld en gecontroleerd met icacls."
}

function Invoke-AppCommand {
    # Runs DeskSlot.Web.exe with a command, as the current administrator, never with ASPNETCORE_ENVIRONMENT or a
    # connection string from the environment (the commands must use the same database as the site). Interactive: the
    # output is shown while it comes (the password prompt of --create-admin) and the keyboard stays with the app.
    param([string]$Exe, [string[]]$Arguments, [switch]$Interactive)
    foreach ($a in $Arguments) { if ($a.Contains('"')) { Stop-Script 'Een waarde voor een commando mag geen aanhalingsteken bevatten.' } }
    $psi = New-Object System.Diagnostics.ProcessStartInfo $Exe
    $psi.Arguments = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.WorkingDirectory = Split-Path $Exe -Parent
    $psi.StandardOutputEncoding = [Console]::OutputEncoding
    $psi.StandardErrorEncoding = [Console]::OutputEncoding
    foreach ($k in 'ASPNETCORE_ENVIRONMENT', 'DOTNET_ENVIRONMENT', 'ConnectionStrings__Default') {
        if ($psi.EnvironmentVariables.ContainsKey($k)) { $psi.EnvironmentVariables.Remove($k) }
    }
    $p = [System.Diagnostics.Process]::Start($psi)
    $err = $p.StandardError.ReadToEndAsync()
    $text = New-Object System.Text.StringBuilder
    if ($Interactive) {
        while (($c = $p.StandardOutput.Read()) -ge 0) { [void]$text.Append([char]$c); [Console]::Write([char]$c) }
    }
    else { [void]$text.Append($p.StandardOutput.ReadToEnd()) }
    $p.WaitForExit()
    $lines = @($text.ToString().Split("`n") | ForEach-Object { $_.TrimEnd("`r") } | Where-Object { $_ -ne '' })
    [pscustomobject]@{ Code = $p.ExitCode; Lines = $lines; Error = $err.Result.Trim() }
}

function Test-DatabaseLine($Result, [string]$Database) {
    # The first line of every command is "Database: <path>"; it must be the database of the site.
    $first = ''
    if ($Result.Lines.Count -gt 0) { $first = $Result.Lines[0] }
    return ($first -ieq "Database: $Database")
}

function Get-CertificateValues($Cert) {
    $names = @()
    if ($Cert.PSObject.Properties.Name -contains 'DnsNameList' -and $Cert.DnsNameList) { $names = @($Cert.DnsNameList | ForEach-Object { $_.Unicode }) }
    $ekus = @()
    if ($Cert.PSObject.Properties.Name -contains 'EnhancedKeyUsageList' -and $Cert.EnhancedKeyUsageList) { $ekus = @($Cert.EnhancedKeyUsageList | ForEach-Object { $_.ObjectId }) }
    [pscustomobject]@{ Subject = $Cert.Subject; DnsNames = $names; NotBefore = $Cert.NotBefore; NotAfter = $Cert.NotAfter; HasPrivateKey = $Cert.HasPrivateKey; Ekus = $ekus }
}

function Test-CertificateChain($Cert) {
    # Chain and revocation with internal sources only (TECHNISCHE-NASLAG 8.3). Returns the problems.
    $chain = New-Object System.Security.Cryptography.X509Certificates.X509Chain
    $chain.ChainPolicy.RevocationMode = 'Online'
    $chain.ChainPolicy.RevocationFlag = 'ExcludeRoot'
    $chain.ChainPolicy.UrlRetrievalTimeout = [TimeSpan]::FromSeconds(15)
    if ($chain.Build($Cert)) { return @() }
    return @($chain.ChainStatus | ForEach-Object { "$($_.Status): $($_.StatusInformation.Trim())" } | Select-Object -Unique)
}

function Get-InstalledManifest([string]$Program) {
    $f = Join-Path $Program 'manifest.json'
    if (-not (Test-Path -LiteralPath $f)) { return $null }
    return (Get-Content $f -Raw | ConvertFrom-Json)
}

function Open-Package([string]$Zip, [string]$Expected, [switch]$Detailed) {
    # Checksum, manifest and the list of files straight from the zip file, then a trial unpack into %TEMP% and a check
    # per expected file. Every step is shown (also in the log), so a problem on a server can be read from the output.
    # Paths only with -LiteralPath or .NET ([ ] are wildcards for -Path), and relative names never by cutting characters
    # off a path: %TEMP% can be a short 8.3 name (ADMINI~1) while Get-ChildItem returns the long name.
    if (-not $Zip) { Stop-Script 'Geef het pakket op met -Package <zip-bestand>.' }
    $full = $Zip
    if (-not [System.IO.Path]::IsPathRooted($full)) {
        # Relative: first the PowerShell location, then the working folder of the process. A folder with [ ] cannot be
        # the location of a new powershell.exe (it falls back to its own folder), but it is still the working folder.
        $candidates = @([System.IO.Path]::Combine((Get-Location -PSProvider FileSystem).ProviderPath, $Zip), [System.IO.Path]::Combine([Environment]::CurrentDirectory, $Zip))
        $full = $candidates[0]
        foreach ($c in $candidates) { if ([System.IO.File]::Exists($c)) { $full = $c; break } }
    }
    $zipPath = [System.IO.Path]::GetFullPath($full)
    Info "a. Pakket: $zipPath"
    if (-not [System.IO.File]::Exists($zipPath)) {
        $suggestion = Get-PackageSuggestion -Typed $Zip -FullPath $zipPath
        if ($suggestion) { Stop-Script (Get-DeployText PackageDidYouMean @($Zip, $suggestion)) }
        Stop-Script "Het pakket $zipPath bestaat niet."
    }
    $name = [System.IO.Path]::GetFileName($zipPath)
    if (-not $Expected) {
        $shaFile = "$zipPath.sha256"
        if (-not [System.IO.File]::Exists($shaFile)) { Stop-Script "Het bestand met de controlesom ontbreekt: $shaFile (of geef -ExpectedSha256 op)." }
        $Expected = Get-ChecksumFromFile -Lines ([System.IO.File]::ReadAllLines($shaFile)) -FileName $name
    }
    $check = Test-Checksum -Expected $Expected -Actual (Get-Sha256 $zipPath) -FileName $name
    if (-not $check.Ok) { Stop-Script $check.Message }
    Info "Controlesom klopt: $($check.Message)"
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $manifest = $null
    $archive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    $unsafe = @()
    try {
        $raw = @($archive.Entries | ForEach-Object { $_.FullName })
        # A name with .., a drive letter or a leading \ or / is refused here, before anything is unpacked.
        $unsafe = @(Find-UnsafeEntryNames $raw)
        $names = @(ConvertTo-PackageEntryNames $raw)
        $entry = $archive.GetEntry('manifest.json')
        if ($entry) { $reader = New-Object System.IO.StreamReader($entry.Open()); try { $manifest = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() } }
    }
    finally { $archive.Dispose() }
    if ($unsafe.Count -gt 0) { $unsafe | ForEach-Object { Info $_ }; Stop-Script 'Het pakket is niet veilig en wordt niet uitgepakt.' -Detail $unsafe }
    Info "c. In het zip-bestand: $($names.Count) bestanden:"
    foreach ($nm in $names) { Info "   $nm" }
    $problems = @(Test-PackageManifest $manifest)
    if ($problems.Count -gt 0) { $problems | ForEach-Object { Info $_ }; Stop-Script 'Het pakket is niet bruikbaar.' -Detail $problems }
    Info "Pakket: versie $($manifest.version), commit $($manifest.commit), gemaakt $($manifest.built), $($manifest.pdfLibrary)."
    $base = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
    $script:TempFolder = [System.IO.Path]::Combine($base, 'deskslot-uitrol-' + [guid]::NewGuid().ToString('N'))
    [System.IO.Compression.ZipFile]::ExtractToDirectory($zipPath, $script:TempFolder)
    $script:TempFolder = [System.IO.Path]::GetFullPath($script:TempFolder)
    $extracted = @([System.IO.Directory]::GetFiles($script:TempFolder, '*', [System.IO.SearchOption]::AllDirectories))
    Info "b. Uitgepakt naar $($script:TempFolder) ($($extracted.Count) bestanden; de map wordt aan het eind weer verwijderd)"
    $report = @(Get-PackageFileReport -EntryNames $names -ExtractedRoot $script:TempFolder)
    $problems = @(Test-PackageFiles -RelativePaths $names -RequireManifest)
    $problems += @($report | Where-Object { $_.InZip -and -not $_.Ok } | ForEach-Object { "$($_.File): $($_.Reason)" })
    if ($Detailed -or $problems.Count -gt 0) {
        Info 'd. Per verwacht bestand:'
        foreach ($x in $report) {
            if ($x.Ok) { Info "   gevonden      $($x.File)" } else { Info "   NIET GEVONDEN $($x.File): $($x.Reason)" }
        }
    }
    if ($problems.Count -gt 0) { $problems | ForEach-Object { Info $_ }; Stop-Script 'Het pakket is niet compleet.' -Detail $problems }
    Info "Pakket compleet ($($names.Count) bestanden)."
    $script:PackageFileCount = $names.Count
    return $manifest
}

function Test-Prerequisites {
    if ($PSVersionTable.PSEdition -ne 'Desktop') { Stop-Script 'Start dit script met Windows PowerShell 5.1 (powershell.exe), niet met PowerShell 7 (pwsh).' }
    if (-not (Test-IsAdministrator)) { Stop-Script 'Start PowerShell als administrator (rechtermuisknop, Als administrator uitvoeren).' }
    $os = Get-CimInstance Win32_OperatingSystem
    $r = Test-SupportedOs -ProductType $os.ProductType -Build ([int]$os.BuildNumber) -AllowClient:$AllowClientWindows
    if (-not $r.Ok) { Stop-Script $r.Message }
    Info "$($os.Caption): $($r.Message)"
    if (-not (Test-Path -LiteralPath (Join-Path $inetsrv 'appcmd.exe')) -or -not (Test-Path -LiteralPath (Join-Path $inetsrv 'Microsoft.Web.Administration.dll'))) {
        Stop-Script 'IIS is niet geïnstalleerd (Install-WindowsFeature Web-Server, Web-AppInit; TECHNISCHE-NASLAG 8.2).'
    }
    $features = Get-IisFeatures
    if (-not $features.WebServer) { Stop-Script 'De rol Web-Server (IIS) is niet geïnstalleerd.' }
    if (-not $features.AppInit) {
        if ($os.ProductType -eq 1) { Warn 'Application Initialization (IIS-ApplicationInit) ontbreekt; op een proef-pc toegestaan, op de server verplicht.' }
        else { Stop-Script 'Application Initialization (Web-AppInit) ontbreekt: Install-WindowsFeature Web-AppInit (met -Source als de server geen Windows Update gebruikt).' }
    }
    else { Info 'IIS met Web-Server en Application Initialization.' }
    if (-not (Test-Path -LiteralPath (Join-Path $env:ProgramFiles 'IIS\Asp.Net Core Module\V2\aspnetcorev2.dll'))) {
        Stop-Script 'De ASP.NET Core Module V2 ontbreekt: installeer de ASP.NET Core Hosting Bundle 10.0 ná IIS (TECHNISCHE-NASLAG 8.2).'
    }
}

function Test-Runtime($Manifest) {
    $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    if (-not (Test-Path -LiteralPath $dotnet)) { Stop-Script 'dotnet.exe ontbreekt: installeer de ASP.NET Core Hosting Bundle 10.0.' }
    $list = (Invoke-NativeCapture $dotnet @('--list-runtimes')).Lines
    $list | ForEach-Object { Info "dotnet --list-runtimes: $_" }
    $rt = Test-HostingRuntime -ListRuntimes $list -Minimum $Manifest.runtime.tested
    if (-not $rt.Ok) { Stop-Script $rt.Message }
    Info "Hosting Bundle: $($rt.Message)"
    $newer = Get-HostingRuntimeNote -ListRuntimes $list -Minimum $Manifest.runtime.tested
    if ($newer) { Note $newer }
}

# ------------------------------------------------------------------ IIS: read

function Get-Bindings($Site) {
    # A copy of the bindings, so they can be removed one by one.
    $list = New-Object System.Collections.ArrayList
    foreach ($b in $Site.Bindings) { [void]$list.Add($b) }
    return , $list.ToArray()
}

function Get-SiteState([string]$Name) {
    $sm = Get-ServerManager
    $site = $sm.Sites[$Name]
    if (-not $site) { return $null }
    $app = $site.Applications['/']
    $bindings = @($site.Bindings | ForEach-Object {
        $hash = ''
        if ($_.CertificateHash) { $hash = (($_.CertificateHash | ForEach-Object { $_.ToString('X2') }) -join '') }
        $flags = 0
        try { $flags = [int]$_.SslFlags } catch { }
        [pscustomobject]@{ Protocol = $_.Protocol; Information = $_.BindingInformation; SslFlags = $flags; CertificateHash = $hash; Host = $_.Host }
    })
    $state = 'Unknown'
    try { $state = "$($site.State)" } catch { }
    [pscustomobject]@{
        Name = $Name; PhysicalPath = [Environment]::ExpandEnvironmentVariables($app.VirtualDirectories['/'].PhysicalPath)
        AppPool = $app.ApplicationPoolName; Preload = [bool]$app.GetAttributeValue('preloadEnabled'); Bindings = $bindings; State = $state
    }
}

function Get-PoolState([string]$Name) {
    $sm = Get-ServerManager
    $pool = $sm.ApplicationPools[$Name]
    if (-not $pool) { return $null }
    $state = 'Unknown'
    try { $state = "$($pool.State)" } catch { }
    [pscustomobject]@{
        State = $state
        Settings = [ordered]@{
            ManagedRuntimeVersion = $pool.ManagedRuntimeVersion
            ManagedPipelineMode = "$($pool.ManagedPipelineMode)"
            StartMode = "$($pool.StartMode)"
            IdleTimeoutMinutes = [int]$pool.ProcessModel.IdleTimeout.TotalMinutes
            MaxProcesses = [int]$pool.ProcessModel.MaxProcesses
            DisallowOverlappingRotation = [bool]$pool.Recycling.DisallowOverlappingRotation
            IdentityType = "$($pool.ProcessModel.IdentityType)"
            UserName = "$($pool.ProcessModel.UserName)"
        }
    }
}

function Get-InstalledLayout([string]$Site) {
    # Reads the folders of an existing installation from IIS and appsettings.Production.json (for -Verify, -Update, -Remove).
    $s = Get-SiteState $Site
    if (-not $s) { Stop-Script "De site $Site bestaat niet in IIS." }
    $data = ''
    $settings = Join-Path $s.PhysicalPath 'appsettings.Production.json'
    if (Test-Path -LiteralPath $settings) {
        $db = Get-ProductionDatabasePath (Get-Content $settings -Raw)
        if ($db) { $data = Split-Path $db -Parent }
    }
    $layout = Resolve-DeployLayout -ProgramFolder $s.PhysicalPath -DataFolder $data -LogFolder $LogFolder
    if (-not $layout.Ok) { $layout.Problems | ForEach-Object { Info $_ }; Stop-Script 'De mappen van de bestaande installatie kloppen niet.' -Detail $layout.Problems }
    return $layout
}

function Get-PoolAccount([string]$Pool) {
    $p = Get-PoolState $Pool
    if (-not $p) { return "IIS AppPool\$Pool" }
    if ($p.Settings.IdentityType -eq 'ApplicationPoolIdentity') { return "IIS AppPool\$Pool" }
    return $p.Settings.UserName
}

function Get-ExpectedFolderRights($Layout, [string]$PoolAccount) {
    $script:RightsRoots = @($Layout.Program, $Layout.Data, $Layout.Logs)
    return @(Get-ExpectedRights -Layout $Layout -PoolAccount $PoolAccount -AdministratorsName (Get-LocalAccountName 'S-1-5-32-544') -SystemName (Get-LocalAccountName 'S-1-5-18'))
}

function Wait-PoolStopped([string]$Pool) {
    for ($i = 0; $i -lt 60; $i++) {
        $sm = Get-ServerManager
        $workers = @($sm.WorkerProcesses | Where-Object { $_.AppPoolName -eq $Pool })
        if ($workers.Count -eq 0) { return }
        Start-Sleep -Seconds 1
    }
    Stop-Script "Het werkproces van $Pool stopt niet binnen een minuut. Er is niets gekopieerd."
}

function Invoke-WarmUp([string]$HostName, [int]$Port) {
    # First request, so the app starts (and AlwaysRunning keeps it running). Locally via --resolve: tests IIS on this server.
    [void](Invoke-NativeCapture 'curl.exe' @('-s', '-o', 'NUL', '-k', '--max-time', '60', '--resolve', "${HostName}:${Port}:127.0.0.1", "https://${HostName}:${Port}/"))
}

# ------------------------------------------------------------------ event source

function Get-EventSourceLog([string]$Source) {
    # The log the source is registered in, or $null. Needs administrator rights (this script runs as administrator).
    try { if ([System.Diagnostics.EventLog]::SourceExists($Source)) { return [System.Diagnostics.EventLog]::LogNameFromSourceName($Source, '.') } }
    catch { }
    return $null
}

function Register-EventSource([string]$Source, [string]$Log) { [System.Diagnostics.EventLog]::CreateEventSource($Source, $Log) }

function Test-EventSourceNeeded {
    # The app only writes to the event log; making the source "DeskSlot" in Application is for an administrator.
    # Repeatable: an existing source is left alone, also one in another log (that is reported, never changed).
    $current = Get-EventSourceLog (Get-EventSourceName)
    $state = Test-EventSourceState -Log $current
    if ($state.Ok) { Info "Bestaat al: $($state.Message)."; return $false }
    if ($current) { Warn $state.Message; return $false }
    return $true
}

function Get-SiteAddress($State) {
    # "https://<host>" (with ":<port>" when it is not 443) of the https binding, or empty.
    $https = @($State.Bindings | Where-Object { $_.Protocol -eq 'https' })
    if ($https.Count -eq 0) { return '' }
    $parts = $https[0].Information.Split(':')
    if ($parts[1] -eq '443') { return "https://$($parts[2])" }
    return "https://$($parts[2]):$($parts[1])"
}

function Get-DirectoryBrowseEnabled([string]$Site) {
    # The effective value of system.webServer/directoryBrowse for the site (applicationHost.config and web.config), or
    # $null when it cannot be read.
    try {
        $sm = Get-ServerManager
        $section = $sm.GetWebConfiguration($Site).GetSection('system.webServer/directoryBrowse')
        return [bool]$section.GetAttributeValue('enabled')
    }
    catch { Info "Directory browsing kon niet worden gelezen: $($_.Exception.Message)"; return $null }
}

# ------------------------------------------------------------------ Verify

function Get-VerifyResults([string]$Site, $Since) {
    # All checks of -Verify, without output on the screen: Name, Ok, Warn and Detail per check.
    $results = New-Object System.Collections.Generic.List[object]
    function Add-Result([string]$Name, [bool]$Ok, [string]$Detail, [switch]$Warn) { $results.Add([pscustomobject]@{ Name = $Name; Ok = $Ok; Warn = [bool]$Warn; Detail = $Detail }) }

    $s = Get-SiteState $Site
    if (-not $s) { Add-Result 'Site' $false "de site $Site bestaat niet"; return , $results.ToArray() }
    $layout = Get-InstalledLayout $Site
    $pool = Get-PoolState $s.AppPool
    $https = @($s.Bindings | Where-Object { $_.Protocol -eq 'https' })
    $hostName = ''; $port = 443
    if ($https.Count -gt 0) { $parts = $https[0].Information.Split(':'); $port = [int]$parts[1]; $hostName = $parts[2] }
    $manifest = Get-InstalledManifest $layout.Program
    $version = '(onbekend)'
    if ($manifest) { $version = "$($manifest.version) (commit $($manifest.commit))" }
    Add-Result 'Versie' ([bool]$manifest) $version

    if (-not $pool) { Add-Result 'App pool' $false "app pool $($s.AppPool) bestaat niet" }
    else {
        $kind = Get-PoolIdentityKind $pool.Settings.IdentityType
        if ($pool.Settings.IdentityType -eq 'SpecificUser') { $kind = Get-PoolIdentityKind $pool.Settings.UserName }
        $diff = @(Compare-Settings -Current $pool.Settings -Expected (Get-ExpectedPoolSettings $kind))
        $detail = "No Managed Code, AlwaysRunning, idleTimeout 0, één proces, geen overlappende recycle; identiteit $(Get-PoolAccount $s.AppPool); $($pool.State)"
        if ($diff.Count -gt 0) { $detail = ($diff | ForEach-Object { $_.Text }) -join '; ' }
        if ($pool.State -ne 'Started') { $diff += 'gestopt'; $detail = "$detail; de app pool is niet gestart ($($pool.State))" }
        Add-Result 'App pool' ($diff.Count -eq 0) $detail
    }
    $siteProblems = @()
    if (-not ($s.PhysicalPath -ieq $layout.Program)) { $siteProblems += "fysiek pad $($s.PhysicalPath)" }
    if (-not $s.Preload) { $siteProblems += 'preloadEnabled staat uit' }
    if ($s.State -ne 'Started') { $siteProblems += "site niet gestart ($($s.State))" }
    $detail = "pad $($s.PhysicalPath), preloadEnabled aan"
    if ($siteProblems.Count -gt 0) { $detail = $siteProblems -join '; ' }
    Add-Result 'Site' ($siteProblems.Count -eq 0) $detail

    $thumb = ''
    if ($https.Count -gt 0) { $thumb = $https[0].CertificateHash }
    $b = @(Test-SiteBindings -Bindings $s.Bindings -HostName $hostName -Port $port -Thumbprint $thumb)
    $detail = "alleen https://${hostName}:$port met SNI, geen http"
    if ($b.Count -gt 0) { $detail = $b -join '; ' }
    Add-Result 'Bindings' ($b.Count -eq 0) $detail

    $cert = $null
    if ($thumb) { $cert = Get-Item "Cert:\LocalMachine\My\$thumb" -ErrorAction SilentlyContinue }
    if (-not $cert) { Add-Result 'Certificaat' $false 'het gekoppelde certificaat staat niet in de computeropslag (Persoonlijk)' }
    else {
        $c = Test-CertificateChoice -Certificate (Get-CertificateValues $cert) -HostName $hostName
        $chain = @(Test-CertificateChain $cert)
        $problems = @($c.Problems) + @($chain)
        $detail = "$($cert.Subject), geldig tot $($cert.NotAfter.ToString('yyyy-MM-dd')), keten en intrekking gecontroleerd"
        if ($cert.FriendlyName -eq $script:TestCertificateName) { $problems += 'testcertificaat van dit script (alleen voor een testomgeving); op de server een certificaat van de interne CA' }
        if ($problems.Count -gt 0) { $detail = $problems -join '; ' }
        elseif ($c.Warnings.Count -gt 0) { $detail = "$detail; " + ($c.Warnings -join '; ') }
        Add-Result 'Certificaat' ($problems.Count -eq 0) $detail
    }

    $account = Get-PoolAccount $s.AppPool
    foreach ($e in Get-ExpectedFolderRights $layout $account) {
        $p = @(Get-FolderRightsProblems $e)
        $detail = "$($e.Path): alleen " + (($e.Entries | ForEach-Object { "$($_.Account) ($($_.Rights))" }) -join ', ')
        if ($p.Count -gt 0) { $detail = $p -join '; ' }
        Add-Result "Rechten $($e.Role)" ($p.Count -eq 0) $detail
    }

    # https answer with a valid certificate, on this server (--resolve to 127.0.0.1, so DNS does not matter here)
    $url = "https://${hostName}:${port}/api/organization"
    $curlArgs = @('-s', '-S', '-o', 'NUL', '-D', '-', '--max-time', '60', '--resolve', "${hostName}:${port}:127.0.0.1", $url)
    $c1 = Invoke-NativeCapture 'curl.exe' $curlArgs
    $c1.Lines | ForEach-Object { Info "curl: $_" }
    $status = @($c1.Lines | Where-Object { $_ -match '^HTTP/\S+\s+\d{3}' } | Select-Object -Last 1)
    $hsts = @($c1.Lines | Where-Object { $_ -match '^(?i)strict-transport-security:' }).Count -gt 0
    if ($c1.Code -eq 0 -and $status.Count -gt 0 -and $status[0] -match '\s200\b') {
        $detail = "$url antwoordt 200 met een vertrouwd certificaat"
        if (-not $hsts) { $detail = "$detail, maar zonder HSTS-kop" }
        Add-Result 'Https' $hsts $detail
    }
    elseif ($c1.Code -eq 60 -or $c1.Code -eq 35) {
        # Tell apart: the site answers, but the certificate (or its revocation check) is not valid for this server.
        $c2 = Invoke-NativeCapture 'curl.exe' (@('-k') + $curlArgs)
        $answer = 'antwoordt ook zonder certificaatcontrole niet;'
        if ($c2.Code -eq 0) { $answer = 'antwoordt wel, maar' }
        $why = @($c1.Lines | Where-Object { $_ -match 'curl:' } | Select-Object -Last 1) -join ''
        Add-Result 'Https' $false "$url $answer het certificaat is niet geldig of niet te controleren vanaf deze server ($why)"
    }
    else { Add-Result 'Https' $false "$url antwoordt niet goed (curl $($c1.Code); $(@($c1.Lines | Select-Object -First 2) -join ' '))" }

    # The security headers of the same answer: the enforced CSP and the rest of SecurityHeaders, no
    # Server or X-Powered-By. Only reading: the refused POST without the own header stays a check by hand.
    $r = Test-SecurityHeaders -CurlCode $c1.Code -Lines $c1.Lines
    Add-Result 'Beveiligingskoppen' $r.Ok $r.Message

    # /health: the same way as Https; passed only with 200 and "ok"
    $healthUrl = "https://${hostName}:${port}/health"
    $h = Invoke-NativeCapture 'curl.exe' @('-s', '-S', '-w', '\n%{http_code}', '--max-time', '30', '--resolve', "${hostName}:${port}:127.0.0.1", $healthUrl)
    $r = Test-HealthAnswer -CurlCode $h.Code -Lines $h.Lines -Url $healthUrl
    Add-Result 'Gezondheid' $r.Ok $r.Message
    $r = Test-EventSourceState -Log (Get-EventSourceLog (Get-EventSourceName))
    Add-Result 'Gebeurtenisbron' $r.Ok $r.Message

    $sinceTime = $Since
    $sm = Get-ServerManager
    $workers = @($sm.WorkerProcesses | Where-Object { $_.AppPoolName -eq $s.AppPool })
    if (-not $sinceTime) {
        $sinceTime = (Get-Date).AddHours(-1)
        if ($workers.Count -gt 0) { $sinceTime = (Get-Process -Id $workers[0].ProcessId).StartTime.AddMinutes(-1) }
    }
    $events = @()
    try { $events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'IIS AspNetCore Module V2'; Id = 1035, 1007; StartTime = $sinceTime } -ErrorAction Stop) } catch { $events = @() }
    $detail = "geen gebeurtenis 1035 of 1007 sinds $($sinceTime.ToString('yyyy-MM-dd HH:mm'))"
    if ($events.Count -gt 0) {
        $last = (@($events[0].Message -split "`n" | ForEach-Object { $_.Trim() } | Where-Object { $_ } | Select-Object -Last 3)) -join ' '
        $detail = "$($events.Count) gebeurtenis(sen) 1035/1007 sinds $($sinceTime.ToString('HH:mm')); de oorzaak staat in 1035 in het logboek Toepassing: $last"
    }
    Add-Result 'Opstartfouten' ($events.Count -eq 0) $detail

    $keys = @(Get-ChildItem -LiteralPath $layout.Keys -Filter 'key-*.xml' -ErrorAction SilentlyContinue)
    $detail = "$($keys.Count) sleutel(s) in $($layout.Keys)"
    Add-Result 'Sleutels' ($keys.Count -gt 0) $detail

    $stray = @(Get-CimInstance Win32_Process -Filter "Name = 'DeskSlot.Web.exe'" | Where-Object { $_.ExecutablePath -and (Test-IsSameOrInside $_.ExecutablePath $layout.Program) })
    $detail = "één werkproces (w3wp, proces $(@($workers | ForEach-Object { $_.ProcessId }) -join ', '))"
    $ok = ($workers.Count -eq 1 -and $stray.Count -eq 0)
    if ($workers.Count -ne 1) { $detail = "$($workers.Count) werkprocessen voor $($s.AppPool) (er moet er precies één draaien)" }
    if ($stray.Count -gt 0) { $detail = "$detail; er draait ook een losse DeskSlot.Web.exe (proces $(@($stray | ForEach-Object { $_.ProcessId }) -join ', ')): stop die, er mag maar één instantie op de database werken" }
    Add-Result 'Eén proces' $ok $detail

    $lic = Join-Path $layout.Program 'licenses\LICENSE-LiberationSans.txt'
    Add-Result 'Licenties' (Test-Path -LiteralPath $lic) $lic

    $exe = Join-Path $layout.Program 'DeskSlot.Web.exe'
    $show = Invoke-AppCommand -Exe $exe -Arguments @('--show-ip-restriction')
    $show.Lines | ForEach-Object { Info "--show-ip-restriction: $_" }
    $sameDb = Test-DatabaseLine $show $layout.Database
    $detail = "$($layout.Database) (dezelfde als de commando's gebruiken)"
    if (-not (Test-Path -LiteralPath $layout.Database)) { $sameDb = $false; $detail = "$($layout.Database) bestaat niet" }
    elseif (-not $sameDb) { $detail = "de commando's gebruiken een andere database: $(@($show.Lines)[0])" }
    Add-Result 'Database' $sameDb $detail
    $detail = ($show.Lines | Select-Object -Skip 1) -join ' '
    if ($show.Code -eq 2) { $detail = "geen IP-beperking: $detail" } elseif ($show.Code -ne 0) { $detail = "het commando faalde (code $($show.Code)): $($show.Error)" }
    Add-Result 'IP-beperking' ($show.Code -eq 0) $detail

    $features = Get-IisFeatures
    Add-Result 'Application Initialization' $features.AppInit 'nodig voor preloadEnabled en AlwaysRunning'
    # Directory Browsing: the app does not need it; on = a list of files for everyone.
    $d = Get-DirectoryBrowseCheck -Enabled (Get-DirectoryBrowseEnabled $Site) -FeatureInstalled $features.DirBrowsing
    Add-Result 'Directory browsing' $d.Ok $d.Detail -Warn:$d.Warn

    return , $results.ToArray()
}

function Show-VerifyReport($Report) {
    Write-Screen ''
    foreach ($l in $Report.Lines) {
        Write-Screen $l.Text -NoNewline
        Write-Screen " $($l.Status)" (Get-StatusColor $l.Status)
        Write-Log "$($l.Text) $($l.Status)  $($l.Detail)"
        if ($l.Status -ne (T StatusOk) -and $l.Detail) { Write-Screen "      $($l.Detail)" }
    }
}

function Invoke-VerifyMode {
    $script:Title = T TitleVerify
    if (-not (Test-IsAdministrator)) { Stop-Script 'Start PowerShell als administrator.' }
    if ($PSVersionTable.PSEdition -ne 'Desktop') { Stop-Script 'Start dit script met Windows PowerShell 5.1 (powershell.exe).' }
    $state = Get-SiteState $SiteName
    if ($state) {
        try {
            $layout = Get-InstalledLayout $SiteName
            $script:LogFile = Join-Path $layout.Logs ('uitrolscript-verify-{0:yyyyMMdd-HHmmss}.log' -f $script:Started)
            $script:HeaderRows[(T RowVersion)] = Format-ManifestVersion (Get-InstalledManifest $layout.Program)
        }
        catch [System.OperationCanceledException] { }
        $script:HeaderRows[(T RowSite)] = "$SiteName ($(Get-SiteAddress $state))"
    }
    else { $script:HeaderRows[(T RowSite)] = $SiteName }
    Show-Intro
    $report = Format-VerifyReport (Get-VerifyResults $SiteName $null)
    Show-VerifyReport $report
    $script:ResultLines = @($report.Summary)
    return $report.ExitCode
}

function Invoke-VerifyStep([string]$Site) {
    # The checks of -Verify as the last step of an installation or update: on the screen only what is not OK.
    $report = Format-VerifyReport (Get-VerifyResults $Site $script:Since)
    foreach ($l in $report.Lines) { Info "$($l.Text) $($l.Status)  $($l.Detail)" }
    Info $report.Summary
    if ($report.ExitCode -ne 0) {
        $script:FailCode = $report.ExitCode
        $bad = @($report.Lines | Where-Object { $_.Status -eq (T StatusFailed) } | ForEach-Object { "$($_.Name): $($_.Detail)" })
        Stop-Script (T VerifyStepFailed $report.Failed, $report.Count) -Detail $bad
    }
    foreach ($l in @($report.Lines | Where-Object { $_.Status -eq (T StatusWarning) })) { Warn "$($l.Name): $($l.Detail)" }
}

function Wait-AppHealthy([string]$HostName, [int]$Port) {
    # After starting: the first request, then /health until it answers "ok" (at most about a minute).
    Invoke-WarmUp $HostName $Port
    $url = "https://${HostName}:${Port}/health"
    for ($i = 0; $i -lt 30; $i++) {
        $h = Invoke-NativeCapture 'curl.exe' @('-s', '-S', '-k', '-w', '\n%{http_code}', '--max-time', '10', '--resolve', "${HostName}:${Port}:127.0.0.1", $url)
        $r = Test-HealthAnswer -CurlCode $h.Code -Lines $h.Lines -Url $url
        if ($r.Ok) { Info $r.Message; return }
        Start-Sleep -Seconds 2
    }
    Warn (T NotHealthyYet $url)
}

# ------------------------------------------------------------------ CheckPackage

function Test-PackageOnly {
    # Read only, no administrator needed: checksum, manifest, contents and a trial unpack into %TEMP% (removed again).
    $script:Title = T TitleCheckPackage
    $script:HeaderRows[(T RowPackage)] = $Package
    Start-Check (T CheckPackageName)
    $manifest = Open-Package $Package $ExpectedSha256 -Detailed
    $script:HeaderRows[(T RowVersion)] = Format-ManifestVersion $manifest
    Note (T PackageComplete $script:PackageFileCount)
    Complete-Check
    Start-Check (T CheckRuntime)
    $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'
    if (Test-Path -LiteralPath $dotnet) {
        $list = (Invoke-NativeCapture $dotnet @('--list-runtimes')).Lines
        $rt = Test-HostingRuntime -ListRuntimes $list -Minimum $manifest.runtime.tested
        if ($rt.Ok) {
            Info "Hosting Bundle: $($rt.Message)"
            $newer = Get-HostingRuntimeNote -ListRuntimes $list -Minimum $manifest.runtime.tested
            if ($newer) { Note $newer }
        }
        else { Warn $rt.Message }
    }
    else { Note (T NoDotnetHere) }
    Complete-Check
    Show-Intro
    $script:ResultLines = @(T ResultPackageOk)
    return 0
}

# ------------------------------------------------------------------ Install

function Select-Certificate([string]$HostName) {
    if ($CreateTestCertificate) {
        $existing = @(Get-ChildItem Cert:\LocalMachine\My | Where-Object { $_.FriendlyName -eq $script:TestCertificateName -and $_.NotAfter -gt (Get-Date) -and (@($_.DnsNameList | ForEach-Object { $_.Unicode }) -contains $HostName) })
        if ($existing.Count -gt 0) { Info "Testcertificaat bestaat al: $($existing[0].Thumbprint)"; return $existing[0] }
        Warn 'met -CreateTestCertificate maakt het script een zelfondertekend certificaat; alleen voor een testomgeving, nooit op de server in gebruik.'
        return $null
    }
    $all = @(Get-ChildItem Cert:\LocalMachine\My | Sort-Object NotAfter -Descending)
    if ($CertificateThumbprint) {
        $c = $all | Where-Object { $_.Thumbprint -ieq $CertificateThumbprint.Replace(' ', '') } | Select-Object -First 1
        if (-not $c) { Stop-Script "Er staat geen certificaat met vingerafdruk $CertificateThumbprint in de computeropslag (Persoonlijk)." }
    }
    else {
        if ($all.Count -eq 0) { Stop-Script 'Er staat geen certificaat in de computeropslag (Cert:\LocalMachine\My). Vraag een certificaat aan bij de interne CA (handleiding installatie, kopje 3. Het certificaat).' }
        # A question: the list is on the screen, so the administrator can choose.
        Write-Line 'Certificaten in de computeropslag (Persoonlijk):'
        for ($i = 0; $i -lt $all.Count; $i++) {
            $v = Get-CertificateValues $all[$i]
            $fit = Test-CertificateChoice -Certificate $v -HostName $HostName
            $mark = 'geschikt'
            if ($fit.Problems.Count -gt 0) { $mark = 'niet geschikt: ' + ($fit.Problems -join '; ') }
            Write-Line ('  [{0}] {1}' -f ($i + 1), $all[$i].Subject)
            Write-Line ('      namen: {0}; geldig tot {1}; vingerafdruk {2}' -f (($v.DnsNames -join ', ')), $all[$i].NotAfter.ToString('yyyy-MM-dd'), $all[$i].Thumbprint)
            Write-Line "      $mark"
        }
        $answer = Read-Value 'Kies het nummer van het certificaat' ''
        $n = 0
        if (-not [int]::TryParse($answer, [ref]$n) -or $n -lt 1 -or $n -gt $all.Count) { Stop-Script "Geen geldige keuze: $answer" }
        $c = $all[$n - 1]
    }
    $fit = Test-CertificateChoice -Certificate (Get-CertificateValues $c) -HostName $HostName
    if ($fit.Problems.Count -gt 0) { Stop-Script ("Dit certificaat is niet bruikbaar: " + ($fit.Problems -join '; ') + '.') }
    $fit.Warnings | ForEach-Object { Warn $_ }
    $chain = @(Test-CertificateChain $c)
    if ($chain.Count -gt 0) { $chain | ForEach-Object { Info $_ }; Stop-Script 'De keten of de intrekking van het certificaat is niet te controleren met de interne bronnen.' -Detail $chain }
    Info "Certificaat: $($c.Subject), geldig tot $($c.NotAfter.ToString('yyyy-MM-dd')), vingerafdruk $($c.Thumbprint)."
    return $c
}

function Set-PoolSettings($Identity, $Password) {
    $sm = Get-ServerManager
    $p = $sm.ApplicationPools[$AppPoolName]
    if (-not $p) { $p = $sm.ApplicationPools.Add($AppPoolName); Info "App pool $AppPoolName gemaakt." }
    $p.ManagedRuntimeVersion = ''
    $p.ManagedPipelineMode = 'Integrated'
    $p.StartMode = 'AlwaysRunning'
    $p.ProcessModel.IdleTimeout = [TimeSpan]::Zero
    $p.ProcessModel.MaxProcesses = 1
    $p.Recycling.DisallowOverlappingRotation = $true
    if ($Identity.Kind -eq 'ApplicationPoolIdentity') { $p.ProcessModel.IdentityType = 'ApplicationPoolIdentity' }
    else {
        $p.ProcessModel.IdentityType = 'SpecificUser'
        $p.ProcessModel.UserName = $Identity.Account
        if ($Identity.Kind -eq 'Gmsa') { $p.ProcessModel.Password = '' }
        elseif ($Password) {
            $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($Password)
            try { $p.ProcessModel.Password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) } finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
        }
    }
    $sm.CommitChanges()
    Info 'Instellingen van de app pool: No Managed Code, AlwaysRunning, idleTimeout 0, één proces, geen overlappende recycle.'
}

function Set-IpRestriction([string]$Exe, $Layout, $Ranges) {
    $before = Invoke-AppCommand -Exe $Exe -Arguments @('--show-ip-restriction')
    $before.Lines | ForEach-Object { Info "--show-ip-restriction: $_" }
    if ($before.Code -ne 0 -and $before.Code -ne 2) { Stop-Script "--show-ip-restriction faalde (code $($before.Code)): $($before.Error)" }
    if (-not (Test-DatabaseLine $before $Layout.Database)) { Stop-Script "Het commando gebruikte een andere database dan de site ($(@($before.Lines)[0])); verwacht $($Layout.Database)." }
    if ($before.Code -eq 0) { $script:StepSkipped = T IpAlready; return }
    $r = Invoke-AppCommand -Exe $Exe -Arguments @('--set-ip-restriction', $Ranges.Message)
    $r.Lines | ForEach-Object { Info "--set-ip-restriction: $_" }
    if ($r.Error) { Info $r.Error }
    if ($r.Code -ne 0) { Stop-Script 'De IP-beperking is niet ingesteld. Neem de lokale login niet in gebruik voordat dit is gelukt.' }
    if (-not (Test-DatabaseLine $r $Layout.Database)) { Stop-Script "Het commando gebruikte een andere database dan de site ($(@($r.Lines)[0])); verwacht $($Layout.Database)." }
    $show = Invoke-AppCommand -Exe $Exe -Arguments @('--show-ip-restriction')
    if ($show.Code -ne 0) { Stop-Script 'De app meldt nog steeds geen IP-beperking; de pagina Instellingen zou waarschuwen.' }
    Info 'Gecontroleerd met --show-ip-restriction: de pagina Instellingen toont geen waarschuwing over de IP-beperking.'
}

function New-FirstAdmin([string]$Exe, $Layout, [string]$User) {
    # A password that is too short or not the same twice: ask again, at most three times. The app asks
    # for the password itself (hidden); it never passes through this script or its log.
    $attempt = 0
    while ($true) {
        $attempt++
        $r = Invoke-AppCommand -Exe $Exe -Arguments @('--create-admin', $User) -Interactive
        if ($r.Error) { Info $r.Error }
        $outcome = Get-AdminAttemptOutcome -Code $r.Code -Lines $r.Lines -Attempt $attempt -User $user
        if ($outcome.Action -eq 'Done') { break }
        if ($outcome.Action -eq 'Stop') { Stop-Script $outcome.Message }
        Write-Line "   $($outcome.Message)" 'Yellow'
    }
    if (-not (Test-DatabaseLine $r $Layout.Database)) { Stop-Script "Het commando gebruikte een andere database dan de site ($(@($r.Lines)[0])); verwacht $($Layout.Database). Controleer appsettings.Production.json." }
    Info "Gecontroleerd: de eerste regel van de uitvoer is Database: $($Layout.Database), dezelfde als die van de site."
}

function Set-Site([string]$HostValue, $Layout) {
    $sm = Get-ServerManager
    $site = $sm.Sites[$SiteName]
    $bindingInfo = "*:${Port}:$HostValue"
    if (-not $site) {
        $site = $sm.Sites.Add($SiteName, 'https', $bindingInfo, $Layout.Program)
        $site.Bindings.Clear()
        Info "Site $SiteName gemaakt."
    }
    else { foreach ($b in (Get-Bindings $site)) { $site.Bindings.Remove($b) } }
    [void]$site.Bindings.Add($bindingInfo, $script:Cert.GetCertHash(), 'My', [Microsoft.Web.Administration.SslFlags]::Sni)
    $site.Applications['/'].VirtualDirectories['/'].PhysicalPath = $Layout.Program
    $site.Applications['/'].ApplicationPoolName = $AppPoolName
    $site.Applications['/'].SetAttributeValue('preloadEnabled', $true)
    $sm.CommitChanges()
    Info "Site: https://${HostValue}:$Port (SNI), pad $($Layout.Program), app pool $AppPoolName, preloadEnabled aan, geen http."
}

function Start-SiteAndPool([string]$Pool, [string]$Site) {
    $script:Since = (Get-Date).AddMinutes(-1)
    $sm = Get-ServerManager
    if ("$($sm.ApplicationPools[$Pool].State)" -ne 'Started') { [void]$sm.ApplicationPools[$Pool].Start(); Info "App pool $Pool gestart." }
    if ($sm.Sites[$Site] -and "$($sm.Sites[$Site].State)" -ne 'Started') { [void]$sm.Sites[$Site].Start(); Info "Site $Site gestart." }
}

function Install-DeskSlot {
    $script:Title = T TitleInstall
    Start-Check (T CheckSystem)
    Test-Prerequisites
    Complete-Check
    Start-Check (T CheckPackageName)
    $manifest = Open-Package $Package $ExpectedSha256
    $script:HeaderRows[(T RowVersion)] = Format-ManifestVersion $manifest
    Complete-Check
    Start-Check (T CheckRuntime)
    Test-Runtime $manifest
    Complete-Check

    Start-Check (T CheckValues)
    $ProgramFolderValue = Read-Value 'Programmamap (bijv. D:\DeskSlot\app)' $ProgramFolder
    $layout = Resolve-DeployLayout -ProgramFolder $ProgramFolderValue -DataFolder $DataFolder -LogFolder $LogFolder
    if (-not $layout.Ok) { $layout.Problems | ForEach-Object { Info $_ }; Stop-Script 'De mappen zijn niet bruikbaar.' -Detail $layout.Problems }
    $script:LogFile = Join-Path $layout.Logs ('uitrolscript-{0:yyyyMMdd-HHmmss}.log' -f $script:Started)
    Info "Programmamap $($layout.Program); database $($layout.Database); logs $($layout.Logs)."
    $h = Test-HostName (Read-Value 'Hostnaam (bijv. deskslot.voorbeeld.nl)' $HostName)
    if (-not $h.Ok) { Stop-Script $h.Message }
    $hostValue = $h.Message
    if ($Port -lt 1 -or $Port -gt 65535) { Stop-Script "Poort $Port is ongeldig." }
    $address = "https://$hostValue"
    if ($Port -ne 443) { $address = "${address}:$Port" }
    $script:HeaderRows[(T RowSite)] = "$SiteName ($address)"
    $script:HeaderRows[(T RowProgram)] = $layout.Program
    $identity = Get-PoolIdentityKind (Read-Value 'Identiteit van de app pool (Enter = ApplicationPoolIdentity; of DOMEIN\gmsa$ of DOMEIN\account)' $AppPoolIdentity)
    if ($identity.Kind -eq 'Invalid' -and -not $AppPoolIdentity) { $identity = Get-PoolIdentityKind 'ApplicationPoolIdentity' }
    if ($identity.Kind -eq 'Invalid') { Stop-Script $identity.Message }
    if ($identity.Kind -ne 'ApplicationPoolIdentity' -and -not (Test-AccountExists $identity.Account)) { Stop-Script "Het account $($identity.Account) is niet gevonden in het domein." }
    $account = Get-PoolAccountName $AppPoolName $identity
    Info "Identiteit van de app pool: $account."
    Complete-Check

    Start-Check (T CheckExisting)
    $sm = Get-ServerManager
    foreach ($other in $sm.Sites) {
        if ($other.Name -eq $SiteName) { continue }
        foreach ($b in $other.Bindings) {
            if ($b.Protocol -eq 'https' -and $b.EndPoint -and $b.EndPoint.Port -eq $Port -and $b.Host -ieq $hostValue) {
                Stop-Script "De site $($other.Name) gebruikt al https://${hostValue}:$Port."
            }
        }
    }
    if ($sm.ApplicationPools[$AppPoolName] -and -not $sm.Sites[$SiteName]) { Note "App pool $AppPoolName bestaat al (zonder site); het script neemt hem over." }
    $installed = Get-InstalledManifest $layout.Program
    if ($installed -and $installed.commit -ne $manifest.commit) {
        Stop-Script "In $($layout.Program) staat al versie $(Format-ManifestVersion $installed). Gebruik -Update om bij te werken; de installatie laat bestaande bestanden staan."
    }
    if (-not $installed -and (Test-Path -LiteralPath $layout.Program) -and @(Get-ChildItem -LiteralPath $layout.Program -Force | Where-Object { $_.Name -notin 'data', 'logs' }).Count -gt 0) {
        Stop-Script "De programmamap $($layout.Program) is niet leeg en bevat geen installatie van dit script. Kies een lege of nieuwe map."
    }
    $first = -not $installed
    $settingsFile = Join-Path $layout.Program 'appsettings.Production.json'
    $settingsNeeded = $false
    if (Test-Path -LiteralPath $settingsFile) {
        $current = Get-ProductionDatabasePath (Get-Content $settingsFile -Raw)
        if ($current -and -not ($current -ieq $layout.Database)) { Stop-Script (Get-DeployText SettingsOther $current) }
        if (-not $layout.SeparateData -and $current) { Stop-Script (Get-DeployText SettingsOther $current) }
        if ($layout.SeparateData -and -not $current) { $settingsNeeded = $true }
    }
    elseif ($layout.SeparateData) { $settingsNeeded = $true }
    $exe = Join-Path $layout.Program 'DeskSlot.Web.exe'
    # The IP range is needed only while the database has no restriction; on a rerun the restriction stays as it is
    # (the administrator may have changed it on the page Instellingen since).
    $ipNeeded = $true
    if ((Test-Path -LiteralPath $layout.Database) -and (Test-Path -LiteralPath $exe)) {
        $before = Invoke-AppCommand -Exe $exe -Arguments @('--show-ip-restriction')
        $before.Lines | ForEach-Object { Info "--show-ip-restriction: $_" }
        if ($before.Code -ne 0 -and $before.Code -ne 2) { Stop-Script "--show-ip-restriction faalde (code $($before.Code)): $($before.Error)" }
        if (-not (Test-DatabaseLine $before $layout.Database)) { Stop-Script "Het commando gebruikte een andere database dan de site ($(@($before.Lines)[0])); verwacht $($layout.Database)." }
        if ($before.Code -eq 0) { $ipNeeded = $false; Info 'Er is al een IP-beperking; het script laat die staan (wijzigen kan op de pagina Instellingen).' }
    }
    $ranges = $null
    if ($ipNeeded) {
        $ranges = Test-AdminRanges (Read-Value 'IP-range(s) van het beheernetwerk (bijv. 192.0.2.0/24)' $AdminNetwork)
        if (-not $ranges.Ok) { Stop-Script $ranges.Message }
    }
    $eventNeeded = Test-EventSourceNeeded
    Complete-Check

    Start-Check (T CheckCertificate)
    $script:Cert = Select-Certificate $hostValue
    Complete-Check

    # The other questions before the list: the password of the app pool account and the name of the first administrator
    # (only at a first installation, or when -AdminUser is given). The app asks the administrator's password in the step.
    $password = $null
    $pool = Get-PoolState $AppPoolName
    if ($identity.Kind -eq 'DomainAccount' -and -not ($pool -and $pool.Settings.UserName -ieq $identity.Account)) {
        if (-not (Test-CanAsk)) { Stop-Script "Het wachtwoord van $($identity.Account) kan niet worden gevraagd (geen interactieve sessie)." }
        $password = Read-Host "   Wachtwoord van $($identity.Account) (wordt niet getoond, niet gelogd en niet opgeslagen buiten IIS)" -AsSecureString
    }
    $user = $AdminUser
    if ($user -and -not $first -and (Test-Path -LiteralPath $layout.Database) -and -not $script:Bound.ContainsKey('AdminUser')) {
        # A rerun with AdminUser from a settings file: no new password for an existing account without asking for it.
        Info "Eerste beheerder $user uit het instellingenbestand overgeslagen: de app is al geïnstalleerd (geef -AdminUser op om het wachtwoord opnieuw te zetten)."
        $user = ''
    }
    # A given name is checked only at a first installation: an existing account with such a name keeps working (the app decides).
    if ($user -and -not (Test-Path -LiteralPath $layout.Database)) { $user = Read-AdminUser $user }
    elseif (-not $user -and $first -and -not $SkipFirstAdmin -and -not (Test-Path -LiteralPath $layout.Database) -and (Test-CanAsk)) {
        $user = Read-AdminUser ''
    }
    if (-not $user) { Info 'Eerste beheerder: overgeslagen (later: DeskSlot.Web.exe --create-admin <naam>, als administrator).' }

    # The plan: only what really changes.
    $steps = New-Object System.Collections.Generic.List[object]
    $again = (T OnFailureAgain)
    $missing = @(@($layout.Program, $layout.Data, $layout.Backup, $layout.Keys, $layout.Logs) | Where-Object { -not (Test-Path -LiteralPath $_) })
    if ($missing.Count -gt 0) {
        $steps.Add((New-Step (T StepFolders) { foreach ($d in $missing) { New-Item -ItemType Directory -Path $d -Confirm:$false | Out-Null; Info "Map gemaakt: $d" } } -OnFailure $again))
    }
    if ($first) {
        $steps.Add((New-Step (T StepCopyProgram $manifest.version) { Invoke-Robocopy @($script:TempFolder, $layout.Program, '/E', '/XD', 'data', 'logs') } -OnFailure $again))
    }
    if ($settingsNeeded) {
        $steps.Add((New-Step (T StepSettingsFile) { [System.IO.File]::WriteAllText($settingsFile, (New-ProductionSettings $layout.Database), (New-Object System.Text.UTF8Encoding($false))); Info "appsettings.Production.json met het databasepad $($layout.Database)." } -OnFailure $again))
    }
    if ($eventNeeded) { $steps.Add((New-Step (T StepEventSource) { Register-EventSource (Get-EventSourceName) (Get-EventLogName) } -OnFailure $again)) }
    $now = @{}
    if ($pool) { $now = $pool.Settings }
    $diff = @(Compare-Settings -Current $now -Expected (Get-ExpectedPoolSettings $identity))
    $diff | ForEach-Object { Info $_.Text }
    if (-not $pool) { $steps.Add((New-Step (T StepPoolCreate $AppPoolName) { Set-PoolSettings $identity $password } -OnFailure $again)) }
    elseif ($diff.Count -gt 0 -or $password) { $steps.Add((New-Step (T StepPoolFix $AppPoolName) { Set-PoolSettings $identity $password } -OnFailure $again)) }
    $rights = @(Get-ExpectedFolderRights $layout $account)
    $rightsTodo = @($rights | Where-Object { @(Get-FolderRightsProblems $_).Count -gt 0 })
    if ($rightsTodo.Count -gt 0) {
        $steps.Add((New-Step (T StepRights $account) { $script:RightsRoots = @($layout.Program, $layout.Data, $layout.Logs); foreach ($e in $rightsTodo) { Set-FolderRights $e } } -OnFailure $again))
    }
    if ($ipNeeded) { $steps.Add((New-Step (T StepIp $ranges.Message) { Set-IpRestriction $exe $layout $ranges } -OnFailure $again)) }
    if ($user) { $steps.Add((New-Step (T StepAdmin $user) { New-FirstAdmin $exe $layout $user } -Interactive -OnFailure @(T OnFailureAdmin $user))) }
    if (-not $script:Cert -and $CreateTestCertificate) {
        $steps.Add((New-Step (T StepTestCert $hostValue) {
            $script:Cert = New-SelfSignedCertificate -DnsName $hostValue -CertStoreLocation 'Cert:\LocalMachine\My' -FriendlyName $script:TestCertificateName -NotAfter (Get-Date).AddDays(90) -KeyExportPolicy NonExportable -Confirm:$false
            Info "Testcertificaat: $($script:Cert.Thumbprint)"
        } -OnFailure $again))
    }
    $siteState = Get-SiteState $SiteName
    if (-not $siteState) { $steps.Add((New-Step (T StepSiteCreate $address) { Set-Site $hostValue $layout } -OnFailure $again)) }
    else {
        $thumb = ''
        if ($script:Cert) { $thumb = $script:Cert.Thumbprint }
        $problems = @(Test-SiteBindings -Bindings $siteState.Bindings -HostName $hostValue -Port $Port -Thumbprint $thumb)
        if (-not ($siteState.PhysicalPath -ieq $layout.Program)) { $problems += "fysiek pad $($siteState.PhysicalPath)" }
        if ($siteState.AppPool -ne $AppPoolName) { $problems += "app pool $($siteState.AppPool)" }
        if (-not $siteState.Preload) { $problems += 'preloadEnabled uit' }
        $problems | ForEach-Object { Info $_ }
        if ($problems.Count -gt 0) { $steps.Add((New-Step (T StepSiteFix $address) { Set-Site $hostValue $layout } -OnFailure $again)) }
    }
    $running = $pool -and $pool.State -eq 'Started' -and $siteState -and $siteState.State -eq 'Started'
    if ($steps.Count -gt 0 -or -not $running) {
        $steps.Add((New-Step (T StepStart) { Start-SiteAndPool $AppPoolName $SiteName; Wait-AppHealthy $hostValue $Port } -OnFailure $again))
        $steps.Add((New-Step (T StepVerify) { Invoke-VerifyStep $SiteName } -ReadOnly -OnFailure @(T OnFailureVerify)))
    }
    $after = @()
    if ($first) { $after += (T RecycleTodo) }
    return (Invoke-Run $steps.ToArray() (T ResultOkVersion $manifest.version) $after)
}

# ------------------------------------------------------------------ Update

function Write-RollbackToLog($Layout, [string]$Pool, [string]$BackupPath) {
    Info 'Terug naar de vorige versie (PowerShell als administrator), als de nieuwe versie niet goed start:'
    Info "   1. & `"$inetsrv\appcmd.exe`" stop apppool /apppool.name:`"$Pool`""
    Info "   2. robocopy `"$($Layout.Previous)`" `"$($Layout.Program)`" /E /XD data logs"
    Info "   3. Alleen als de nieuwe versie de database heeft bijgewerkt (er staat dan een app-before-migration-… van vandaag in $($Layout.Backup)):"
    Info "      Copy-Item `"$BackupPath`" `"$($Layout.Database)`" -Force   (wat sinds de update is ingevoerd, gaat dan verloren)"
    Info "   4. & `"$inetsrv\appcmd.exe`" start apppool /apppool.name:`"$Pool`""
    Info "   5. Controleer opnieuw: .\Install-DeskSlot.ps1 -Verify -SiteName `"$SiteName`""
}

function Update-DeskSlot {
    $script:Title = T TitleUpdate
    Start-Check (T CheckSystem)
    Test-Prerequisites
    Complete-Check
    Start-Check (T CheckPackageName)
    $manifest = Open-Package $Package $ExpectedSha256
    $script:HeaderRows[(T RowCurrent)] = '(onbekend)'
    $script:HeaderRows[(T RowNew)] = Format-ManifestVersion $manifest
    Complete-Check
    Start-Check (T CheckRuntime)
    Test-Runtime $manifest
    Complete-Check

    Start-Check (T CheckExisting)
    $layout = Get-InstalledLayout $SiteName
    $script:LogFile = Join-Path $layout.Logs ('uitrolscript-update-{0:yyyyMMdd-HHmmss}.log' -f $script:Started)
    $state = Get-SiteState $SiteName
    $pool = $state.AppPool
    $script:HeaderRows[(T RowSite)] = "$SiteName ($(Get-SiteAddress $state))"
    if (-not (Test-Path -LiteralPath (Join-Path $layout.Program 'DeskSlot.Web.dll'))) { Stop-Script "In $($layout.Program) staat geen installatie." }
    $installed = Get-InstalledManifest $layout.Program
    $script:HeaderRows[(T RowCurrent)] = Format-ManifestVersion $installed
    Info "Van versie $(Format-ManifestVersion $installed) naar $(Format-ManifestVersion $manifest). Programmamap $($layout.Program); database $($layout.Database)."
    $hostName = ''; $port = 443
    $https = @($state.Bindings | Where-Object { $_.Protocol -eq 'https' })
    if ($https.Count -gt 0) { $parts = $https[0].Information.Split(':'); $port = [int]$parts[1]; $hostName = $parts[2] }
    $changed = @(Get-ChangedPackageFiles -Source $script:TempFolder -Target $layout.Program)
    foreach ($l in (Get-ChangedFilesLogLines $changed)) { Info $l }
    if ($changed.Count -eq 0) { Note (T UpdateSame (Format-ManifestVersion $installed)) }
    $eventNeeded = Test-EventSourceNeeded
    $poolState = Get-PoolState $pool
    $started = $poolState -and $poolState.State -eq 'Started'
    Complete-Check

    $backupPath = Join-Path $layout.Backup (Get-UpdateBackupName)
    $before = @(T OnFailureUpdateBefore)
    $afterReplace = @(T OnFailureUpdateAfter $layout.Previous)
    $steps = New-Object System.Collections.Generic.List[object]
    if ($changed.Count -gt 0) {
        $steps.Add((New-Step (T StepPoolStop) {
            $sm = Get-ServerManager
            if ("$($sm.ApplicationPools[$pool].State)" -ne 'Stopped') { [void]$sm.ApplicationPools[$pool].Stop() }
            Wait-PoolStopped $pool
            Info 'Gestopt; er draait geen werkproces meer.'
        } -OnFailure $before))
        $copyTitle = T StepCopyBoth
        if (-not (Test-Path -LiteralPath $layout.Database)) { $copyTitle = T StepCopyProgramOnly }
        $steps.Add((New-Step $copyTitle {
            Invoke-Robocopy @($layout.Program, $layout.Previous, '/MIR', '/XD', (Join-Path $layout.Program 'data'), (Join-Path $layout.Program 'logs'))
            Info "Kopie van de programmamap: $($layout.Previous)"
            if (Test-Path -LiteralPath $layout.Database) {
                Copy-Item -LiteralPath $layout.Database -Destination $backupPath -Confirm:$false
                foreach ($suffix in '-wal', '-shm') {
                    if (Test-Path -LiteralPath ($layout.Database + $suffix)) { Copy-Item -LiteralPath ($layout.Database + $suffix) -Destination ($backupPath + $suffix) -Confirm:$false }
                }
                Info "Kopie van de database: $backupPath"
            }
        } -OnFailure $before))
        $steps.Add((New-Step (T StepReplace) {
            Write-RollbackToLog $layout $pool $backupPath
            Invoke-Robocopy @($script:TempFolder, $layout.Program, '/E', '/XD', 'data', 'logs', '/XF', 'appsettings.Production.json')
            Info "Versie $(Format-ManifestVersion $manifest) staat in $($layout.Program)."
        } -OnFailure $afterReplace))
    }
    $eventFailure = $afterReplace
    if ($changed.Count -eq 0) { $eventFailure = @(T OnFailureAgain) }
    if ($eventNeeded) { $steps.Add((New-Step (T StepEventSource) { Register-EventSource (Get-EventSourceName) (Get-EventLogName) } -OnFailure $eventFailure)) }
    if ($steps.Count -gt 0 -or -not $started) {
        $steps.Add((New-Step (T StepPoolStart) { Start-SiteAndPool $pool $SiteName; Wait-AppHealthy $hostName $port } -OnFailure $afterReplace))
        $steps.Add((New-Step (T StepVerify) { Invoke-VerifyStep $SiteName } -ReadOnly -OnFailure $afterReplace))
    }
    if ($changed.Count -gt 0) {
        $steps.Add((New-Step (T StepCleanPrevious) {
            if (Test-Path -LiteralPath $layout.Previous) { Remove-Item -LiteralPath $layout.Previous -Recurse -Force -Confirm:$false; Info "Verwijderd: $($layout.Previous)" }
            Info "De app maakte bij een databasewijziging zelf ook een kopie in $($layout.Backup) (app-before-migration-…)."
        } -Optional))
    }
    return (Invoke-Run $steps.ToArray() (T ResultOkVersion $manifest.version) @(T VerifyHint))
}

# ------------------------------------------------------------------ Remove

function Remove-DeskSlot {
    $script:Title = T TitleRemove
    Start-Check (T CheckSystem)
    if (-not (Test-IsAdministrator)) { Stop-Script 'Start PowerShell als administrator.' }
    if ($PSVersionTable.PSEdition -ne 'Desktop') { Stop-Script 'Start dit script met Windows PowerShell 5.1 (powershell.exe).' }
    Complete-Check
    Start-Check (T CheckExisting)
    $state = Get-SiteState $SiteName
    $layout = $null
    $pool = $AppPoolName
    $testCert = $null
    if ($state) {
        $layout = Get-InstalledLayout $SiteName
        $script:LogFile = Join-Path $layout.Logs ('uitrolscript-remove-{0:yyyyMMdd-HHmmss}.log' -f $script:Started)
        $script:HeaderRows[(T RowVersion)] = Format-ManifestVersion (Get-InstalledManifest $layout.Program)
        $script:HeaderRows[(T RowSite)] = "$SiteName ($(Get-SiteAddress $state))"
        $pool = $state.AppPool
        foreach ($b in $state.Bindings) {
            if ($b.CertificateHash) {
                $c = Get-Item "Cert:\LocalMachine\My\$($b.CertificateHash)" -ErrorAction SilentlyContinue
                if ($c -and $c.FriendlyName -eq $script:TestCertificateName) { $testCert = $c }
            }
        }
    }
    else { $script:HeaderRows[(T RowSite)] = $SiteName; Note "De site $SiteName bestaat niet (meer)." }
    $sm = Get-ServerManager
    $removePool = $false
    if ($sm.ApplicationPools[$pool]) {
        $users = @($sm.Sites | Where-Object { $_.Name -ne $SiteName -and @($_.Applications | Where-Object { $_.ApplicationPoolName -eq $pool }).Count -gt 0 })
        if ($users.Count -gt 0) { Note "De app pool $pool wordt ook gebruikt door $(@($users | ForEach-Object { $_.Name }) -join ', ') en blijft staan." }
        else { $removePool = $true }
    }
    else { Info "De app pool $pool bestaat niet (meer)." }
    Complete-Check

    $steps = New-Object System.Collections.Generic.List[object]
    if ($state) {
        $steps.Add((New-Step (T StepSiteRemove) {
            $sm = Get-ServerManager
            $site = $sm.Sites[$SiteName]
            foreach ($b in (Get-Bindings $site)) { $site.Bindings.Remove($b) }
            $sm.CommitChanges()
            $sm = Get-ServerManager
            $sm.Sites.Remove($sm.Sites[$SiteName])
            $sm.CommitChanges()
        }))
    }
    if ($removePool) { $steps.Add((New-Step (T StepPoolRemove $pool) { $sm = Get-ServerManager; $sm.ApplicationPools.Remove($sm.ApplicationPools[$pool]); $sm.CommitChanges() })) }
    if ($testCert) { $steps.Add((New-Step (T StepTestCertRemove) { Remove-Item -LiteralPath $testCert.PSPath -Confirm:$false } -Optional)) }
    if ($RemoveProgramFiles -and $layout) {
        $steps.Add((New-Step (T StepProgramRemove) {
            if (-not (Test-CanAsk)) { $script:StepSkipped = T SecondNotAsked; return }
            if (-not (Read-YesNo (T SecondConfirm $layout.Program, $layout.Previous))) { $script:StepSkipped = T SecondDeclined; return }
            $keep = @($layout.Data, $layout.Logs)
            foreach ($item in Get-ChildItem -LiteralPath $layout.Program -Force) {
                $protected = $false
                foreach ($k in $keep) { if (Test-IsSameOrInside $k $item.FullName) { $protected = $true } }
                if (-not $protected) { Remove-Item -LiteralPath $item.FullName -Recurse -Force -Confirm:$false }
            }
            if (Test-Path -LiteralPath $layout.Previous) { Remove-Item -LiteralPath $layout.Previous -Recurse -Force -Confirm:$false }
            Info 'Programmabestanden verwijderd.'
        } -Interactive))
    }
    $after = @()
    if ($layout) { $after += (T RemoveKept $layout.Data, $layout.Logs) }
    Info "De gebeurtenisbron $(Get-EventSourceName) in het logboek Toepassing blijft staan, zodat oude meldingen leesbaar blijven. Verwijderen is een bewuste stap met de hand: Remove-EventLog -Source $(Get-EventSourceName) (PowerShell als administrator)."
    Info 'De rechten van de oude app-poolidentiteit staan er nog op; ze werken niet meer zonder de app pool.'
    return (Invoke-Run $steps.ToArray() (T ResultOk) $after)
}

# The values of a settings file (-SettingsFile): only for what is not given on the command line.
function Use-SettingsFile([string]$Path) {
    $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path)
    $r = Read-DeploySettings -Path $full
    if (-not $r.Ok) { Stop-Script $r.Message }
    $used = @()
    foreach ($key in @($r.Values.Keys)) {
        if ($script:Bound.ContainsKey($key)) { continue }
        Set-Variable -Name $key -Value $r.Values[$key] -Scope Script
        $used += $key
    }
    # The app pool takes the name of the site, unless it was given itself.
    if (-not $script:Bound.ContainsKey('AppPoolName') -and -not $r.Values.ContainsKey('AppPoolName')) { Set-Variable -Name AppPoolName -Value $script:SiteName -Scope Script }
    if ($used.Count -gt 0) { $script:SettingsRow = T SettingsUsed $full, ($used -join ', ') }
    else { $script:SettingsRow = T SettingsNoneUsed $full }
    Info "Uit het instellingenbestand: $($script:SettingsRow)"
}

function Show-Failure {
    # A stop before or outside the steps (a check, a question, a wrong combination of switches): nothing has changed.
    Show-Intro
    if (-not $script:FailureShown) {
        Write-Screen ''
        foreach ($l in @($script:Failure)) { Write-Line "  $l" }
        $script:FailureShown = $true
    }
    if (@($script:ResultLines).Count -eq 0) { $script:ResultLines = @(T ResultFailedBefore); $script:ResultWithLog = $true }
}

function Write-Result {
    # The end: one line "Resultaat: ...", the log file where needed, and a hint; then the log is written.
    $target = Get-LogTarget
    Write-Screen ''
    foreach ($l in @($script:ResultLines)) {
        $color = ''
        if ($l -like 'Resultaat: geslaagd*') { $color = 'Green' } elseif ($l -like 'Resultaat: mislukt*' -or $l -like 'Resultaat: gestopt*') { $color = 'Red' }
        Write-Line $l $color
    }
    if ($script:ResultWithLog) { Write-Line "  $target" }
    foreach ($l in @($script:AfterLines)) { Write-Line $l }
    if ($script:LogFile -and $target -ne $script:LogFile -and -not $script:WhatIfMode) { Write-Line (T LogElsewhere $target) }
    Save-Log $target
}

# ------------------------------------------------------------------ main

function Invoke-Main {
    # The whole run: one mode, a failure outside the steps, cleaning up and the result. Returns the exit code.
    # @() also around the filtered result: with no or one switch Where-Object gives $null or one object, and .Count on
    # that fails under Set-StrictMode in Windows PowerShell 5.1 (the first real run).
    $modes = @(@($Verify, $Update, $Remove, $CheckPackage) | Where-Object { $_ })
    $exit = 1
    try {
        if ($modes.Count -gt 1) { Stop-Script 'Kies één van -Verify, -Update, -Remove of -CheckPackage.' }
        if ($RemoveProgramFiles -and -not $Remove) { Stop-Script '-RemoveProgramFiles hoort bij -Remove.' }
        if ($Yes -and $script:ConfirmEach) { Stop-Script (T YesAndConfirm) }
        Write-Log ("DeskSlot-uitrolscript, {0:yyyy-MM-dd HH:mm}, door {1} op {2}" -f $script:Started, [Security.Principal.WindowsIdentity]::GetCurrent().Name, $env:COMPUTERNAME)
        Write-Log ("Aanroep: {0}" -f (@($script:Bound.Keys | Sort-Object) -join ', '))
        if ($SettingsFile) { Use-SettingsFile $SettingsFile }
        if ($Verify) { $exit = Invoke-VerifyMode }
        elseif ($CheckPackage) { $exit = Test-PackageOnly }
        elseif ($Update) { $exit = Update-DeskSlot }
        elseif ($Remove) { $exit = Remove-DeskSlot }
        else { $exit = Install-DeskSlot }
    }
    catch [System.OperationCanceledException] { $exit = $script:FailCode; Show-Failure }
    catch {
        Write-UnexpectedError $_
        $script:Failure = @(T Unexpected $_.Exception.Message)
        if ($script:CurrentCheck) { Close-Check -Failed }
        Show-Failure
        $exit = 1
    }
    finally {
        if ($script:TempFolder -and (Test-Path -LiteralPath $script:TempFolder)) { Remove-Item -LiteralPath $script:TempFolder -Recurse -Force -ErrorAction SilentlyContinue -WhatIf:$false -Confirm:$false }
        Write-Result
    }
    return $exit
}

exit (Invoke-Main)
