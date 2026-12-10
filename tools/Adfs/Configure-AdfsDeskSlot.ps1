#Requires -Version 5.1
<#
.SYNOPSIS
    Richt ADFS in voor DeskSlot (INSTRUCTIES-ADFS, sectie 10), of schrijft daarvoor een leesbaar script.

.DESCRIPTION
    Voor de beheerder van ADFS. Draai het op de ADFS-server (ook Server Core), als ADFS-beheerder, in Windows
    PowerShell 5.1; of in een sessie ernaartoe (Enter-PSSession -ComputerName <adfs-server>). Twee keuzes (-Modus):
      Uitvoeren   de configuratie aanmaken: claimbeschrijvingen (optioneel), Application Group, servertoepassing met
                  redirect-URI's en clientgeheim, Web API met toegangsbeleid en claimregels, toestemming met de scopes.
      Genereren   alleen een leesbaar .ps1-bestand schrijven met dezelfde stappen en commando's, met uitleg per stap,
                  om zelf te lezen, aan te passen en te draaien of te plakken. Met -Kort een kort bestand met alleen de
                  wijzigende opdrachten.
    Beide gebruiken dezelfde stappenlijst (DeskSlot.Adfs.psm1). Bestaande onderdelen blijven altijd staan: wat er
    al is, wordt gemeld; afwijkingen worden getoond, niet gewijzigd; alleen ontbrekende redirect-URI's worden
    toegevoegd. Het clientgeheim verschijnt eenmalig op het scherm en komt nooit in een bestand of log.
    Afsluitcode: 0 gelukt, 1 gestopt (invoer, controle vooraf of fout).

.PARAMETER Modus             Uitvoeren of Genereren. Zonder: het script vraagt het.
.PARAMETER UitvoerBestand    Bij Genereren: het .ps1-bestand (standaard adfs-deskslot-<client-ID>.ps1 in de huidige map,
                             met -Kort adfs-deskslot-<client-ID>-kort.ps1).
.PARAMETER Kort              Alleen met -Modus Genereren: een kort bestand voor een ADFS-beheerder die het zelf leest en goedkeurt,
                             met alleen de wijzigende opdrachten (in de volgorde van Uitvoeren op een lege ADFS), de waarden
                             bovenaan, een korte uitleg per onderdeel en een opruimblok onderaan. Zonder controles, -WhatIf of
                             vragen: wat al bestaat, wordt niet gecontroleerd.
.PARAMETER HostNaam          De hostnaam van de applicatie, zonder https:// en zonder pad, bijvoorbeeld deskslot.example.nl.
.PARAMETER ClientId          Client Identifier, ook de identifier van de Web API; uniek in ADFS (standaard deskslot-web).
.PARAMETER GroepId           Identifier van de Application Group (standaard <client-ID>-groep).
.PARAMETER GroepNaam, ServerNaam, ApiNaam   Namen in ADFS; standaard afgeleid van het client-ID, bijvoorbeeld
                             "DeskSlot webapplicatie (<client-ID>)", omdat ADFS een unieke naam per client eist (MSIS7605).
                             Alleen een zelf opgegeven naam die afwijkt van ADFS wordt als afwijking gemeld.
.PARAMETER Namespace         Namespace van de eigen claimtypen, zonder slash aan het eind; standaard afgeleid van de hostnaam
                             (deskslot.example.nl -> http://schemas.example.nl/claims). Vrije keuze, wordt nooit opgevraagd.
.PARAMETER Autoriteit        Alleen om door te geven; standaard afgeleid van ADFS (https://<federatieservice>/adfs).
.PARAMETER Scopes            Standaard openid, profile, email en allatclaims.
.PARAMETER Beleid            Toegangsbeleid (standaard Permit everyone).
.PARAMETER ExtraRedirectUri  Extra redirect-URI's (bijvoorbeeld van een ontwikkel-pc), naast https://<hostnaam>/signin-oidc en https://<hostnaam>/.
.PARAMETER GeenClaimBeschrijvingen  De claimbeschrijvingen overslaan (ze zijn optioneel).
.PARAMETER RegelsToevoegen   Bij een bestaande Web API ontbrekende claimregels achter de bestaande zetten, na een back-up naast het script.
.PARAMETER NieuwGeheim       Een nieuw clientgeheim voor een bestaande servertoepassing (het oude werkt daarna niet meer).
.PARAMETER Verwijderen       De eigen groep en de ongebruikte claimbeschrijvingen van dit script verwijderen (met Uitvoeren of Genereren).
.PARAMETER Controleren       Alleen lezen: tonen wat er al is en wat er zou gebeuren, met de tabel van INSTRUCTIES-ADFS 10.6.
.PARAMETER JaOpAlles         Niet per wijziging vragen. Een nieuw geheim vraagt dan nog steeds bevestiging, tenzij ook -NieuwGeheim is gegeven.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\Configure-AdfsDeskSlot.ps1 -Controleren -HostNaam deskslot.example.nl
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\Configure-AdfsDeskSlot.ps1 -Modus Genereren -HostNaam deskslot.example.nl -UitvoerBestand .\adfs-deskslot.ps1
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\Configure-AdfsDeskSlot.ps1 -Modus Genereren -Kort -HostNaam deskslot.example.nl
.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\Configure-AdfsDeskSlot.ps1 -Modus Uitvoeren -HostNaam deskslot.example.nl -WhatIf
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [ValidateSet('Uitvoeren', 'Genereren')][string]$Modus,
    [string]$UitvoerBestand,
    [string]$HostNaam,
    [string]$ClientId,
    [string]$GroepNaam,
    [string]$GroepId,
    [string]$ServerNaam,
    [string]$ApiNaam,
    [string]$Namespace,
    [string]$Autoriteit,
    [string[]]$Scopes,
    [string]$Beleid,
    [string[]]$ExtraRedirectUri,
    [switch]$GeenClaimBeschrijvingen,
    [switch]$RegelsToevoegen,
    [switch]$NieuwGeheim,
    [switch]$Verwijderen,
    [switch]$Controleren,
    [switch]$JaOpAlles,
    [switch]$Kort
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version 2.0
# -WhatIf may only stop changes: in Windows PowerShell 5.1 $WhatIfPreference also stops reading commands. Keep it in an
# own flag and switch the preference off; Confirm-Change honours the flag.
$script:WhatIfMode = [bool]$WhatIfPreference
$WhatIfPreference = $false
Import-Module (Join-Path $PSScriptRoot 'DeskSlot.Adfs.psm1') -Force

$script:Started = Get-Date
$script:AdfsLog = New-Object System.Collections.ArrayList
$script:AllConfirmed = [bool]$JaOpAlles
$script:ExplicitConfirmed = [bool]($JaOpAlles -and $NieuwGeheim)
$script:backupMap = $PSScriptRoot
$logFile = Join-Path $env:TEMP ('deskslot-adfs-{0:yyyyMMdd-HHmmss}.log' -f $script:Started)
$script:AdfsLogFile = $logFile
$script:InSteps = $false

function Read-Value([string]$Prompt, [string]$Current, [string]$Default) {
    if ($Current) { return $Current }
    if (-not [Environment]::UserInteractive) {
        if ($Default) { return $Default }
        throw "Waarde ontbreekt en er kan niet worden gevraagd: $Prompt"
    }
    $label = $Prompt
    if ($Default) { $label = "$Prompt [Enter = $Default]" }
    $answer = "$(Read-Host "   $label")".Trim()
    if (-not $answer) { return $Default }
    return $answer
}

$exit = 1
try {
    $d = Get-AdfsDefaults
    if ($Kort -and ($Modus -ne 'Genereren' -or $Controleren)) { throw '-Kort kan alleen met -Modus Genereren: het schrijft een kort bestand en voert zelf niets uit. Er is niets gewijzigd.' }
    if ($Kort -and $Verwijderen) { throw '-Kort kan niet met -Verwijderen: het korte bestand heeft onderaan al een opruimblok. Er is niets gewijzigd.' }
    if ($Controleren) { $script:WhatIfMode = $true }
    elseif (-not $Modus) {
        $m = Read-Value 'Kies: 1 = Uitvoeren (ADFS nu inrichten), 2 = Genereren (alleen een .ps1 schrijven)' '' ''
        if ($m -match '^(1|u)') { $Modus = 'Uitvoeren' } elseif ($m -match '^(2|g)') { $Modus = 'Genereren' } else { throw "Geen geldige keuze: $m" }
    }
    $hostValue = Read-Value 'Hostnaam van de applicatie (zonder https://, bijvoorbeeld deskslot.example.nl)' $HostNaam ''
    $cid = $(if ($ClientId) { $ClientId } else { $d.ClientId })
    $n = Get-AdfsDefaultNames -ClientId $cid
    $invoer = [ordered]@{
        HostNaam = $hostValue
        ClientId = $cid
        GroepNaam = $(if ($GroepNaam) { $GroepNaam } else { $n.GroepNaam })
        GroepId = $(if ($GroepId) { $GroepId } else { $n.GroepId })
        ServerNaam = $(if ($ServerNaam) { $ServerNaam } else { $n.ServerNaam })
        ApiNaam = $(if ($ApiNaam) { $ApiNaam } else { $n.ApiNaam })
        GroepNaamGekozen = [bool]$GroepNaam
        ServerNaamGekozen = [bool]$ServerNaam
        ApiNaamGekozen = [bool]$ApiNaam
        Namespace = ''
        Autoriteit = "$Autoriteit"
        Scopes = $(if ($Scopes) { @($Scopes) } else { @($d.Scopes) })
        Beleid = $(if ($Beleid) { $Beleid } else { $d.Beleid })
        ExtraRedirectUri = @($ExtraRedirectUri | Where-Object { $_ })
        ClaimBeschrijvingen = -not $GeenClaimBeschrijvingen
        RegelsToevoegen = [bool]$RegelsToevoegen
        NieuwGeheim = [bool]$NieuwGeheim
    }
    $invoer.Namespace = Read-Value 'Namespace van de claimtypen (een eigen, unieke naam; wordt nooit opgevraagd)' $Namespace (Get-DefaultNamespace $hostValue)
    $problems = @(Test-AdfsInput $invoer)
    if ($problems.Count -gt 0) {
        foreach ($p in $problems) { Write-Host "   $p" -ForegroundColor Red }
        throw 'De invoer klopt niet; er is niets gewijzigd.'
    }

    if ($Modus -eq 'Genereren') {
        # The generated file never runs the optional, changing blocks by default.
        $invoer.RegelsToevoegen = $false
        $invoer.NieuwGeheim = $false
        $steps = @(Get-AdfsSteps -Invoer $invoer -Remove:$Verwijderen)
        if ($Kort) { $text = New-AdfsShortScriptText -Invoer $invoer }
        else {
            $by = [Security.Principal.WindowsIdentity]::GetCurrent().Name
            $text = New-AdfsScriptText -Steps $steps -Invoer $invoer -By $by -Remove:$Verwijderen
        }
        if (-not $UitvoerBestand) {
            $name = "adfs-deskslot-$($invoer.ClientId).ps1"
            if ($Verwijderen) { $name = "adfs-deskslot-$($invoer.ClientId)-verwijderen.ps1" }
            if ($Kort) { $name = "adfs-deskslot-$($invoer.ClientId)-kort.ps1" }
            $UitvoerBestand = Join-Path (Get-Location).ProviderPath $name
        }
        $target = [System.IO.Path]::GetFullPath($UitvoerBestand)
        if ($script:WhatIfMode) { Write-Host "   (WhatIf) zou het bestand schrijven: $target" }
        else {
            [System.IO.File]::WriteAllText($target, $text, (New-Object System.Text.UTF8Encoding($true)))
            $errors = $null
            [void][System.Management.Automation.Language.Parser]::ParseFile($target, [ref]$null, [ref]$errors)
            if (@($errors).Count -gt 0) { throw "Het geschreven bestand is geen geldig PowerShell-script: $(@($errors)[0].Message)" }
            if ($Kort) { Write-Host "   Geschreven: $target (korte versie, zonder controles). Lees het door; het voert niets uit tot je het zelf draait." }
            else { Write-Host "   Geschreven: $target ($($steps.Count) stappen). Lees het door; het voert niets uit tot je het zelf draait." }
        }
        $exit = 0
    }
    else {
        $steps = @(Get-AdfsSteps -Invoer $invoer -Remove:$Verwijderen)
        $label = 'Uitvoeren'
        if ($Controleren) { $label = 'Controleren (alleen lezen)' } elseif ($script:WhatIfMode) { $label = 'Uitvoeren met -WhatIf (alleen tonen)' }
        if ($Verwijderen) { $label = "$label - verwijderen van de eigen groep" }
        Write-Host "DeskSlot en ADFS: $label, client-ID $($invoer.ClientId), groep $($invoer.GroepId)"
        . ([scriptblock]::Create((Get-AdfsHelperCode)))
        $script:InSteps = $true
        foreach ($s in $steps) {
            Start-AdfsStep "Stap $($s.Number): $($s.Title)"
            . ([scriptblock]::Create($s.Code))
        }
        $script:InSteps = $false
        if ($Controleren -and -not $Verwijderen) { Show-Status }
        Show-Summary
        $exit = 0
    }
}
catch {
    # During the steps: in plain language, with what is done and what not (Show-Failure, shared with the generated file).
    if ($script:InSteps) { Show-Failure $_ }
    else {
        Write-Host "   $($_.Exception.Message)" -ForegroundColor Red
        if ($_.InvocationInfo -and $_.ScriptStackTrace) { [void]$script:AdfsLog.Add("Fout: $($_.Exception.Message) | $($_.ScriptStackTrace)") }
    }
    Write-Host '   Het script is gestopt.' -ForegroundColor Red
    $exit = 1
}
finally {
    if ($script:AdfsLog.Count -gt 0) {
        try { [System.IO.File]::WriteAllLines($logFile, [string[]]@($script:AdfsLog), (New-Object System.Text.UTF8Encoding($true))); Write-Host "   Logbestand: $logFile" } catch { }
    }
}
exit $exit
