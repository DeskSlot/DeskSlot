# DeskSlot.Deploy: the pure logic of the deployment scripts, without IIS, files or network,
# so it can be tested on the development PC (tools/Deploy/tests/Deploy.Tests.ps1, run by dotnet test).
# Used by Publish-DeskSlot.ps1 (development PC) and Install-DeskSlot.ps1 (server).
# Windows PowerShell 5.1 compatible: no ternary, no ??, no .NET Core-only APIs.
# All texts for the administrator are Dutch and live in $script:Texts.

Set-StrictMode -Version 2.0

$script:Texts = @{
    SettingsMissing     = 'Het instellingenbestand {0} bestaat niet. Controleer de naam en de map (het pad mag relatief zijn ten opzichte van de huidige map).'
    SettingsInvalid     = 'Het instellingenbestand {0} is geen geldig .psd1-bestand: {1} Gebruik de vorm van het voorbeeld: @{{ HostName = ''...'' }}, met elke waarde tussen enkele aanhalingstekens.'
    SettingsUnknownKey  = 'Het instellingenbestand {0} bevat de onbekende naam {1}. Toegestaan zijn: {2}. Een wachtwoord hoort nooit in dit bestand; het script vraagt dat zelf.'
    SettingsBadPort     = 'Het instellingenbestand {0}: Port moet een getal tussen 1 en 65535 zijn, niet {1}.'
    OsNotWindows        = 'Dit script draait alleen op Windows.'
    OsDomainController  = 'Dit is een domeincontroller. Installeer de applicatie op een gewone server, niet op een domeincontroller.'
    OsServerTooOld      = 'Windows Server build {0} is te oud. Gebruik Windows Server 2022 (build 20348) of 2025 (build 26100).'
    OsClientRefused     = 'Dit is geen Windows Server (build {0}). Alleen voor een proef op een eigen pc: gebruik -AllowClientWindows.'
    OsClientOk          = 'Windows-clientversie (build {0}), toegestaan met -AllowClientWindows; alleen voor een proef.'
    OsServerOk          = 'Windows Server, build {0}.'
    RuntimeMissing      = 'De ASP.NET Core Hosting Bundle 10.0 ontbreekt: {0} 10.0.x is niet gevonden (dotnet --list-runtimes). Installeer de Hosting Bundle ná IIS (TECHNISCHE-NASLAG 8.2).'
    RuntimeTooOld       = '{0} {1} is ouder dan de versie waarmee de app is getest ({2}). Installeer eerst de ASP.NET Core Hosting Bundle {2} of nieuwer (het offline installatiebestand dotnet-hosting-{2}-win.exe) en start het script daarna opnieuw; er is nog niets gewijzigd.'
    RuntimeOk           = 'Microsoft.AspNetCore.App {0} en Microsoft.NETCore.App {1} (getest met {2}).'
    HostEmpty           = 'Geef een hostnaam op, bijvoorbeeld deskslot.voorbeeld.nl.'
    HostIsIp            = 'Gebruik een hostnaam, geen IP-adres (het certificaat en SSO horen bij een naam).'
    HostNoDot           = 'Gebruik de volledige hostnaam met domein (met een punt), bijvoorbeeld deskslot.voorbeeld.nl.'
    HostInvalid         = 'De hostnaam "{0}" is ongeldig (alleen letters, cijfers, koppeltekens en punten; elk deel 1 tot 63 tekens).'
    CertNoKey           = 'het certificaat heeft geen privésleutel op deze server'
    CertExpired         = 'het certificaat is verlopen op {0}'
    CertNotYet          = 'het certificaat is pas geldig vanaf {0}'
    CertNoServerAuth    = 'het certificaat is niet bedoeld voor serververificatie (Server Authentication)'
    CertWrongName       = 'het certificaat hoort niet bij {0} (namen: {1})'
    CertExpiresSoon     = 'let op: het certificaat verloopt over {0} dagen ({1})'
    IdentityEmpty       = 'Geef de identiteit van de app pool op: ApplicationPoolIdentity, DOMEIN\account of DOMEIN\gmsa$.'
    IdentityForbidden   = '"{0}" is niet toegestaan als identiteit van de app pool: gebruik de standaardidentiteit, een eigen serviceaccount of een gMSA, nooit een systeem- of beheeraccount.'
    IdentityInvalid     = '"{0}" is geen geldige identiteit. Gebruik ApplicationPoolIdentity, DOMEIN\account of DOMEIN\gmsa$.'
    PathEmpty           = 'De {0} is niet opgegeven.'
    PathNotLocal        = 'De {0} moet een volledig pad op een lokale schijf zijn (bijv. D:\DeskSlot\app), geen netwerkpad: "{1}".'
    PathIsRoot          = 'De {0} mag niet de hoofdmap van een schijf zijn: "{1}".'
    PathSystem          = 'De {0} mag niet in een systeemmap of gebruikersprofiel staan: "{1}".'
    PathBadChars        = 'De {0} bevat tekens die niet in een pad mogen: "{1}".'
    DataSameAsProgram   = 'De datamap mag niet gelijk zijn aan de programmamap.'
    DataAboveProgram    = 'De programmamap mag niet in de datamap staan (de datamap krijgt strengere rechten).'
    RangesEmpty         = 'Geef de IP-range van het beheernetwerk op, bijvoorbeeld 192.0.2.0/24.'
    RangesUnrestricted  = '{0} heft de beperking op. De lokale login wordt nooit in gebruik genomen zonder IP-beperking: geef de range van het beheernetwerk op.'
    RangesInvalid       = '"{0}" is geen IP-adres of CIDR-range (bijvoorbeeld 192.0.2.0/24 of 2001:db8::/32).'
    AclInherited        = '{0}: neemt nog rechten over van de bovenliggende map ({1})'
    AclUnexpected       = '{0}: account {1} hoort hier geen rechten te hebben ({2})'
    AclMissing          = '{0}: {1} moet {2} hebben'
    AclWrongRights      = '{0}: {1} heeft {2} in plaats van {3}'
    AclDeny             = '{0}: er staat een weigerregel voor {1}'
    AclChildExplicit    = '{0}: eigen rechten op {1} (moet alleen overnemen van de map)'
    ShaMissing          = 'Geen controlesom voor {0} gevonden in {1}.'
    ShaMismatch         = 'De controlesom van {0} klopt niet: verwacht {1}, gevonden {2}. Het bestand is beschadigd of niet het bestand dat is gepubliceerd. Er is niets gewijzigd.'
    ManifestMissing     = 'Het pakket bevat geen manifest.json; dit is geen pakket van Publish-DeskSlot.ps1.'
    ManifestField       = 'Het manifest mist het veld {0}.'
    ManifestProduct     = 'Het manifest hoort bij een ander product ({0}).'
    PackageMissing      = 'In het pakket ontbreekt {0}.'
    PackageForbidden    = 'Het pakket bevat {0}; dat hoort er niet in (gegevens of instellingen van een omgeving).'
    PackageTestFile     = 'Het pakket bevat {0}; dat hoort er niet in (testbestanden of testgegevens).'
    PackageSecret       = 'Het pakket bevat in {0} iets dat op een geheim lijkt ({1}); dat hoort er nooit in.'
    PackageUnsafeName   = 'Het pakket bevat een onveilige bestandsnaam: "{0}" (met .. als mapnaam, een stationsletter of een pad vanaf de hoofdmap). Zo''n bestand kan buiten de doelmap terechtkomen; het pakket wordt niet uitgepakt.'
    VersionMissing      = 'Directory.Build.props heeft niet precies één <Version>; de versie van de app staat alleen daar.'
    VersionInvalid      = 'De versie "{0}" in Directory.Build.props is geen MAJOR.MINOR.PATCH (bijvoorbeeld 0.1.0: drie getallen, zonder v, voorloopnullen of achtervoegsel).'
    PoolSetting         = 'App pool: {0} is {1}, moet {2} zijn'
    SiteSetting         = 'Site: {0} is {1}, moet {2} zijn'
    SettingsOther       = 'appsettings.Production.json bestaat al met een ander databasepad ({0}). Controleer het bestand; het script verandert het pad niet zelf.'
    OfflineFound        = 'Externe verwijzing in {0}: {1}'
    PackageNotInZip     = 'niet in het zip-bestand'
    PackageNotExtracted = 'staat in het zip-bestand, maar niet in de uitgepakte map'
    RightsEmpty         = 'Rechtenopdracht geweigerd: er is geen pad opgegeven.'
    RightsWildcard      = 'Rechtenopdracht geweigerd: het pad "{0}" bevat een jokerteken.'
    RightsNotLocal      = 'Rechtenopdracht geweigerd: "{0}" is geen volledig pad op een lokale schijf.'
    RightsRoot          = 'Rechtenopdracht geweigerd: "{0}" is de hoofdmap van een schijf.'
    RightsMissing       = 'Rechtenopdracht geweigerd: de map "{0}" bestaat niet (icacls zou dan met /t de hele schijf doorzoeken).'
    RightsOutside       = 'Rechtenopdracht geweigerd: "{0}" valt buiten de mappen van deze installatie ({1}).'
    HealthOk            = '{0} antwoordt 200 met "ok"'
    HeadersOk           = 'alle {0} beveiligingskoppen met de juiste waarde (ook de afgedwongen CSP), geen Server of X-Powered-By'
    HeadersNoAnswer     = 'geen antwoord om de koppen te controleren (zie Https)'
    HeadersMissing      = '{0} ontbreekt'
    HeadersOtherValue   = '{0} heeft een andere waarde ({1})'
    HeadersReportOnly   = 'de CSP staat in report-only (Content-Security-Policy-Report-Only): de browser houdt niets tegen'
    HeadersPresent      = 'de kop {0} hoort er niet te zijn (web.config van de app verwijdert hem; is de web.config vervangen?)'
    HealthFault         = '{0} antwoordt {1} met "{2}": de database of de datamap is niet beschikbaar (Windows-logboek, bron DeskSlot, gebeurtenis 1003)'
    HealthNoAnswer      = '{0} antwoordt niet (curl {1}); zie ook de controle Https'
    EventSourceOk       = 'de bron {0} bestaat in het logboek {1}'
    EventSourceMissing  = 'de bron {0} bestaat niet; draai -Update (of de installatie) om hem aan te maken'
    EventSourceOtherLog = 'de bron {0} hoort bij het logboek {1}, niet bij {2}; het script verandert dat niet zelf'
    StatusOk            = 'OK'
    StatusFailed        = 'MISLUKT'
    StatusWarning       = 'LET OP'
    StatusSkipped       = 'OVERGESLAGEN'
    VerifyAllOk         = 'Resultaat: geslaagd ({0} van {0}).'
    VerifyOkWithWarn    = 'Resultaat: geslaagd ({0} van {1} OK, {2} keer LET OP).'
    VerifyFailed        = 'Resultaat: mislukt ({0} keer MISLUKT van de {1} controles).'
    VerifyFailedWarn    = 'Resultaat: mislukt ({0} keer MISLUKT en {1} keer LET OP van de {2} controles).'
    DirBrowseOff        = 'staat uit voor de site, en de rol Web-Dir-Browsing is niet geïnstalleerd'
    DirBrowseFeature    = 'staat uit voor de site, maar de rol Web-Dir-Browsing is geïnstalleerd; de app heeft die niet nodig: Uninstall-WindowsFeature Web-Dir-Browsing, en herstart daarna de server (Windows vraagt een herstart om het verwijderen af te maken)'
    DirBrowseOn         = 'staat AAN voor de site: iedereen kan de lijst met bestanden zien. Zet het uit in IIS-beheer (Directory Browsing, Disable) en verwijder de rol: Uninstall-WindowsFeature Web-Dir-Browsing (daarna de server herstarten)'
    DirBrowseUnknown    = 'de instelling kon niet worden gelezen; kijk in IIS-beheer bij de site, Directory Browsing'
    RuntimeNewer        = '{0} is nieuwer dan de geteste versie {1}; dat is goed.'
    PlanHeading         = 'Dit gaat er gebeuren:'
    ChecksHeading       = 'Controles vooraf:'
    NothingToDo         = 'Er is niets te wijzigen.'
    ConfirmQuestion     = 'Doorgaan? (J/N): '
    StepQuestion        = '{0}. Doorgaan? (J/N): '
    NotConfirmed        = 'Niet bevestigd. Er is niets gewijzigd.'
    CannotAsk           = 'Er kan niet om een bevestiging worden gevraagd (geen interactieve sessie). Gebruik -Yes om zonder vraag te draaien, of -WhatIf om alleen te kijken. Er is niets gewijzigd.'
    YesAndConfirm       = 'Kies -Yes (geen vragen) of -Confirm (een vraag per stap), niet allebei.'
    ResultOk            = 'Resultaat: geslaagd.'
    ResultOkWarnPrefix  = 'Resultaat: geslaagd ({0} keer LET OP)'
    ChangedFiles        = 'Bestanden die anders zijn dan in de programmamap: {0}'
    ResultOkVersion     = 'Resultaat: geslaagd. DeskSlot draait nu versie {0}.'
    ResultPackageOk     = 'Resultaat: geslaagd. Het pakket is in orde.'
    ResultNothing       = 'Resultaat: niets gewijzigd.'
    ResultWhatIf        = 'Resultaat: niets gewijzigd (WhatIf).'
    ResultFailedStep    = 'Resultaat: mislukt bij stap {0}. De details staan in het logbestand:'
    ResultFailedBefore  = 'Resultaat: mislukt; er is niets gewijzigd. De details staan in het logbestand:'
    ResultStoppedFirst  = 'Resultaat: gestopt bij stap 1 (niet bevestigd); er is niets gewijzigd.'
    ResultStopped       = 'Resultaat: gestopt bij stap {0} (niet bevestigd); stap 1 tot en met {1} zijn uitgevoerd. De details staan in het logbestand:'
    RecycleTodo         = 'Nog doen met de hand: de recycle-proef (handleiding installatie, kopje 7. Controleren, stap 2).'
    VerifyHint          = 'Het overzicht van alle controles: .\Install-DeskSlot.ps1 -Verify'
    LogElsewhere        = 'Het logbestand staat in {0} (de logmap bestond niet).'
    Unexpected          = 'Onverwachte fout: {0}'
    TitleInstall        = 'DeskSlot installeren'
    TitleUpdate         = 'DeskSlot bijwerken'
    TitleVerify         = 'DeskSlot controleren'
    TitleRemove         = 'DeskSlot verwijderen'
    TitleCheckPackage   = 'DeskSlot: pakket controleren'
    RowVersion          = 'Versie'
    RowCurrent          = 'Huidige versie'
    RowNew              = 'Nieuwe versie'
    RowSite             = 'Site'
    RowProgram          = 'Programmamap'
    RowPackage          = 'Pakket'
    RowSettings         = 'Instellingen'
    RowLog              = 'Logbestand'
    SettingsUsed        = '{0} (gebruikt: {1})'
    SettingsNoneUsed    = '{0} (alle waarden staan al op de opdrachtregel)'
    CheckSystem         = 'Windows, PowerShell en IIS'
    CheckPackageName    = 'Pakket en controlesom'
    CheckRuntime        = 'Hosting Bundle'
    CheckValues         = 'Mappen, hostnaam en identiteit'
    CheckExisting       = 'Bestaande installatie'
    CheckCertificate    = 'Certificaat'
    PackageComplete     = '{0} bestanden, alle verwachte bestanden gevonden; de lijst staat in het logbestand.'
    NoDotnetHere        = 'dotnet.exe niet gevonden op deze computer (niet nodig voor deze controle).'
    NotHealthyYet       = '{0} antwoordt nog niet met "ok"; zie de controle hierna.'
    VerifyStepFailed    = '{0} van de {1} controles zijn mislukt:'
    IpAlready           = 'Er is al een IP-beperking; die blijft staan (wijzigen kan op de pagina Instellingen).'
    UpdateSame          = 'Versie {0} staat er al: alle bestanden zijn gelijk aan het pakket.'
    OnFailureAgain      = 'Los de oorzaak op en draai dezelfde opdracht opnieuw; het script slaat over wat al goed staat.'
    OnFailureAdmin      = 'Maak de beheerder later als administrator met DeskSlot.Web.exe --create-admin {0}, of draai het script opnieuw met -AdminUser {0}.'
    OnFailureVerify     = 'Het overzicht van alle controles: .\Install-DeskSlot.ps1 -Verify (handleiding installatie, kopje 7. Controleren).'
    OnFailureUpdateBefore = 'Er is nog niets vervangen. Start de app pool zo nodig weer in IIS-beheer, of draai -Update opnieuw.'
    OnFailureUpdateAfter  = 'Teruggaan naar de vorige versie (de kopie staat in {0}): handleiding installatie, kopje Zo update je later; de opdrachten staan ook in het logbestand.'
    StepFolders         = 'Mappen maken'
    StepCopyProgram     = 'Programmabestanden van versie {0} kopiëren'
    StepSettingsFile    = 'appsettings.Production.json schrijven met het databasepad'
    StepEventSource     = 'Gebeurtenisbron DeskSlot aanmaken'
    StepPoolCreate      = 'App pool {0} maken'
    StepPoolFix         = 'Instellingen van app pool {0} rechtzetten'
    StepRights          = 'Strenge rechten instellen (alleen {0}, Administrators en SYSTEM)'
    StepIp              = 'IP-beperking voor lokaal inloggen instellen op {0}'
    StepAdmin           = 'Eerste beheerder {0} aanmaken (de app vraagt het wachtwoord)'
    StepTestCert        = 'Testcertificaat voor {0} maken (90 dagen, alleen voor een testomgeving)'
    StepSiteCreate      = 'Site maken: {0} (alleen https)'
    StepSiteFix         = 'Site rechtzetten: {0} (alleen https)'
    StepStart           = 'App pool en site starten en wachten op de app'
    StepVerify          = 'Controleren met de controles van -Verify'
    StepPoolStop        = 'App pool stoppen'
    StepCopyBoth        = 'Kopie maken van programma en database'
    StepCopyProgramOnly = 'Kopie maken van het programma (er is nog geen database)'
    StepReplace         = 'Programma vervangen (data, keys en backup blijven staan)'
    StepPoolStart       = 'App pool starten en wachten op de app'
    StepCleanPrevious   = 'De kopie van de vorige versie opruimen'
    StepSiteRemove      = 'Site verwijderen uit IIS (met de https-binding)'
    StepPoolRemove      = 'App pool {0} verwijderen'
    StepTestCertRemove  = 'Het testcertificaat van dit script verwijderen'
    StepProgramRemove   = 'Programmabestanden verwijderen (met een tweede bevestiging)'
    SecondConfirm       = 'Tweede bevestiging: de programmabestanden in {0} en {1} verwijderen? De mappen data en logs blijven staan. (J/N): '
    SecondDeclined      = 'Niet bevestigd; de programmabestanden blijven staan.'
    SecondNotAsked      = 'De tweede bevestiging kan niet worden gevraagd (geen interactieve sessie); de programmabestanden blijven staan.'
    RemoveKept          = 'Blijven staan (het script verwijdert nooit gegevens): {0} (database, backup, keys), {1} en de gebeurtenisbron DeskSlot.'
    PackageDidYouMean   = 'Het pakket {0} bestaat niet. Bedoelde je {1}?'
    AdminRetry          = 'Het wachtwoord is niet geaccepteerd: {0} Probeer het opnieuw (poging {1} van {2}).'
    AdminGaveUp         = 'De beheerder is niet aangemaakt: het wachtwoord is {0} keer niet geaccepteerd ({1}). Draai het script opnieuw, of later als administrator: DeskSlot.Web.exe --create-admin {2}'
    AdminFailed         = 'De beheerder is niet aangemaakt (zie de melding hierboven).'
    AdminNameRetry      = '{0} Probeer het opnieuw (poging {1} van {2}).'
    AdminNameGaveUp     = 'De naam van de eerste beheerder is {0} keer niet geaccepteerd. Draai het script opnieuw, of maak de beheerder later als administrator: DeskSlot.Web.exe --create-admin <naam>'
    AdminNameGiven      = '{0} (-AdminUser {1})'
}

# The messages of the app (--create-admin) about a password that is not accepted: then the script asks again.
# The same texts as PasswordHasher.CheckPolicy and CommandLine.PasswordsDifferText;
# the C# test Deploy_module_knows_the_password_messages_of_the_app keeps them equal.
$script:AdminPasswordProblems = @(
    'De wachtwoorden zijn niet gelijk.',
    'Het wachtwoord moet minimaal 14 tekens hebben.',
    'Het wachtwoord mag de gebruikersnaam niet bevatten.',
    'Het wachtwoord is te eenvoudig.'
)
$script:MaxAdminAttempts = 3

# The message of the app (--create-admin) about the name of a new account with a colon or brackets: the script refuses the same names with the same text before the list. The C# test
# Deploy_module_knows_the_name_message_of_the_app keeps it equal to CommandLine.NameRefusedText.
$script:AdminNameRefused = 'Een gebruikersnaam mag geen dubbele punt of haakjes bevatten (: ( of )). Kies een andere naam.'

function Test-AdminName {
    # The refusal for the name of the first administrator, or $null (the same rule as CommandLine.CheckNewAccountName).
    param([string]$Name)
    if ($Name -match '[:()]') { return $script:AdminNameRefused }
    return $null
}

function Get-MaxAdminAttempts { return $script:MaxAdminAttempts }

function Get-DeployText {
    param([Parameter(Mandatory)][string]$Key, [object[]]$Arguments = @())
    $text = $script:Texts[$Key]
    if ($null -eq $text) { throw "Unknown text key $Key" }
    if ($Arguments.Count -eq 0) { return $text }
    return ($text -f $Arguments)
}

function Get-AdminAttemptOutcome {
    # After one run of --create-admin: Done (exit code 0), Retry (the password was not accepted and attempts are left;
    # the app asks again, the password never passes through the script) or Stop, with the Dutch message.
    param([int]$Code, [string[]]$Lines = @(), [int]$Attempt, [string]$User, [int]$MaxAttempts = $script:MaxAdminAttempts)
    if ($Code -eq 0) { return [pscustomobject]@{ Action = 'Done'; Message = '' } }
    $reason = @(@($Lines) | Where-Object { $script:AdminPasswordProblems -contains $_.Trim() } | ForEach-Object { $_.Trim() } | Select-Object -Last 1)
    if ($reason.Count -eq 0) { return [pscustomobject]@{ Action = 'Stop'; Message = (Get-DeployText AdminFailed) } }
    if ($Attempt -ge $MaxAttempts) {
        return [pscustomobject]@{ Action = 'Stop'; Message = (Get-DeployText AdminGaveUp @($MaxAttempts, $reason[0].TrimEnd('.'), $User)) }
    }
    [pscustomobject]@{ Action = 'Retry'; Message = (Get-DeployText AdminRetry @($reason[0], ($Attempt + 1), $MaxAttempts)) }
}

function Get-PackageSuggestion {
    # -Package without .zip: the path does not exist, but the same path with .zip does. Returns the
    # path with .zip as the user typed it, or $null.
    param([string]$Typed, [string]$FullPath)
    if (-not $Typed -or [System.IO.File]::Exists($FullPath)) { return $null }
    if ($FullPath.EndsWith('.zip', [System.StringComparison]::OrdinalIgnoreCase)) { return $null }
    if (-not [System.IO.File]::Exists($FullPath + '.zip')) { return $null }
    return ($Typed + '.zip')
}

# ---------------------------------------------------------------- the settings file

# The values of Install-DeskSlot.ps1 that may come from a settings file (-SettingsFile): the same names as the
# parameters. Never a password or secret: those the script and the app ask for themselves, hidden.
$script:SettingsKeys = @('Package', 'ExpectedSha256', 'ProgramFolder', 'DataFolder', 'LogFolder', 'SiteName', 'AppPoolName', 'HostName',
    'Port', 'CertificateThumbprint', 'AppPoolIdentity', 'AdminNetwork', 'AdminUser')

function Get-SettingsKeys { return @($script:SettingsKeys) }

function Read-DeploySettings {
    # Reads a .psd1 settings file (data only: Import-PowerShellDataFile runs no code). Returns Ok, Message and Values
    # (only the keys with a value; an empty value counts as not given). Unknown keys, a wrong port or an invalid file
    # give a Dutch message and no values.
    param([Parameter(Mandatory)][string]$Path)
    $result = [pscustomobject]@{ Ok = $false; Message = ''; Values = @{} }
    if (-not [System.IO.File]::Exists($Path)) { $result.Message = Get-DeployText SettingsMissing $Path; return $result }
    try { $data = Import-PowerShellDataFile -LiteralPath $Path -ErrorAction Stop }
    catch { $result.Message = Get-DeployText SettingsInvalid @($Path, $_.Exception.Message); return $result }
    if ($data -isnot [hashtable]) { $result.Message = Get-DeployText SettingsInvalid @($Path, ''); return $result }
    $values = @{}
    foreach ($key in @($data.Keys)) {
        $known = @($script:SettingsKeys | Where-Object { $_ -ieq $key })
        if ($known.Count -eq 0) { $result.Message = Get-DeployText SettingsUnknownKey @($Path, $key, ($script:SettingsKeys -join ', ')); return $result }
        $value = "$($data[$key])".Trim()
        if ($value.Length -eq 0) { continue }
        if ($known[0] -eq 'Port') {
            $n = 0
            if (-not [int]::TryParse($value, [ref]$n) -or $n -lt 1 -or $n -gt 65535) { $result.Message = Get-DeployText SettingsBadPort @($Path, $value); return $result }
            $values['Port'] = $n
        }
        else { $values[$known[0]] = $value }
    }
    $result.Ok = $true
    $result.Values = $values
    return $result
}

function New-CheckResult {
    param([bool]$Ok, [string]$Message)
    [pscustomobject]@{ Ok = $Ok; Message = $Message }
}

# ---------------------------------------------------------------- operating system

function Test-SupportedOs {
    # ProductType from Win32_OperatingSystem: 1 workstation, 2 domain controller, 3 server.
    param([int]$ProductType, [int]$Build, [switch]$AllowClient)
    if ($ProductType -eq 2) { return New-CheckResult $false (Get-DeployText OsDomainController) }
    if ($ProductType -eq 3) {
        if ($Build -lt 20348) { return New-CheckResult $false (Get-DeployText OsServerTooOld $Build) }
        return New-CheckResult $true (Get-DeployText OsServerOk $Build)
    }
    if ($AllowClient) { return New-CheckResult $true (Get-DeployText OsClientOk $Build) }
    return New-CheckResult $false (Get-DeployText OsClientRefused $Build)
}

# ---------------------------------------------------------------- runtime (Hosting Bundle)

function ConvertTo-PlainVersion {
    # "10.0.12" -> [version]; "10.0.0-rc.2.25502.107" -> 10.0.0 (a preview counts as its base version)
    param([string]$Text)
    $m = [regex]::Match($Text, '^\d+\.\d+\.\d+')
    if (-not $m.Success) { return $null }
    return [version]$m.Value
}

function Get-HighestRuntime {
    # Highest version of a framework with major.minor 10.0 in the output of dotnet --list-runtimes.
    param([string[]]$ListRuntimes, [string]$Framework, [int]$Major = 10)
    $best = $null
    foreach ($line in $ListRuntimes) {
        $m = [regex]::Match($line, '^' + [regex]::Escape($Framework) + '\s+(\S+)')
        if (-not $m.Success) { continue }
        $v = ConvertTo-PlainVersion $m.Groups[1].Value
        if ($null -eq $v -or $v.Major -ne $Major -or $v.Minor -ne 0) { continue }
        if ($null -eq $best -or $v -gt $best) { $best = $v }
    }
    return $best
}

function Test-HostingRuntime {
    param([string[]]$ListRuntimes, [string]$Minimum)
    $min = ConvertTo-PlainVersion $Minimum
    $asp = Get-HighestRuntime $ListRuntimes 'Microsoft.AspNetCore.App'
    $core = Get-HighestRuntime $ListRuntimes 'Microsoft.NETCore.App'
    if ($null -eq $asp) { return New-CheckResult $false (Get-DeployText RuntimeMissing 'Microsoft.AspNetCore.App') }
    if ($null -eq $core) { return New-CheckResult $false (Get-DeployText RuntimeMissing 'Microsoft.NETCore.App') }
    if ($asp -lt $min) { return New-CheckResult $false (Get-DeployText RuntimeTooOld 'Microsoft.AspNetCore.App', $asp, $min) }
    if ($core -lt $min) { return New-CheckResult $false (Get-DeployText RuntimeTooOld 'Microsoft.NETCore.App', $core, $min) }
    return New-CheckResult $true (Get-DeployText RuntimeOk $asp, $core, $min)
}

# ---------------------------------------------------------------- host name and certificate

function Test-HostName {
    param([string]$HostName)
    $h = "$HostName".Trim().TrimEnd('.').ToLowerInvariant()
    if ($h.Length -eq 0) { return New-CheckResult $false (Get-DeployText HostEmpty) }
    $ip = $null
    if ([System.Net.IPAddress]::TryParse($h.Trim('[', ']'), [ref]$ip)) { return New-CheckResult $false (Get-DeployText HostIsIp) }
    if ($h -notmatch '\.') { return New-CheckResult $false (Get-DeployText HostNoDot) }
    if ($h.Length -gt 253) { return New-CheckResult $false (Get-DeployText HostInvalid $HostName) }
    foreach ($label in $h.Split('.')) {
        if ($label -notmatch '^[a-z0-9]([a-z0-9-]{0,61}[a-z0-9])?$') { return New-CheckResult $false (Get-DeployText HostInvalid $HostName) }
    }
    if ($h.Split('.')[-1] -match '^\d+$') { return New-CheckResult $false (Get-DeployText HostIsIp) }
    return New-CheckResult $true $h
}

function Test-HostMatchesName {
    # A certificate name matches the host exactly or as a wildcard for one label (*.voorbeeld.nl).
    param([string]$HostName, [string]$Name)
    $h = $HostName.ToLowerInvariant().TrimEnd('.')
    $n = $Name.ToLowerInvariant().TrimEnd('.')
    if ($n -eq $h) { return $true }
    if ($n.StartsWith('*.')) {
        $rest = $n.Substring(2)
        $dot = $h.IndexOf('.')
        return ($dot -gt 0 -and $h.Substring($dot + 1) -eq $rest)
    }
    return $false
}

function Test-CertificateChoice {
    # Certificate as plain values (Subject, DnsNames, NotBefore, NotAfter, HasPrivateKey, Ekus), so it is testable.
    # Returns the problems (Dutch); an expiry within 30 days is a warning, not a problem.
    param([Parameter(Mandatory)]$Certificate, [Parameter(Mandatory)][string]$HostName, [datetime]$Now = (Get-Date))
    $problems = New-Object System.Collections.Generic.List[string]
    $warnings = New-Object System.Collections.Generic.List[string]
    if (-not $Certificate.HasPrivateKey) { $problems.Add((Get-DeployText CertNoKey)) }
    if ($Certificate.NotAfter -lt $Now) { $problems.Add((Get-DeployText CertExpired $Certificate.NotAfter.ToString('yyyy-MM-dd'))) }
    elseif (($Certificate.NotAfter - $Now).TotalDays -lt 30) {
        $warnings.Add((Get-DeployText CertExpiresSoon ([int]($Certificate.NotAfter - $Now).TotalDays), $Certificate.NotAfter.ToString('yyyy-MM-dd')))
    }
    if ($Certificate.NotBefore -gt $Now) { $problems.Add((Get-DeployText CertNotYet $Certificate.NotBefore.ToString('yyyy-MM-dd'))) }
    $ekus = @($Certificate.Ekus)
    if ($ekus.Count -gt 0 -and -not ($ekus -contains '1.3.6.1.5.5.7.3.1')) { $problems.Add((Get-DeployText CertNoServerAuth)) }
    $names = @($Certificate.DnsNames | Where-Object { $_ })
    $match = $false
    foreach ($n in $names) { if (Test-HostMatchesName $HostName $n) { $match = $true } }
    if (-not $match) {
        $shown = '(geen)'
        if ($names.Count -gt 0) { $shown = $names -join ', ' }
        $problems.Add((Get-DeployText CertWrongName $HostName, $shown))
    }
    [pscustomobject]@{ Problems = @($problems); Warnings = @($warnings) }
}

# ---------------------------------------------------------------- app pool identity

function Get-PoolIdentityKind {
    # Returns @{ Kind = ApplicationPoolIdentity | Gmsa | DomainAccount | Invalid; Account; Message }
    param([string]$Identity)
    $i = "$Identity".Trim()
    if ($i.Length -eq 0) { return [pscustomobject]@{ Kind = 'Invalid'; Account = ''; Message = (Get-DeployText IdentityEmpty) } }
    if ($i -ieq 'ApplicationPoolIdentity') { return [pscustomobject]@{ Kind = 'ApplicationPoolIdentity'; Account = ''; Message = '' } }
    $forbidden = @('LocalSystem', 'LocalService', 'NetworkService', 'NT AUTHORITY\SYSTEM', 'NT AUTHORITY\LOCAL SERVICE',
        'NT AUTHORITY\NETWORK SERVICE', 'SYSTEM')
    if ($forbidden -contains $i -or $i -match '\\(administrator|admin|krbtgt)$') {
        return [pscustomobject]@{ Kind = 'Invalid'; Account = $i; Message = (Get-DeployText IdentityForbidden $i) }
    }
    if ($i -notmatch '^[^\\/:*?"<>|\s][^\\/:*?"<>|]*\\[^\\/:*?"<>|@\[\]]+$') {
        return [pscustomobject]@{ Kind = 'Invalid'; Account = $i; Message = (Get-DeployText IdentityInvalid $i) }
    }
    if ($i.EndsWith('$')) { return [pscustomobject]@{ Kind = 'Gmsa'; Account = $i; Message = '' } }
    return [pscustomobject]@{ Kind = 'DomainAccount'; Account = $i; Message = '' }
}

function Get-PoolAccountName {
    # The account that gets the folder rights: IIS AppPool\<pool> for the default identity, otherwise the account itself.
    param([string]$PoolName, $IdentityKind)
    if ($IdentityKind.Kind -eq 'ApplicationPoolIdentity') { return "IIS AppPool\$PoolName" }
    return $IdentityKind.Account
}

# ---------------------------------------------------------------- folders

function Test-FolderPath {
    param([string]$Path, [string]$What, [string]$WindowsFolder = $env:windir)
    $p = "$Path".Trim()
    if ($p.Length -eq 0) { return New-CheckResult $false (Get-DeployText PathEmpty $What) }
    if ($p.IndexOfAny([char[]]'*?"<>|') -ge 0) { return New-CheckResult $false (Get-DeployText PathBadChars $What, $p) }
    if ($p -notmatch '^[A-Za-z]:\\') { return New-CheckResult $false (Get-DeployText PathNotLocal $What, $p) }
    if ($p.Substring(2).Contains(':')) { return New-CheckResult $false (Get-DeployText PathBadChars $What, $p) }
    $full = [System.IO.Path]::GetFullPath($p).TrimEnd('\')
    if ($full.Length -le 2) { return New-CheckResult $false (Get-DeployText PathIsRoot $What, $p) }
    $blocked = @($WindowsFolder, [System.IO.Path]::Combine($full.Substring(0, 2) + '\', 'Users')) | Where-Object { $_ }
    foreach ($b in $blocked) {
        $bb = $b.TrimEnd('\')
        if ($full -ieq $bb -or $full.StartsWith($bb + '\', [System.StringComparison]::OrdinalIgnoreCase)) {
            return New-CheckResult $false (Get-DeployText PathSystem $What, $p)
        }
    }
    return New-CheckResult $true $full
}

function Test-IsSameOrInside {
    param([string]$Inner, [string]$Outer)
    $i = $Inner.TrimEnd('\'); $o = $Outer.TrimEnd('\')
    return ($i -ieq $o -or $i.StartsWith($o + '\', [System.StringComparison]::OrdinalIgnoreCase))
}

function Resolve-DeployLayout {
    # The folders of an installation. Without a separate data folder the database lives in <program>\data (the app's
    # default); backup and keys always sit next to the database; logs default to <program>\logs (the stdout path of
    # the web.config from dotnet publish).
    param([string]$ProgramFolder, [string]$DataFolder, [string]$LogFolder)
    $problems = New-Object System.Collections.Generic.List[string]
    $program = Test-FolderPath $ProgramFolder 'programmamap'
    if (-not $program.Ok) { return [pscustomobject]@{ Ok = $false; Problems = @($program.Message) } }
    $p = $program.Message
    $separate = -not [string]::IsNullOrWhiteSpace($DataFolder)
    $d = [System.IO.Path]::Combine($p, 'data')
    if ($separate) {
        $data = Test-FolderPath $DataFolder 'datamap'
        if (-not $data.Ok) { $problems.Add($data.Message) }
        else {
            $d = $data.Message
            if ($d -ieq $p) { $problems.Add((Get-DeployText DataSameAsProgram)) }
            elseif (Test-IsSameOrInside $p $d) { $problems.Add((Get-DeployText DataAboveProgram)) }
        }
    }
    $l = [System.IO.Path]::Combine($p, 'logs')
    if (-not [string]::IsNullOrWhiteSpace($LogFolder)) {
        $log = Test-FolderPath $LogFolder 'logmap'
        if ($log.Ok) { $l = $log.Message } else { $problems.Add($log.Message) }
    }
    [pscustomobject]@{
        Ok = ($problems.Count -eq 0); Problems = @($problems)
        Program = $p; Data = $d; Backup = [System.IO.Path]::Combine($d, 'backup'); Keys = [System.IO.Path]::Combine($d, 'keys'); Logs = $l
        Database = [System.IO.Path]::Combine($d, 'app.db'); SeparateData = $separate
        Previous = ($p + '-vorige')
    }
}

function New-ProductionSettings {
    # appsettings.Production.json with only the absolute database path (TECHNISCHE-NASLAG 8.1a).
    param([string]$DatabasePath)
    $o = [ordered]@{ ConnectionStrings = [ordered]@{ Default = "Data Source=$DatabasePath" } }
    return ($o | ConvertTo-Json -Depth 3)
}

function Get-ProductionDatabasePath {
    # The database path in an existing appsettings.Production.json, or $null.
    param([string]$Json)
    try { $o = $Json | ConvertFrom-Json } catch { return $null }
    if ($null -eq $o -or -not ($o.PSObject.Properties.Name -contains 'ConnectionStrings')) { return $null }
    $cs = $o.ConnectionStrings
    if ($null -eq $cs -or -not ($cs.PSObject.Properties.Name -contains 'Default')) { return $null }
    $m = [regex]::Match([string]$cs.Default, '(?i)Data Source\s*=\s*([^;]+)')
    if (-not $m.Success) { return $null }
    return $m.Groups[1].Value.Trim()
}

function Get-UpdateBackupName {
    # Copy of the database before an update, next to the copies the app makes before a migration
    # (app-before-migration-yyyyMMdd-HHmmss.db; ONDERHOUD-EN-BEVEILIGING 4).
    param([datetime]$Now = (Get-Date))
    return ('app-before-update-{0}.db' -f $Now.ToString('yyyyMMdd-HHmmss'))
}

# ---------------------------------------------------------------- IP ranges of the admin network

function Split-AdminRanges {
    param([string]$Text)
    return @("$Text".Split([char[]]@(',', ';', ' '), [System.StringSplitOptions]::RemoveEmptyEntries) | ForEach-Object { $_.Trim() } | Where-Object { $_ })
}

function Test-AdminRanges {
    # A first check before anything changes (the app checks again with the rules of the Settings tab).
    param([string]$Text)
    $ranges = @(Split-AdminRanges $Text)
    if ($ranges.Count -eq 0) { return New-CheckResult $false (Get-DeployText RangesEmpty) }
    foreach ($r in $ranges) {
        if ($r -eq '0.0.0.0' -or $r -eq '0.0.0.0/0' -or $r -eq '::/0') { return New-CheckResult $false (Get-DeployText RangesUnrestricted $r) }
        $parts = $r.Split('/')
        $ip = $null
        $ok = $parts.Count -le 2 -and [System.Net.IPAddress]::TryParse($parts[0], [ref]$ip)
        if ($ok -and -not $parts[0].Contains(':')) { $ok = $parts[0] -match '^(\d{1,3}\.){3}\d{1,3}$' }
        if ($ok -and $parts.Count -eq 2) {
            $max = 32
            if ($parts[0].Contains(':')) { $max = 128 }
            $ok = $parts[1] -match '^\d{1,3}$' -and [int]$parts[1] -le $max
        }
        if (-not $ok) { return New-CheckResult $false (Get-DeployText RangesInvalid $r) }
    }
    return New-CheckResult $true ($ranges -join ',')
}

# ---------------------------------------------------------------- folder rights (icacls)

function Get-ExpectedRights {
    # The rights model (TECHNISCHE-NASLAG 8.6, TO 6.5): no inheritance; Administrators and SYSTEM full control;
    # the pool account read and execute on the program folder and modify on data and logs; nobody else (no Users,
    # no personal accounts). The security of the keys in data\keys rests entirely on this.
    # Names: the local names of Administrators and SYSTEM (they differ per Windows language), resolved by the caller.
    param([Parameter(Mandatory)]$Layout, [Parameter(Mandatory)][string]$PoolAccount,
        [string]$AdministratorsName = 'BUILTIN\Administrators', [string]$SystemName = 'NT AUTHORITY\SYSTEM')
    $base = @(
        [pscustomobject]@{ Account = $AdministratorsName; Sid = 'S-1-5-32-544'; Rights = 'F' },
        [pscustomobject]@{ Account = $SystemName; Sid = 'S-1-5-18'; Rights = 'F' }
    )
    $folders = @(
        [pscustomobject]@{ Path = $Layout.Program; Role = 'programmamap'; PoolRights = 'RX'; CheckChildren = $false },
        [pscustomobject]@{ Path = $Layout.Data; Role = 'datamap'; PoolRights = 'M'; CheckChildren = $true },
        [pscustomobject]@{ Path = $Layout.Logs; Role = 'logmap'; PoolRights = 'M'; CheckChildren = $false }
    )
    foreach ($f in $folders) {
        $entries = @($base) + @([pscustomobject]@{ Account = $PoolAccount; Sid = ''; Rights = $f.PoolRights })
        [pscustomobject]@{ Path = $f.Path; Role = $f.Role; Entries = $entries; CheckChildren = $f.CheckChildren }
    }
}

function ConvertFrom-IcaclsOutput {
    # Parses "icacls <one folder>" into entries (Account, Flags, Rights, Inherited, Deny). The first line starts with the
    # path, the next lines are indented; the last line ("Successfully processed ...", localized) is skipped.
    param([string[]]$Lines, [Parameter(Mandatory)][string]$Path)
    $result = New-Object System.Collections.Generic.List[object]
    foreach ($raw in $Lines) {
        if ([string]::IsNullOrWhiteSpace($raw)) { continue }
        $line = $raw
        if ($line.StartsWith($Path, [System.StringComparison]::OrdinalIgnoreCase)) { $line = $line.Substring($Path.Length) }
        $line = $line.Trim()
        $m = [regex]::Match($line, '^(?<account>[^()]+?):(?<perm>(\([^()]*\))+)$')
        if (-not $m.Success) { continue }
        $tokens = @([regex]::Matches($m.Groups['perm'].Value, '\(([^()]*)\)') | ForEach-Object { $_.Groups[1].Value })
        $flagNames = @('I', 'OI', 'CI', 'IO', 'NP')
        $flags = @($tokens | Where-Object { $flagNames -contains $_ })
        $deny = $tokens -contains 'DENY'
        $rights = @($tokens | Where-Object { -not ($flagNames -contains $_) -and $_ -ne 'DENY' }) -join ','
        $entry = [pscustomobject]@{
            Account = $m.Groups['account'].Value.Trim(); Flags = $flags; Rights = $rights
            Inherited = ($flags -contains 'I'); Deny = $deny
            ThisFolder = -not ($flags -contains 'IO'); Children = (($flags -contains 'OI') -and ($flags -contains 'CI') -and -not ($flags -contains 'NP'))
        }
        $result.Add($entry)
    }
    # @() around a List[object] fails in Windows PowerShell 5.1 (Argument types do not match)
    return $result.ToArray()
}

function Compare-FolderRights {
    # Compares parsed icacls entries of one folder with the model. Returns the problems (Dutch); empty = correct.
    # An account may appear as one entry (OI)(CI)(M) or split into (M) plus (OI)(CI)(IO)(M); both mean the same.
    param([object[]]$Entries, [Parameter(Mandatory)]$Expected)
    $problems = New-Object System.Collections.Generic.List[string]
    $where = $Expected.Path
    $inherited = @($Entries | Where-Object { $_.Inherited })
    if ($inherited.Count -gt 0) {
        $problems.Add((Get-DeployText AclInherited $where, ((@($inherited | ForEach-Object { $_.Account }) | Select-Object -Unique) -join ', ')))
    }
    foreach ($e in @($Entries | Where-Object { $_.Deny })) { $problems.Add((Get-DeployText AclDeny $where, $e.Account)) }
    $own = @($Entries | Where-Object { -not $_.Inherited -and -not $_.Deny })
    $expectedNames = @($Expected.Entries | ForEach-Object { $_.Account.ToLowerInvariant() })
    foreach ($account in @($own | ForEach-Object { $_.Account } | Select-Object -Unique)) {
        if (-not ($expectedNames -contains $account.ToLowerInvariant())) {
            $rights = (@($own | Where-Object { $_.Account -eq $account } | ForEach-Object { $_.Rights }) | Select-Object -Unique) -join ','
            $problems.Add((Get-DeployText AclUnexpected $where, $account, $rights))
        }
    }
    foreach ($x in $Expected.Entries) {
        $mine = @($own | Where-Object { $_.Account -ieq $x.Account })
        if ($mine.Count -eq 0) { $problems.Add((Get-DeployText AclMissing $where, $x.Account, $x.Rights)); continue }
        $folderRights = @($mine | Where-Object { $_.ThisFolder } | ForEach-Object { $_.Rights } | Select-Object -Unique)
        $childRights = @($mine | Where-Object { $_.Children } | ForEach-Object { $_.Rights } | Select-Object -Unique)
        $ok = ($folderRights.Count -eq 1 -and $folderRights[0] -eq $x.Rights -and $childRights.Count -eq 1 -and $childRights[0] -eq $x.Rights)
        if (-not $ok) {
            $found = (@($mine | ForEach-Object { '(' + (($_.Flags + $_.Rights) -join ')(') + ')' })) -join ' '
            $problems.Add((Get-DeployText AclWrongRights $where, $x.Account, $found, "(OI)(CI)($($x.Rights))"))
        }
    }
    return @($problems)
}

function Test-RightsTarget {
    # Every rights command (icacls) first passes here: a local, existing folder, not a drive root, no wildcard, and
    # inside one of the folders of this installation (or the proof folder). icacls with /t on a missing path treats the
    # name as a pattern and searches the whole drive; that happened in the first real proof run.
    param([string]$Path, [string[]]$AllowedRoots)
    $p = "$Path".Trim()
    if ($p.Length -eq 0) { return New-CheckResult $false (Get-DeployText RightsEmpty) }
    if ($p.IndexOfAny([char[]]'*?') -ge 0) { return New-CheckResult $false (Get-DeployText RightsWildcard $p) }
    if ($p -notmatch '^[A-Za-z]:\\') { return New-CheckResult $false (Get-DeployText RightsNotLocal $p) }
    $full = [System.IO.Path]::GetFullPath($p).TrimEnd('\')
    if ($full.Length -le 2) { return New-CheckResult $false (Get-DeployText RightsRoot $p) }
    if (-not (Test-Path -LiteralPath $full -PathType Container)) { return New-CheckResult $false (Get-DeployText RightsMissing $full) }
    $roots = @(@($AllowedRoots) | Where-Object { $_ -and "$_".Trim().TrimEnd('\').Length -gt 2 } | ForEach-Object { [System.IO.Path]::GetFullPath("$_").TrimEnd('\') })
    $inside = $false
    foreach ($r in $roots) { if (Test-IsSameOrInside $full $r) { $inside = $true } }
    if (-not $inside) {
        $shown = '(geen)'
        if ($roots.Count -gt 0) { $shown = $roots -join ', ' }
        return New-CheckResult $false (Get-DeployText RightsOutside $full, $shown)
    }
    return New-CheckResult $true $full
}

function Get-IcaclsGrantArguments {
    # icacls arguments that give a folder exactly the model: inheritance removed and the grants replaced.
    # Administrators and SYSTEM by SID, so it works in every Windows language.
    param([Parameter(Mandatory)]$Expected)
    $a = New-Object System.Collections.Generic.List[string]
    $a.Add($Expected.Path); $a.Add('/inheritance:r')
    foreach ($e in $Expected.Entries) {
        $who = $e.Account
        if ($e.Sid) { $who = '*' + $e.Sid }
        $a.Add('/grant:r'); $a.Add("${who}:(OI)(CI)$($e.Rights)")
    }
    $a.Add('/q')
    return @($a)
}

# ---------------------------------------------------------------- checksums, manifest, package contents

function Get-ChecksumFromFile {
    # Reads a checksum file in the usual format ("<hex>  <file>" or "<hex> *<file>", one per line).
    param([string[]]$Lines, [Parameter(Mandatory)][string]$FileName)
    foreach ($line in $Lines) {
        $m = [regex]::Match("$line".Trim(), '^(?<hash>[0-9A-Fa-f]{64})\s+\*?(?<name>.+)$')
        if ($m.Success -and $m.Groups['name'].Value.Trim() -ieq $FileName) { return $m.Groups['hash'].Value.ToUpperInvariant() }
    }
    return $null
}

function Format-ChecksumLine {
    param([string]$Hash, [string]$FileName)
    return ('{0}  {1}' -f $Hash.ToLowerInvariant(), $FileName)
}

function Test-Checksum {
    param([string]$Expected, [string]$Actual, [string]$FileName)
    if (-not $Expected) { return New-CheckResult $false (Get-DeployText ShaMissing $FileName, '') }
    if ($Expected.ToUpperInvariant() -ne $Actual.ToUpperInvariant()) {
        return New-CheckResult $false (Get-DeployText ShaMismatch $FileName, $Expected.ToUpperInvariant(), $Actual.ToUpperInvariant())
    }
    return New-CheckResult $true $Actual.ToUpperInvariant()
}

function New-PackageManifest {
    param([string]$Version, [string]$Commit, [string]$CommitDate, [datetime]$Built, [string]$TargetRuntime,
        [string]$TestedRuntime, [string]$PdfLibrary, [int]$FileCount, [string[]]$Tools = @(), [string]$Package = '')
    [ordered]@{
        product = 'DeskSlot'
        version = $Version
        package = $Package
        commit = $Commit
        commitDate = $CommitDate
        built = $Built.ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
        runtime = [ordered]@{ framework = 'Microsoft.AspNetCore.App'; target = $TargetRuntime; tested = $TestedRuntime }
        pdfLibrary = $PdfLibrary
        files = $FileCount
        tools = @($Tools)
    }
}

function Test-PackageManifest {
    param($Manifest)
    $problems = New-Object System.Collections.Generic.List[string]
    if ($null -eq $Manifest) { return @((Get-DeployText ManifestMissing)) }
    foreach ($f in 'product', 'version', 'commit', 'built', 'runtime', 'pdfLibrary') {
        if (-not ($Manifest.PSObject.Properties.Name -contains $f) -or -not $Manifest.$f) { $problems.Add((Get-DeployText ManifestField $f)) }
    }
    if ($Manifest.PSObject.Properties.Name -contains 'product' -and $Manifest.product -and $Manifest.product -ne 'DeskSlot') {
        $problems.Add((Get-DeployText ManifestProduct $Manifest.product))
    }
    if ($Manifest.PSObject.Properties.Name -contains 'runtime' -and $Manifest.runtime) {
        if (-not ($Manifest.runtime.PSObject.Properties.Name -contains 'tested') -or $null -eq (ConvertTo-PlainVersion $Manifest.runtime.tested)) {
            $problems.Add((Get-DeployText ManifestField 'runtime.tested'))
        }
    }
    return @($problems)
}

# Files a complete publication must contain (TECHNISCHE-NASLAG 8.1).
$script:RequiredPackageFiles = @(
    'DeskSlot.Web.exe', 'DeskSlot.Web.dll', 'DeskSlot.Web.runtimeconfig.json', 'web.config', 'appsettings.json',
    'e_sqlite3.dll', 'wwwroot\index.html', 'wwwroot\admin\index.html', 'wwwroot\lib\quill\quill.js',
    'licenses\LICENSE-LiberationSans.txt'
)

function Get-Sha256 {
    # SHA-256 with .NET only. Get-FileHash gives nothing in a script started with -WhatIf (Windows PowerShell 5.1).
    param([Parameter(Mandatory)][string]$LiteralPath)
    $stream = [System.IO.File]::OpenRead($LiteralPath)
    try {
        $sha = [System.Security.Cryptography.SHA256]::Create()
        try { return (-join ($sha.ComputeHash($stream) | ForEach-Object { $_.ToString('X2') })) } finally { $sha.Dispose() }
    }
    finally { $stream.Dispose() }
}

function Get-RelativePath {
    # Path of a file relative to a folder. Both go through GetFullPath, which also turns a short 8.3 name (ADMINI~1)
    # into the long name, as Get-ChildItem does; never cut a fixed number of characters off a path that was built by hand.
    param([string]$Root, [string]$Path)
    $r = [System.IO.Path]::GetFullPath($Root).TrimEnd('\')
    $p = [System.IO.Path]::GetFullPath($Path)
    if ($p.StartsWith($r + '\', [System.StringComparison]::OrdinalIgnoreCase)) { return $p.Substring($r.Length + 1) }
    return $p
}

function ConvertTo-PackageEntryNames {
    # The names in a zip file as relative paths with backslashes; folder entries (ending in / or \) are skipped.
    param([string[]]$Names)
    foreach ($n in @($Names)) {
        if ([string]::IsNullOrEmpty($n)) { continue }
        $x = $n.Replace('/', '\').TrimStart('\')
        if ($x.Length -eq 0 -or $x.EndsWith('\')) { continue }
        $x
    }
}

function Find-UnsafeEntryNames {
    # The raw names in a zip file (before ConvertTo-PackageEntryNames, which strips a leading slash). Returns the problems
    # (Dutch) for a name that could land outside the target folder when unpacking: a folder part of only dots (.., ., ...),
    # a drive letter or any colon, or a name that starts with \ or /. Checked before unpacking; .NET also
    # refuses such names, but the script does not rely on that alone. "a..b.txt" is a normal name.
    param([string[]]$Names)
    $problems = New-Object System.Collections.Generic.List[string]
    foreach ($n in @($Names)) {
        if ([string]::IsNullOrEmpty($n)) { continue }
        $unsafe = $n.StartsWith('\') -or $n.StartsWith('/') -or $n.Contains(':')
        if (-not $unsafe) {
            foreach ($part in $n.Split(@('\', '/'), [System.StringSplitOptions]::None)) {
                if ($part.Length -gt 0 -and $part.Contains('.') -and $part.Trim(@('.', ' ')).Length -eq 0) { $unsafe = $true; break }
            }
        }
        if ($unsafe) { $problems.Add((Get-DeployText PackageUnsafeName $n)) }
    }
    return @($problems)
}

function Get-PackageFileReport {
    # Per expected file: in the zip file, and (with -ExtractedRoot) present after unpacking; with the reason when not.
    param([string[]]$EntryNames, [string]$ExtractedRoot)
    $set = @{}
    foreach ($e in @($EntryNames)) { if ($e) { $set[$e.ToLowerInvariant()] = $true } }
    foreach ($f in @($script:RequiredPackageFiles) + @('manifest.json')) {
        $inZip = $set.ContainsKey($f.ToLowerInvariant())
        $extracted = $null
        if ($ExtractedRoot) { $extracted = [System.IO.File]::Exists([System.IO.Path]::Combine($ExtractedRoot, $f)) }
        $reason = ''
        if (-not $inZip) { $reason = Get-DeployText PackageNotInZip }
        elseif ($extracted -eq $false) { $reason = Get-DeployText PackageNotExtracted }
        [pscustomobject]@{ File = $f; InZip = $inZip; Extracted = $extracted; Ok = ($reason -eq ''); Reason = $reason }
    }
}

function Test-PackageFiles {
    # Relative paths (backslashes) of the files in a publication or package. Returns the problems (Dutch).
    param([string[]]$RelativePaths, [switch]$RequireManifest)
    $problems = New-Object System.Collections.Generic.List[string]
    $set = @{}
    foreach ($r in $RelativePaths) { $set[$r.Replace('/', '\').TrimStart('\').ToLowerInvariant()] = $true }
    $required = @($script:RequiredPackageFiles)
    if ($RequireManifest) { $required += 'manifest.json' }
    foreach ($f in $required) { if (-not $set.ContainsKey($f.ToLowerInvariant())) { $problems.Add((Get-DeployText PackageMissing $f)) } }
    foreach ($r in $set.Keys) {
        if ($r -like 'data\*' -or $r -like '*.db' -or $r -like '*.db-wal' -or $r -like '*.db-shm' -or $r -like '*.sqlite' -or $r -like 'keys\*' -or
            $r -like 'backup\*' -or $r -like 'logs\*' -or ($r -like 'appsettings.*.json' -and $r -ne 'appsettings.json') -or $r -like '*secrets.json' -or
            $r -like '*usersecrets*' -or $r -like '*.pfx' -or $r -like '*.p12' -or $r -like '*.key' -or $r -like '*.pem' -or $r -like 'key-*.xml' -or
            $r -like '.env' -or $r -like '*\.env') {
            $problems.Add((Get-DeployText PackageForbidden $r))
        }
        elseif ($r -like '*tests.dll' -or $r -like '*.tests.ps1' -or $r -like 'xunit*' -or $r -like 'testhost*' -or $r -like '*.trx' -or
            $r -like 'testresults\*' -or $r -like '*\testresults\*' -or $r -like 'samples\*' -or $r -like '*\samples\*' -or $r -like 'tools\*\tests\*' -or
            $r -like 'screenshots\*' -or $r -like 'playwright*') {
            $problems.Add((Get-DeployText PackageTestFile $r))
        }
    }
    return @($problems)
}

# Signs of a secret in a text file of the package: a filled-in secret or password setting, a connection string with a
# password, a private key, or a GitHub token. Only text files that hold settings or scripts are read (not wwwroot).
$script:SecretPatterns = @(
    @{ Name = 'een ingevulde geheime instelling'; Pattern = '(?i)"[A-Za-z:_]*(Secret|Password|Wachtwoord|ApiKey|AccessToken|RefreshToken)"\s*:\s*"[^"\s]+"' },
    @{ Name = 'een wachtwoord in een verbindingstekst'; Pattern = '(?i)\b(password|pwd)\s*=\s*[^;"''\s<>$]+' },
    @{ Name = 'een privésleutel'; Pattern = '-----BEGIN [A-Z ]*PRIVATE KEY-----' },
    @{ Name = 'een GitHub-token'; Pattern = '\b(ghp|gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}|\bgithub_pat_[A-Za-z0-9_]{20,}' }
)
$script:SecretScanExtensions = @('.json', '.config', '.xml', '.txt', '.ps1', '.psm1', '.ini', '.env', '.yml', '.yaml', '.md', '.cmd', '.bat')

function Test-SecretScanFile {
    # True when a file of this name is read for secrets: a text file with settings or scripts, not in wwwroot.
    param([string]$RelativePath)
    $rel = $RelativePath.Replace('/', '\').TrimStart('\')
    $ext = [System.IO.Path]::GetExtension($rel).ToLowerInvariant()
    return (-not ($rel -like 'wwwroot\*') -and ($script:SecretScanExtensions -contains $ext))
}

function Find-PackageSecrets {
    # The problems (Dutch) for one file of the package: "<relative path>" and its text.
    param([string]$RelativePath, [string]$Text)
    $rel = $RelativePath.Replace('/', '\').TrimStart('\')
    if (-not (Test-SecretScanFile $rel)) { return @() }
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($p in $script:SecretPatterns) { if ([regex]::IsMatch($Text, $p.Pattern)) { $found.Add((Get-DeployText PackageSecret $rel, $p.Name)) } }
    return @($found)
}

function Find-SecretLines {
    # The same check per line, for a file of a source tree (the export to the public repository): one object per line
    # that looks like a secret, with the line number, the name of the pattern and the matched text.
    param([string]$RelativePath, [string]$Text)
    if (-not (Test-SecretScanFile $RelativePath)) { return @() }
    $found = New-Object System.Collections.Generic.List[object]
    $lines = $Text -split "`n"
    for ($i = 0; $i -lt $lines.Count; $i++) {
        foreach ($p in $script:SecretPatterns) {
            $m = [regex]::Match($lines[$i], $p.Pattern)
            if ($m.Success) { $found.Add([pscustomobject]@{ Line = $i + 1; Name = $p.Name; Match = $m.Value }) }
        }
    }
    return $found.ToArray()
}

function Test-PackageZip {
    # The finished zip file: no forbidden files (database, keys, settings of an environment, test files) and no secret
    # in a text file. Returns the problems (Dutch); empty = clean. Publish-DeskSlot.ps1 stops on a problem, and
    # New-Release.ps1 checks the zip again before a release.
    param([Parameter(Mandatory)][string]$ZipPath)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $problems = New-Object System.Collections.Generic.List[string]
    $archive = [System.IO.Compression.ZipFile]::OpenRead([System.IO.Path]::GetFullPath($ZipPath))
    try {
        $raw = @($archive.Entries | ForEach-Object { $_.FullName })
        foreach ($p in @(Find-UnsafeEntryNames $raw)) { $problems.Add($p) }
        $names = @(ConvertTo-PackageEntryNames $raw)
        foreach ($p in @(Test-PackageFiles -RelativePaths $names -RequireManifest)) { $problems.Add($p) }
        foreach ($e in $archive.Entries) {
            if ($e.FullName.EndsWith('/') -or $e.Length -gt 10MB) { continue }
            $reader = New-Object System.IO.StreamReader($e.Open())
            try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
            foreach ($p in @(Find-PackageSecrets -RelativePath $e.FullName -Text $text)) { $problems.Add($p) }
        }
    }
    finally { $archive.Dispose() }
    return @($problems)
}

# ---------------------------------------------------------------- version and package name

function Test-SemanticVersion {
    # MAJOR.MINOR.PATCH only: three numbers, no leading zeros, no "v", no suffix (the same rule as AppVersion.IsSemantic).
    param([string]$Version)
    return [bool]("$Version" -cmatch '^(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z')
}

function Get-ProjectVersion {
    # The <Version> of Directory.Build.props, the only place of the version. Throws a Dutch message when it is missing
    # or not MAJOR.MINOR.PATCH.
    param([Parameter(Mandatory)][string]$PropsText)
    $xml = [xml]$PropsText
    $nodes = @($xml.SelectNodes('/Project/PropertyGroup/Version'))
    if ($nodes.Count -ne 1) { throw (Get-DeployText VersionMissing) }
    $v = $nodes[0].InnerText
    if (-not (Test-SemanticVersion $v)) { throw (Get-DeployText VersionInvalid $v) }
    return $v
}

function Get-PackageName {
    # deskslot-<version>-<short commit>: the version for people, the commit because one version can have several
    # test packages before its release.
    param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$ShortCommit)
    return "deskslot-$Version-$ShortCommit"
}

function Get-TestResultsFolder {
    # The results of dotnet test go next to the package, outside the repository, in a folder with date and time,
    # so a later run never overwrites them.
    param([Parameter(Mandatory)][string]$OutputFolder, [Parameter(Mandatory)][datetime]$Now)
    return [System.IO.Path]::Combine($OutputFolder, ('testuitslag-{0:yyyyMMdd-HHmmss}' -f $Now))
}

function Get-TestFailedText {
    # The final line when a test fails: where the message and stack trace are.
    param([Parameter(Mandatory)][string]$TestResults)
    return "Niet alle tests zijn geslaagd. De foutmeldingen staan in de testuitslag: $TestResults (per testproject een .trx-bestand; zoek op outcome=`"Failed`")."
}

# ---------------------------------------------------------------- offline check

# The same pattern and reviewed exceptions as tests/DeskSlot.Tests/OfflineTests.cs (a test keeps them equal).
$script:OfflinePattern = '(?<url>(https?:)?//[a-z0-9-]+(\.[a-z0-9-]+)+[^\s"''`)<>]*)|(?<import>@import)|(?<font>fonts\.(googleapis|gstatic)\.com)|(?<cdn>\b(cdn|unpkg|jsdelivr|cdnjs)\.[a-z]+)'
$script:OfflineAllowed = @(
    @{ File = 'lib/quill/quill.js'; Text = 'https://quilljs.com' },
    @{ File = 'lib/quill/quill.js'; Text = '//www.youtube.com/embed/' },
    @{ File = 'lib/quill/quill.js'; Text = '//player.vimeo.com/video/' }
)

function Find-ExternalReferences {
    # Returns the external references in one file of wwwroot that are not a reviewed exception.
    param([string]$Text, [string]$RelativePath)
    $rel = $RelativePath.Replace('\', '/')
    $found = New-Object System.Collections.Generic.List[string]
    foreach ($m in [regex]::Matches($Text, $script:OfflinePattern, 'IgnoreCase')) {
        $allowed = $false
        foreach ($a in $script:OfflineAllowed) {
            if ($a.File -eq $rel -and $m.Value.StartsWith($a.Text, [System.StringComparison]::OrdinalIgnoreCase)) { $allowed = $true }
        }
        if (-not $allowed) { $found.Add((Get-DeployText OfflineFound $rel, $m.Value)) }
    }
    return @($found)
}

# ---------------------------------------------------------------- IIS settings (as plain values)

function Get-ExpectedPoolSettings {
    # "Eén proces" (TO 5): no overlapping recycle and at most one worker process.
    param([Parameter(Mandatory)]$IdentityKind)
    $identityType = 'ApplicationPoolIdentity'
    $user = ''
    if ($IdentityKind.Kind -ne 'ApplicationPoolIdentity') { $identityType = 'SpecificUser'; $user = $IdentityKind.Account }
    [ordered]@{
        ManagedRuntimeVersion = ''
        ManagedPipelineMode = 'Integrated'
        StartMode = 'AlwaysRunning'
        IdleTimeoutMinutes = 0
        MaxProcesses = 1
        DisallowOverlappingRotation = $true
        IdentityType = $identityType
        UserName = $user
    }
}

function Compare-Settings {
    # Compares current values with the expected ones. Returns one object per difference (Name, Current, Expected, Text).
    param([System.Collections.IDictionary]$Current, [System.Collections.IDictionary]$Expected, [string]$TextKey = 'PoolSetting')
    $diff = New-Object System.Collections.Generic.List[object]
    foreach ($name in $Expected.Keys) {
        $want = $Expected[$name]
        $have = $null
        if ($Current.Contains($name)) { $have = $Current[$name] }
        $same = $false
        if ($want -is [string]) { $same = ("$have" -ieq $want) } else { $same = ($have -eq $want) }
        if (-not $same) {
            $shownHave = "$have"; if ($shownHave -eq '') { $shownHave = '(leeg)' }
            $shownWant = "$want"; if ($shownWant -eq '') { $shownWant = '(leeg)' }
            $item = [pscustomobject]@{ Name = $name; Current = $have; Expected = $want; Text = (Get-DeployText $TextKey $name, $shownHave, $shownWant) }
            $diff.Add($item)
        }
    }
    return $diff.ToArray()
}

function Test-SiteBindings {
    # Bindings as plain values (Protocol, Information "*:443:host", SslFlags, CertificateHash). Only https on the
    # chosen host and port with SNI; no http binding (no unencrypted access, also not to the admin pages).
    param([object[]]$Bindings, [string]$HostName, [int]$Port, [string]$Thumbprint)
    $problems = New-Object System.Collections.Generic.List[string]
    $want = "*:${Port}:$HostName"
    $https = @($Bindings | Where-Object { $_.Protocol -eq 'https' -and $_.Information -ieq $want })
    if ($https.Count -eq 0) { $problems.Add("geen https-binding $want") }
    foreach ($b in $https) {
        if (([int]$b.SslFlags -band 1) -ne 1) { $problems.Add("de https-binding $want gebruikt geen SNI (Require Server Name Indication)") }
        if ($Thumbprint -and ("$($b.CertificateHash)" -ine $Thumbprint)) { $problems.Add("aan de https-binding hangt een ander certificaat ($($b.CertificateHash))") }
        if (-not $b.CertificateHash) { $problems.Add("aan de https-binding $want hangt geen certificaat") }
    }
    foreach ($b in @($Bindings | Where-Object { $_.Protocol -eq 'http' })) { $problems.Add("http-binding $($b.Information): onversleutelde toegang, ook tot het beheer") }
    foreach ($b in @($Bindings | Where-Object { $_.Protocol -eq 'https' -and $_.Information -ine $want })) { $problems.Add("extra https-binding $($b.Information)") }
    return @($problems)
}

# ---------------------------------------------------------------- report

function Get-StatusColor {
    # The colour of a status word; the word itself is always shown too (never colour alone).
    param([string]$Status)
    switch ($Status) {
        'OK' { return 'Green' }
        'MISLUKT' { return 'Red' }
        default { return 'Yellow' }
    }
}

function Get-StepStatus {
    param([bool]$Failed, [bool]$Skipped, [int]$Warnings)
    if ($Failed) { return (Get-DeployText StatusFailed) }
    if ($Skipped) { return (Get-DeployText StatusSkipped) }
    if ($Warnings -gt 0) { return (Get-DeployText StatusWarning) }
    return (Get-DeployText StatusOk)
}

function Format-DottedLine {
    # "[3/6] App pool stoppen ........" up to Width characters; the status follows after one space.
    param([string]$Label, [int]$Width = 48)
    $dots = $Width - $Label.Length - 1
    if ($dots -lt 3) { $dots = 3 }
    return ($Label + ' ' + ('.' * $dots))
}

function Get-DottedWidth {
    # The width for a block of dotted lines: the longest label plus room for at least four dots, at least 40.
    param([string[]]$Labels)
    $w = 40
    foreach ($l in @($Labels)) { if ("$l".Length + 5 -gt $w) { $w = "$l".Length + 5 } }
    return $w
}

function Format-PlanList {
    # The numbered list under "Dit gaat er gebeuren:".
    param([string[]]$Titles)
    $lines = @()
    $i = 0
    foreach ($t in @($Titles)) { $i++; $lines += ('  {0}. {1}' -f $i, $t) }
    return $lines
}

function Format-Header {
    # The heading of a run: a title and "  Label : value" rows with the labels aligned.
    param([string]$Title, [System.Collections.IDictionary]$Rows)
    $lines = @($Title)
    $w = 0
    foreach ($k in @($Rows.Keys)) { if ("$k".Length -gt $w) { $w = "$k".Length } }
    foreach ($k in @($Rows.Keys)) { $lines += ('  {0} : {1}' -f "$k".PadRight($w), $Rows[$k]) }
    return $lines
}

function Format-ManifestVersion {
    # "0.1.1 (abc1234)": the version and the short commit of a manifest, or "(onbekend)".
    param($Manifest)
    if ($null -eq $Manifest) { return '(onbekend)' }
    $v = "$($Manifest.version)"
    $c = "$($Manifest.commit)"
    if ($c.Length -gt 7) { $c = $c.Substring(0, 7) }
    if ($c) { return "$v ($c)" }
    return $v
}

function Test-YesAnswer {
    # Only J or j goes on; everything else (also Enter, "ja", Y or nothing at all) stops.
    param([AllowNull()][AllowEmptyString()][string]$Answer)
    $a = "$Answer".Trim()
    return ($a -ceq 'J' -or $a -ceq 'j')
}

function Get-HostingRuntimeNote {
    # One line under the check when the Hosting Bundle is newer than the tested version (that is good), else empty.
    param([string[]]$ListRuntimes, [string]$Minimum)
    $min = ConvertTo-PlainVersion $Minimum
    $asp = Get-HighestRuntime $ListRuntimes 'Microsoft.AspNetCore.App'
    if ($null -eq $asp -or $null -eq $min -or $asp -le $min) { return '' }
    return (Get-DeployText RuntimeNewer "Microsoft.AspNetCore.App $asp", $min)
}

function Get-DirectoryBrowseCheck {
    # Directory Browsing: on for the site = failed; off, but the role installed = a warning; unreadable = a warning.
    param([AllowNull()]$Enabled, [bool]$FeatureInstalled)
    if ($Enabled -eq $true) { return [pscustomobject]@{ Ok = $false; Warn = $false; Detail = (Get-DeployText DirBrowseOn) } }
    if ($null -eq $Enabled) { return [pscustomobject]@{ Ok = $true; Warn = $true; Detail = (Get-DeployText DirBrowseUnknown) } }
    if ($FeatureInstalled) { return [pscustomobject]@{ Ok = $true; Warn = $true; Detail = (Get-DeployText DirBrowseFeature) } }
    return [pscustomobject]@{ Ok = $true; Warn = $false; Detail = (Get-DeployText DirBrowseOff) }
}

function Format-VerifyReport {
    # Results: Name, Ok, Detail and optionally Warn. Returns per check the dotted line, the status and the detail, the
    # result line and the exit code (0: no check failed, also with LET OP; 2: one or more failed).
    param([object[]]$Results)
    $all = @($Results)
    $n = $all.Count
    $labels = @()
    for ($i = 0; $i -lt $n; $i++) { $labels += (Format-StepLabel ($i + 1) $n $all[$i].Name) }
    $width = Get-DottedWidth $labels
    $lines = @()
    $failed = 0; $warned = 0
    for ($i = 0; $i -lt $n; $i++) {
        $r = $all[$i]
        $warn = ($r.PSObject.Properties.Name -contains 'Warn') -and [bool]$r.Warn
        if (-not $r.Ok) { $failed++ } elseif ($warn) { $warned++ }
        $status = Get-StepStatus -Failed (-not $r.Ok) -Skipped $false -Warnings ([int]$warn)
        $lines += [pscustomobject]@{ Text = (Format-DottedLine $labels[$i] $width); Status = $status; Detail = "$($r.Detail)"; Name = $r.Name }
    }
    if ($failed -gt 0 -and $warned -gt 0) { $summary = Get-DeployText VerifyFailedWarn $failed, $warned, $n }
    elseif ($failed -gt 0) { $summary = Get-DeployText VerifyFailed $failed, $n }
    elseif ($warned -gt 0) { $summary = Get-DeployText VerifyOkWithWarn ($n - $warned), $n, $warned }
    else { $summary = Get-DeployText VerifyAllOk $n }
    $code = 0
    if ($failed -gt 0) { $code = 2 }
    [pscustomobject]@{ Lines = $lines; Summary = $summary; ExitCode = $code; Failed = $failed; Warned = $warned; Count = $n }
}

function Get-ChangedPackageFiles {
    # The files of the unpacked package that are missing or different in the program folder (size, then SHA-256), as
    # relative paths. Nothing changed = the same version is already there (a rerun of -Update has nothing to do).
    param([string]$Source, [string]$Target)
    $changed = @()
    foreach ($f in [System.IO.Directory]::GetFiles($Source, '*', [System.IO.SearchOption]::AllDirectories)) {
        $rel = Get-RelativePath $Source $f
        $t = [System.IO.Path]::Combine($Target, $rel)
        if (-not [System.IO.File]::Exists($t)) { $changed += $rel; continue }
        if ((New-Object System.IO.FileInfo $f).Length -ne (New-Object System.IO.FileInfo $t).Length) { $changed += $rel; continue }
        if ((Get-Sha256 $f) -ne (Get-Sha256 $t)) { $changed += $rel }
    }
    # No comma before $changed: "return , $changed" wrote the (empty) array as one object, so @(...) around the call
    # always counted 1 and a rerun of -Update with the same package was never "nothing to do".
    # The caller puts @() around the call: nothing, one name or several names.
    return $changed
}

function Get-ChangedFilesLogLines {
    # The lines for the log: the number of changed files, then every name on its own line.
    param([AllowNull()][object[]]$Changed)
    $names = @(@($Changed) | Where-Object { $null -ne $_ -and "$_" -ne '' })
    $lines = @(Get-DeployText ChangedFiles $names.Count)
    foreach ($n in $names) { $lines += "   $n" }
    return , $lines
}

function Format-StepLabel {
    # "[ 9/19] Name": the number as wide as the total, so the dotted lines stay in one column from [10/19] on.
    param([int]$Index, [int]$Count, [string]$Name)
    $w = "$Count".Length
    return ('[{0}/{1}] {2}' -f "$Index".PadLeft($w), $Count, $Name)
}

function Add-ResultWarnings {
    # "Resultaat: geslaagd. ..." with the number of LET OP from the steps: "Resultaat: geslaagd (1 keer LET OP). ...".
    param([string]$Success, [int]$Warnings)
    $prefix = 'Resultaat: geslaagd'
    if ($Warnings -le 0 -or -not $Success.StartsWith($prefix)) { return $Success }
    return (Get-DeployText ResultOkWarnPrefix $Warnings) + $Success.Substring($prefix.Length)
}

# ---------------------------------------------------------------- health and event log

function Get-EventSourceName { 'DeskSlot' }
function Get-EventLogName { 'Application' }

function Test-HealthAnswer {
    # The answer of curl.exe with -w (a new line and %{http_code}) on /health: the body, then the status code on the last line.
    # Passed only with curl exit code 0, status 200 and exactly "ok".
    param([int]$CurlCode, [AllowNull()][string[]]$Lines, [string]$Url)
    $all = @($Lines | Where-Object { $null -ne $_ })
    if ($CurlCode -ne 0 -or $all.Count -eq 0) { return New-CheckResult $false (Get-DeployText HealthNoAnswer $Url, $CurlCode) }
    $status = "$($all[$all.Count - 1])".Trim()
    $body = (@($all | Select-Object -First ($all.Count - 1)) -join '').Trim()
    if ($status -eq '200' -and $body -ceq 'ok') { return New-CheckResult $true (Get-DeployText HealthOk $Url) }
    if ($status -notmatch '^\d{3}$') { return New-CheckResult $false (Get-DeployText HealthNoAnswer $Url, $CurlCode) }
    return New-CheckResult $false (Get-DeployText HealthFault $Url, $status, $body)
}

# The security headers the app sends on every answer (SecurityHeaders.Always), with their
# exact values; the C# test Deploy_module_knows_the_security_headers_of_the_app keeps this list equal to the code.
$script:SecurityHeaders = [ordered]@{
    'Content-Security-Policy' = 'default-src ''self''; script-src ''self''; style-src ''self''; img-src ''self''; font-src ''self''; connect-src ''self''; object-src ''none''; base-uri ''none''; frame-ancestors ''none''; form-action ''self''; report-uri /api/csp-report'
    'Reporting-Endpoints' = 'csp="/api/csp-report"'
    'X-Content-Type-Options' = 'nosniff'
    'Referrer-Policy' = 'no-referrer'
    'X-Frame-Options' = 'DENY'
    'Permissions-Policy' = 'camera=(), microphone=(), geolocation=(), payment=(), usb=()'
    'Cross-Origin-Opener-Policy' = 'same-origin'
    'Cross-Origin-Resource-Policy' = 'same-origin'
}
# Headers that must not be there: IIS adds them, the web.config of the app removes them.
$script:ForbiddenHeaders = @('Server', 'X-Powered-By')

function Test-SecurityHeaders {
    # The header lines of curl.exe -D - (the answer of the check Https): every header of SecurityHeaders with its exact
    # value, the CSP enforced and not report-only, and no Server or X-Powered-By. Names case-insensitive (HTTP/2 sends
    # them in lower case); only the last answer block counts.
    param([int]$CurlCode, [AllowNull()][string[]]$Lines)
    $all = @($Lines | Where-Object { $null -ne $_ })
    if ($CurlCode -ne 0 -or $all.Count -eq 0) { return New-CheckResult $false (Get-DeployText HeadersNoAnswer) }
    $start = 0
    for ($i = 0; $i -lt $all.Count; $i++) { if ($all[$i] -match '^HTTP/\S+\s+\d{3}') { $start = $i } }
    $found = @{}
    for ($i = $start; $i -lt $all.Count; $i++) {
        $line = "$($all[$i])"
        $colon = $line.IndexOf(':')
        if ($colon -le 0 -or $line -match '^HTTP/') { continue }
        $found[$line.Substring(0, $colon).Trim().ToLowerInvariant()] = $line.Substring($colon + 1).Trim()
    }
    $problems = New-Object System.Collections.Generic.List[string]
    if ($found.ContainsKey('content-security-policy-report-only')) { $problems.Add((Get-DeployText HeadersReportOnly)) }
    foreach ($name in $script:SecurityHeaders.Keys) {
        $key = $name.ToLowerInvariant()
        if (-not $found.ContainsKey($key)) { $problems.Add((Get-DeployText HeadersMissing $name)) }
        elseif ($found[$key] -cne $script:SecurityHeaders[$name]) { $problems.Add((Get-DeployText HeadersOtherValue $name, $found[$key])) }
    }
    foreach ($name in $script:ForbiddenHeaders) {
        if ($found.ContainsKey($name.ToLowerInvariant())) { $problems.Add((Get-DeployText HeadersPresent $name)) }
    }
    if ($problems.Count -gt 0) { return New-CheckResult $false ($problems.ToArray() -join '; ') }
    return New-CheckResult $true (Get-DeployText HeadersOk $script:SecurityHeaders.Count)
}

function Test-EventSourceState {
    # The log the source "DeskSlot" is registered in (or nothing): passed only for the log Application.
    param([AllowNull()][AllowEmptyString()][string]$Log)
    $source = Get-EventSourceName
    $expected = Get-EventLogName
    if (-not $Log) { return New-CheckResult $false (Get-DeployText EventSourceMissing $source) }
    if ($Log -ne $expected) { return New-CheckResult $false (Get-DeployText EventSourceOtherLog $source, $Log, $expected) }
    return New-CheckResult $true (Get-DeployText EventSourceOk $source, $expected)
}

Export-ModuleMember -Function *-*
