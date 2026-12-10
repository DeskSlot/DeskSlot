# DeskSlot.Adfs: one list of steps for the ADFS configuration of DeskSlot (INSTRUCTIES-ADFS, section 10).
# Configure-AdfsDeskSlot.ps1 either runs the code of these steps (option 1) or writes the same code to a readable.
# ps1 file (option 2). There is no second copy of the commands. Windows PowerShell 5.1.
# The code of the steps uses the variable names of INSTRUCTIES-ADFS 10.1 ($hostnaam, $clientId, ...), so the generated
# file reads like the manual. Texts for the administrator are Dutch.

Set-StrictMode -Version 2.0

$script:Defaults = [ordered]@{
    ClientId   = 'deskslot-web'
    Scopes     = @('openid', 'profile', 'email', 'allatclaims')
    Beleid     = 'Permit everyone'
}

function Get-AdfsDefaults { return $script:Defaults }

function Get-AdfsDefaultNames {
    # The group identifier and the three names, derived from the client-ID. ADFS demands a unique name per client
    # (MSIS7605); a fixed name clashed with a second installation. deskslot-web gives
    # deskslot-web-groep, the identifier of INSTRUCTIES-ADFS 10.1.
    param([Parameter(Mandatory)][string]$ClientId)
    [ordered]@{
        GroepId    = "$ClientId-groep"
        GroepNaam  = "DeskSlot ($ClientId)"
        ServerNaam = "DeskSlot webapplicatie ($ClientId)"
        ApiNaam    = "DeskSlot API ($ClientId)"
    }
}

# ---------------------------------------------------------------- input

function Get-DefaultNamespace {
    # A suggestion derived from the host name: deskslot.example.nl -> http://schemas.example.nl/claims. Only a
    # unique name; it is never fetched.
    param([string]$HostName)
    $h = "$HostName".Trim().ToLowerInvariant()
    $h = ($h -split ':')[0]
    $parts = @($h.Split('.') | Where-Object { $_ })
    if ($parts.Count -ge 3) { $domain = ($parts | Select-Object -Skip 1) -join '.' } else { $domain = $h }
    return "http://schemas.$domain/claims"
}

function Test-AdfsInput {
    # Returns the problems (Dutch); empty = usable. The check "client-ID already used by another application" needs
    # ADFS and is part of step 1.
    param([Parameter(Mandatory)][System.Collections.IDictionary]$Invoer)
    $problems = New-Object System.Collections.Generic.List[string]
    $h = "$($Invoer.HostNaam)".Trim()
    $ip = $null
    if ($h.Length -eq 0) { $problems.Add('Geef de hostnaam van de applicatie op, bijvoorbeeld deskslot.example.nl.') }
    elseif ($h -match '^[a-z]+://') { $problems.Add("De hostnaam ""$h"" moet zonder https:// (alleen de naam, bijvoorbeeld deskslot.example.nl).") }
    elseif ($h -match '[/\\?#\s]') { $problems.Add("De hostnaam ""$h"" mag geen pad, spatie of ander teken bevatten (alleen de naam, eventueel met :poort).") }
    elseif ([System.Net.IPAddress]::TryParse((($h -split ':')[0]).Trim('[', ']'), [ref]$ip)) { $problems.Add("Gebruik een hostnaam, geen IP-adres (""$h"").") }
    else {
        $parts = $h.Split(':')
        $name = $parts[0]
        if ($parts.Count -gt 2 -or ($parts.Count -eq 2 -and $parts[1] -notmatch '^\d{1,5}$')) { $problems.Add("De poort in ""$h"" is ongeldig.") }
        if ($name -notmatch '\.' -and $name -ne 'localhost') { $problems.Add("Gebruik de volledige hostnaam met domein (""$name"" heeft geen punt).") }
        foreach ($label in $name.Split('.')) {
            if ($label -notmatch '^[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?$') { $problems.Add("De hostnaam ""$name"" bevat een ongeldig deel (""$label"")."); break }
        }
    }
    foreach ($k in 'ClientId', 'GroepId') {
        $v = "$($Invoer[$k])"
        if ($v.Trim().Length -eq 0) { $problems.Add("$k is leeg.") }
        elseif ($v -match '\s') { $problems.Add("$k ""$v"" mag geen spaties bevatten.") }
        elseif ($v -match '["''`$]') { $problems.Add("$k ""$v"" mag geen aanhalingstekens of `$ bevatten.") }
    }
    foreach ($k in 'GroepNaam', 'ServerNaam', 'ApiNaam', 'Beleid') {
        $v = "$($Invoer[$k])"
        if ($v.Trim().Length -eq 0) { $problems.Add("$k is leeg.") }
        elseif ($v -match '["`$]') { $problems.Add("$k ""$v"" mag geen dubbele aanhalingstekens of `$ bevatten.") }
    }
    $ns = "$($Invoer.Namespace)"
    if ($ns -notmatch '^https?://[A-Za-z0-9.-]+(:\d+)?(/[A-Za-z0-9._~%-]+)*$') { $problems.Add("De namespace ""$ns"" moet een URL zijn zoals http://schemas.example.nl/claims (zonder spaties).") }
    elseif ($ns.EndsWith('/')) { $problems.Add("De namespace ""$ns"" mag niet op een slash eindigen.") }
    $scopes = @($Invoer.Scopes)
    if (-not ($scopes -contains 'openid')) { $problems.Add('De scopes moeten in elk geval openid bevatten.') }
    foreach ($s in $scopes) { if ("$s" -notmatch '^[A-Za-z0-9_.:-]+$') { $problems.Add("De scope ""$s"" is ongeldig.") } }
    foreach ($u in @($Invoer.ExtraRedirectUri)) {
        if ($u -and "$u" -notmatch '^https://[^\s"''`$]+$') { $problems.Add("De extra redirect-URI ""$u"" moet met https:// beginnen en mag geen spaties of aanhalingstekens bevatten.") }
    }
    return @($problems)
}

# ---------------------------------------------------------------- claim rules

function Get-AdfsRuleDefinitions {
    # The eight rules of INSTRUCTIES-ADFS step 4 and 10.1, one entry per line. The first name is a rule of
    # its own, not part of Kern: -RegelsToevoegen finds missing rules by name, so an existing Web API gets just this one. {NS} is replaced by the namespace in the
    # generated code. The rule language has no $ (param = c.Value).
    $wan = 'c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]'
    @(
        [pscustomobject]@{ Name = 'Kern: upn, e-mail, naam en samaccountname'; Lines = @($wan,
            ' => issue(store = "Active Directory", types = ("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/upn", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name", "{NS}/samaccountname"), query = ";userPrincipalName,mail,displayName,sAMAccountName;{0}", param = c.Value);') }
        [pscustomobject]@{ Name = 'Organisatie (company)'; Lines = @($wan, ' => issue(store = "Active Directory", types = ("{NS}/company"), query = ";company;{0}", param = c.Value);') }
        [pscustomobject]@{ Name = 'Afdeling (department)'; Lines = @($wan, ' => issue(store = "Active Directory", types = ("{NS}/department"), query = ";department;{0}", param = c.Value);') }
        [pscustomobject]@{ Name = 'Voornaam (givenName)'; Lines = @($wan, ' => issue(store = "Active Directory", types = ("{NS}/givenname"), query = ";givenName;{0}", param = c.Value);') }
        [pscustomobject]@{ Name = 'objectGUID'; Lines = @($wan, ' => issue(store = "Active Directory", types = ("{NS}/objectguid"), query = ";objectGUID;{0}", param = c.Value);') }
        [pscustomobject]@{ Name = 'ConsistencyGuid (optioneel)'; Lines = @($wan, ' => issue(store = "Active Directory", types = ("{NS}/consistencyguid"), query = ";mS-DS-ConsistencyGuid;{0}", param = c.Value);') }
        [pscustomobject]@{ Name = 'Windows-accountnaam doorgeven'; Lines = @($wan, ' => issue(claim = c);') }
        [pscustomobject]@{ Name = 'Primaire SID doorgeven'; Lines = @('c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/primarysid", Issuer == "AD AUTHORITY"]', ' => issue(claim = c);') }
    )
}

function ConvertTo-PsLiteral {
    # A single-quoted PowerShell string (no expansion; a ' is doubled).
    param([string]$Text)
    return "'" + $Text.Replace("'", "''") + "'"
}

function ConvertTo-RuleLineCode {
    # One rule line as PowerShell code: literal text, with {NS} as "' + `$ns + '" so that nothing is expanded by accident.
    param([string]$Line)
    $pieces = $Line -split '{NS}', 0, 'SimpleMatch'
    # In parentheses: inside @( a, b ) the comma binds stronger than +, so 'x' + $ns + 'y', 'z' would split.
    if (@($pieces).Count -eq 1) { return (ConvertTo-PsLiteral $Line) }
    return '(' + ((@($pieces) | ForEach-Object { ConvertTo-PsLiteral $_ }) -join ' + $ns + ') + ')'
}

# ---------------------------------------------------------------- the steps

function New-Step([int]$Number, [string]$Title, [string]$Why, [string]$Expect, [string[]]$Code) {
    [pscustomobject]@{ Number = $Number; Title = $Title; Why = $Why; Expect = $Expect; Code = (($Code -join "`r`n")) }
}

function Get-AdfsCommands {
    # Every changing ADFS command, once. The steps of option 1 and 2 and the short file of -Kort all use
    # these texts, so the commands, their parameters and their variables can never differ between them.
    [ordered]@{
        ClaimDescription       = 'Add-AdfsClaimDescription -Name $c.Naam -ClaimType $c.Type -IsAccepted $false -IsOffered $false'
        Group                  = 'New-AdfsApplicationGroup -Name $groepNaam -ApplicationGroupIdentifier $groepId'
        Server                 = '$app = Add-AdfsServerApplication -Name $serverNaam -ApplicationGroupIdentifier $groepId -Identifier $clientId -RedirectUri $redirectUris -GenerateClientSecret'
        WebApi                 = 'Add-AdfsWebApiApplication -Name $apiNaam -ApplicationGroupIdentifier $groepId -Identifier $clientId -AccessControlPolicyName $beleid -IssuanceTransformRules $regels'
        Permission             = 'Grant-AdfsApplicationPermission -ClientRoleIdentifier $clientId -ServerRoleIdentifier $clientId -ScopeNames $scopes'
        RevokePermission       = 'Revoke-AdfsApplicationPermission -TargetClientRoleIdentifier $clientId -TargetServerRoleIdentifier $clientId'
        RemoveWebApi           = 'Remove-AdfsWebApiApplication -TargetIdentifier $clientId'
        RemoveServer           = 'Remove-AdfsServerApplication -TargetIdentifier $clientId'
        RemoveGroup            = 'Remove-AdfsApplicationGroup -TargetApplicationGroupIdentifier $groepId'
        RemoveClaimDescription = 'Remove-AdfsClaimDescription -TargetClaimType $c.Type'
    }
}

function Format-CodeLine([string]$Code, [string]$Comment) {
    # A line of code with its explanation behind it, aligned.
    if (-not $Comment) { return $Code }
    if ($Code.Length -ge 48) { return $Code + '   # ' + $Comment }
    return $Code.PadRight(50) + '# ' + $Comment
}

function Get-AdfsVariableLines {
    # The values as variables, each with its explanation; the same lines in the long and the short file.
    param([Parameter(Mandatory)][System.Collections.IDictionary]$Invoer)
    $extra = @($Invoer.ExtraRedirectUri | Where-Object { $_ })
    $extraCode = '@()'
    if ($extra.Count -gt 0) { $extraCode = '@(' + (($extra | ForEach-Object { ConvertTo-PsLiteral $_ }) -join ', ') + ')' }
    @(
        (Format-CodeLine ('$hostnaam    = ' + (ConvertTo-PsLiteral $Invoer.HostNaam)) 'vaste hostnaam van de applicatie, zonder https:// en zonder pad'),
        (Format-CodeLine ('$clientId    = ' + (ConvertTo-PsLiteral $Invoer.ClientId)) 'Client Identifier, ook de identifier van de Web API (dan is aud de client-ID); uniek in ADFS'),
        (Format-CodeLine ('$groepId     = ' + (ConvertTo-PsLiteral $Invoer.GroepId)) 'identifier van de Application Group; uniek in ADFS'),
        (Format-CodeLine ('$groepNaam   = ' + (ConvertTo-PsLiteral $Invoer.GroepNaam)) 'naam van de Application Group (zichtbaar in de console)'),
        (Format-CodeLine ('$serverNaam  = ' + (ConvertTo-PsLiteral $Invoer.ServerNaam)) 'naam van de server application (de client); uniek in ADFS (MSIS7605)'),
        (Format-CodeLine ('$apiNaam     = ' + (ConvertTo-PsLiteral $Invoer.ApiNaam)) 'naam van de Web API; uniek in ADFS (MSIS7605)'),
        (Format-CodeLine '$redirectUri = "https://$hostnaam/signin-oidc"' 'redirect-URI: hierheen stuurt ADFS de browser na het aanmelden'),
        (Format-CodeLine '$terugkeer   = "https://$hostnaam/"' 'terugkeeradres na afmelden, met de slash (INSTRUCTIES-ADFS 3b)'),
        (Format-CodeLine ('$extraRedirect = ' + $extraCode) 'extra redirect-URI''s, bijvoorbeeld van een ontwikkel-pc'),
        '$redirectUris = @($redirectUri, $terugkeer) + @($extraRedirect)',
        (Format-CodeLine ('$beleid      = ' + (ConvertTo-PsLiteral $Invoer.Beleid)) 'toegangsbeleid van de Web API'),
        (Format-CodeLine ('$scopes      = @(' + ((@($Invoer.Scopes) | ForEach-Object { ConvertTo-PsLiteral $_ }) -join ', ') + ')') 'scopes; allatclaims zet de claims uit de regels in het id_token'),
        (Format-CodeLine ('$ns          = ' + (ConvertTo-PsLiteral $Invoer.Namespace)) 'eigen namespace van de claimtypen (vrije keuze, wordt nooit opgevraagd)'),
        (Format-CodeLine ('$autoriteit  = ' + (ConvertTo-PsLiteral "$($Invoer.Autoriteit)")) 'leeg = afgeleid van ADFS; alleen om door te geven')
    )
}

function Get-AdfsClaimTypeLines {
    # The six own claim types (INSTRUCTIES-ADFS 2) as code.
    $c = New-Object System.Collections.Generic.List[string]
    $c.Add('$claimTypen = @(')
    $types = @(@('DeskSlot samaccountname', 'samaccountname'), @('DeskSlot company', 'company'), @('DeskSlot department', 'department'), @('DeskSlot givenName', 'givenname'), @('DeskSlot objectGUID', 'objectguid'), @('DeskSlot ConsistencyGuid (optioneel)', 'consistencyguid'))
    for ($i = 0; $i -lt $types.Count; $i++) {
        $sep = ','
        if ($i -eq $types.Count - 1) { $sep = '' }
        $c.Add('    @{ Naam = ' + (ConvertTo-PsLiteral $types[$i][0]) + '; Type = $ns + ' + (ConvertTo-PsLiteral ('/' + $types[$i][1])) + ' }' + $sep)
    }
    $c.Add(')')
    return @($c)
}

# The authority: derived from ADFS when not given (only to pass on).
$script:AuthorityLine = 'if (-not $autoriteit) { $autoriteit = "https://$((Get-AdfsProperties).HostName)/adfs" }'

function Get-AdfsHandoverLines {
    # What the ADFS administrator passes on to the application administrator (INSTRUCTIES-ADFS 7 and 10.7), as
    # Write-Host lines; the same in the summary of option 1 and 2 and in the short file.
    $rows = @(
        @('Hostnaam van de app', '$hostnaam'), @('Autoriteit', '$autoriteit'), @('Client-ID', '$clientId'),
        @('Redirect-URI', '$redirectUri'), @('Terugkeeradres afmelden', '$terugkeer'), @('Scopes', '$($scopes -join '' '')'),
        @('Claim sleutel', '$ns/objectguid'), @('Claim e-mail', 'email'), @('Claim naam', 'unique_name'),
        @('Claim organisatie', '$ns/company'), @('Claim afdeling', '$ns/department'), @('Claim gebruikersnaam', '$ns/samaccountname (optioneel)'),
        @('Claim voornaam', '$ns/givenname (optioneel)'))
    $lines = @('Write-Host ''   Doorgeven aan de applicatiebeheerder (tab SSO; het clientgeheim alleen via de kluis):''')
    foreach ($r in $rows) {
        $q = '"'
        if ($r[1] -notmatch '\$') { $q = "'" }
        $lines += 'Write-Host ' + $q + '   ' + $r[0].PadRight(27) + $r[1] + $q
    }
    return $lines
}

function Get-AdfsValuesCode {
    # Step 0: the values, the switches and the claim rules, as code. The same in option 1 and option 2.
    param([Parameter(Mandatory)][System.Collections.IDictionary]$Invoer)
    $c = New-Object System.Collections.Generic.List[string]
    $c.AddRange([string[]]@(Get-AdfsVariableLines $Invoer))
    $gekozen = @('groep', 'server', 'api' | ForEach-Object { $_ + ' = $' + ([bool]$Invoer[$_ + 'NaamGekozen']).ToString().ToLowerInvariant() }) -join '; '
    $c.Add('$namenGekozen = @{ ' + $gekozen + ' }   # $true = zelf opgegeven naam: een andere naam in ADFS wordt dan als afwijking gemeld')
    $c.Add('$claimBeschrijvingen = $' + ([bool]$Invoer.ClaimBeschrijvingen).ToString().ToLowerInvariant() + '   # optioneel (INSTRUCTIES-ADFS 2 en 10.2)')
    $c.Add('$regelsToevoegen = $' + ([bool]$Invoer.RegelsToevoegen).ToString().ToLowerInvariant() + '   # >>> standaard $false: alleen op $true zetten om ontbrekende regels achter bestaande te zetten (na een back-up)')
    $c.Add('$nieuwGeheim = $' + ([bool]$Invoer.NieuwGeheim).ToString().ToLowerInvariant() + '   # >>> standaard $false: alleen op $true zetten voor een NIEUW clientgeheim (het oude werkt daarna niet meer)')
    $c.Add('if (-not (Get-Variable -Name backupMap -Scope Script -ErrorAction SilentlyContinue) -or -not $script:backupMap) { if ($PSScriptRoot) { $script:backupMap = $PSScriptRoot } else { $script:backupMap = (Get-Location).Path } }')
    $c.AddRange([string[]]@(Get-AdfsClaimTypeLines))
    $c.Add('# De claimregels, regel voor regel opgebouwd (niets breekt af, niets wordt per ongeluk ingevuld). De ADFS-regeltaal kent geen $.')
    $c.Add('$regelBlokken = [ordered]@{}')
    foreach ($r in Get-AdfsRuleDefinitions) {
        $lines = @('@RuleName = "' + $r.Name + '"') + @($r.Lines)
        $c.Add('$regelBlokken[' + (ConvertTo-PsLiteral $r.Name) + '] = @(')
        for ($i = 0; $i -lt $lines.Count; $i++) {
            $sep = ','
            if ($i -eq $lines.Count - 1) { $sep = '' }
            $c.Add('    ' + (ConvertTo-RuleLineCode $lines[$i]) + $sep)
        }
        $c.Add(') -join "`r`n"')
    }
    $c.Add('$regels = @($regelBlokken.Values) -join "`r`n`r`n"')
    $c.Add('if ($regels -match ''\$'' -or ([regex]::Matches($regels, ''@RuleName'')).Count -ne 8) { Stop-Adfs ''De claimregels kloppen niet (een $ of niet acht regels); er is niets gewijzigd.'' }')
    return @($c)
}

function Get-AdfsSteps {
    # The steps for creating (default) or removing (-Remove) the configuration of this application.
    param([Parameter(Mandatory)][System.Collections.IDictionary]$Invoer, [switch]$Remove)
    $cmd = Get-AdfsCommands
    $steps = New-Object System.Collections.Generic.List[object]
    $steps.Add((New-Step 0 'Waarden en claimregels' 'Alle waarden staan alleen hier; de stappen hieronder gebruiken alleen deze variabelen. De claimregels worden regel voor regel opgebouwd en daarna gecontroleerd.' 'Geen uitvoer. Een fout "De claimregels kloppen niet" betekent dat er iets is veranderd in de regels; er is dan niets gewijzigd.' (Get-AdfsValuesCode $Invoer)))

    $check = New-Object System.Collections.Generic.List[string]
    $check.AddRange([string[]]@(
        'if (-not (Get-Command Get-AdfsApplicationGroup -ErrorAction SilentlyContinue)) { Stop-Adfs ''De PowerShell-module ADFS is niet beschikbaar. Draai dit op de ADFS-server, of in een sessie ernaartoe (Enter-PSSession -ComputerName <adfs-server>), als ADFS-beheerder.'' }',
        'try { $adfsEigenschappen = Get-AdfsProperties -ErrorAction Stop } catch { Stop-Adfs ("Deze sessie kan ADFS niet lezen: " + $_.Exception.Message + " Start PowerShell als administrator op de ADFS-server (of in een sessie ernaartoe) met een account dat ADFS mag beheren.") }',
        'if (-not $autoriteit) { $autoriteit = "https://$($adfsEigenschappen.HostName)/adfs" }',
        '$elders = @(@(Get-AdfsServerApplication) | Where-Object { $_.Identifier -eq $clientId -and $_.ApplicationGroupIdentifier -ne $groepId } | ForEach-Object { "servertoepassing $($_.Name) in groep $($_.ApplicationGroupIdentifier)" })',
        '$elders += @(@(Get-AdfsWebApiApplication) | Where-Object { @($_.Identifier) -contains $clientId -and $_.ApplicationGroupIdentifier -ne $groepId } | ForEach-Object { "Web API $($_.Name) in groep $($_.ApplicationGroupIdentifier)" })',
        '$elders += @(@(Get-AdfsRelyingPartyTrust) | Where-Object { @($_.Identifier) -contains $clientId } | ForEach-Object { "relying party trust $($_.Name)" })',
        'if ($elders.Count -gt 0) { Stop-Adfs ("Het client-ID $clientId is al in gebruik buiten de groep ${groepId}: " + ($elders -join ''; '') + ". Kies een ander client-ID, of verwijder eerst bewust de oude toepassing. Er is niets gewijzigd.") }'
    ))
    if (-not $Remove) {
        # MSIS7605: the name of a client must be unique. Only a name that would be created is checked.
        $check.AddRange([string[]]@(
            '$naamFout = @()',
            'if (@(@(Get-AdfsServerApplication) | Where-Object { $_.Identifier -eq $clientId }).Count -eq 0) {',
            '    $clients = @(Get-AdfsServerApplication)',
            '    if (Get-Command Get-AdfsNativeClientApplication -ErrorAction SilentlyContinue) { $clients += @(Get-AdfsNativeClientApplication) }',
            '    $bezet = @($clients | Where-Object { $_.Name -eq $serverNaam })',
            '    if ($bezet.Count -gt 0) { $naamFout += "de naam ''$serverNaam'' voor de servertoepassing is al in gebruik door de client $($bezet[0].Identifier); kies een andere naam met -ServerNaam" }',
            '}',
            'if (@(@(Get-AdfsWebApiApplication) | Where-Object { @($_.Identifier) -contains $clientId }).Count -eq 0) {',
            '    $bezet = @(@(Get-AdfsWebApiApplication) + @(Get-AdfsRelyingPartyTrust) | Where-Object { $_.Name -eq $apiNaam })',
            '    if ($bezet.Count -gt 0) { $naamFout += "de naam ''$apiNaam'' voor de Web API is al in gebruik door $(@($bezet[0].Identifier)[0]); kies een andere naam met -ApiNaam" }',
            '}',
            'if ($naamFout.Count -gt 0) { Stop-Adfs ("Een naam is al in gebruik in ADFS (de naam van een client moet uniek zijn): " + ($naamFout -join ''; '') + ". Er is niets gewijzigd.") }'
        ))
    }
    $check.Add('Write-Step "Controle vooraf: in orde. Autoriteit: $autoriteit"')
    $why = 'De ADFS-module moet er zijn en deze sessie moet ADFS mogen lezen. Het client-ID mag niet door een andere toepassing buiten de eigen groep worden gebruikt.'
    if (-not $Remove) { $why = $why + ' De namen van een nieuwe servertoepassing en Web API moeten vrij zijn (ADFS eist een unieke naam per client, MSIS7605).' }
    $steps.Add((New-Step 1 'Controle vooraf (alleen lezen)' $why 'De regel "Controle vooraf: in orde" en de autoriteit. Bij een fout stopt alles, zonder wijziging.' $check.ToArray()))

    if (-not $Remove) {
        $steps.Add((New-Step 2 'Claimbeschrijvingen (optioneel)' 'Een claimbeschrijving is niet nodig om een claim uit te geven, alleen voor de federatiemetadata en netjes beheer (INSTRUCTIES-ADFS 2 en 10.2). Bestaande worden niet aangeraakt.' 'Per claimtype "bestaat al" of "aangemaakt"; voor een beheerder die vanaf nul begint is "aangemaakt" bij alle zes normaal.' @(
            'if (-not $claimBeschrijvingen) { Write-Step ''Overgeslagen: claimbeschrijvingen zijn optioneel.'' }',
            'else {',
            '    foreach ($c in $claimTypen) {',
            '        if (@(@(Get-AdfsClaimDescription) | Where-Object { $_.ClaimType -eq $c.Type }).Count -gt 0) { Add-Existing "Claimbeschrijving $($c.Type)" }',
            ('        elseif (Confirm-Change "Claimbeschrijving $($c.Type) toevoegen") { ' + $cmd.ClaimDescription + '; Add-Created "Claimbeschrijving $($c.Type)" }'),
            '    }',
            '}'
        )))
        $steps.Add((New-Step 3 'Application Group' 'De groep waarin de servertoepassing en de Web API van deze applicatie staan (INSTRUCTIES-ADFS 3). Een bestaande groep wordt niet gewijzigd.' '"bestaat al" of "aangemaakt"; wijkt de naam af van een zelf opgegeven naam, dan wordt dat alleen gemeld.' @(
            '$groep = @(@(Get-AdfsApplicationGroup) | Where-Object { $_.ApplicationGroupIdentifier -eq $groepId })',
            'if ($groep.Count -gt 0) {',
            '    if ($groep[0].Name -ne $groepNaam -and $namenGekozen.groep) { Add-Difference "Application Group $groepId heet ''$($groep[0].Name)'', opgegeven ''$groepNaam'' (niet gewijzigd)" } else { Add-Existing "Application Group $groepId (naam ''$($groep[0].Name)'')" }',
            '}',
            ('elseif (Confirm-Change "Application Group $groepId aanmaken") { ' + $cmd.Group + '; Add-Created "Application Group $groepId" }')
        )))
        $steps.Add((New-Step 4 'Servertoepassing (client) met redirect-URI''s' 'De client met het clientgeheim, de redirect-URI en het terugkeeradres na afmelden (INSTRUCTIES-ADFS 3 en 3b). Bestaat hij al, dan worden alleen ontbrekende adressen toegevoegd; bestaande adressen en het geheim blijven staan.' 'Bij een nieuwe servertoepassing het clientgeheim eenmalig op het scherm. Anders "bestaat al" of "redirect-URI''s toegevoegd".' @(
            '$server = @(@(Get-AdfsServerApplication) | Where-Object { $_.Identifier -eq $clientId })',
            'if ($server.Count -gt 0) {',
            '    if ($server[0].Name -ne $serverNaam -and $namenGekozen.server) { Add-Difference "Servertoepassing $clientId heet ''$($server[0].Name)'', opgegeven ''$serverNaam'' (niet gewijzigd)" }',
            '    $bestaand = @($server[0].RedirectUri | Where-Object { $_ })',
            '    $ontbreekt = @($redirectUris | Where-Object { $bestaand -notcontains $_ })',
            '    if ($ontbreekt.Count -eq 0) { Add-Existing "Servertoepassing $clientId (redirect-URI''s compleet; geheim niet aangeraakt)" }',
            '    elseif (Confirm-Change "Redirect-URI''s toevoegen aan ${clientId}: $($ontbreekt -join '', '') (bestaande blijven staan)") { Set-AdfsServerApplication -TargetIdentifier $clientId -RedirectUri ($bestaand + $ontbreekt); Add-Created "Redirect-URI''s bij ${clientId}: $($ontbreekt -join '', '')" }',
            '}',
            'elseif (Confirm-Change "Servertoepassing $clientId aanmaken, met een nieuw clientgeheim") {',
            ('    ' + $cmd.Server),
            '    Show-Secret $app',
            '    Remove-Variable app',
            '    Add-Created "Servertoepassing $clientId (met clientgeheim)"',
            '}'
        )))
        $steps.Add((New-Step 5 'Nieuw clientgeheim (alleen als gevraagd)' 'Alleen met $nieuwGeheim = $true (schakelaar -NieuwGeheim): een nieuw geheim voor een bestaande servertoepassing, bijvoorbeeld als het oude verloren of gelekt is (INSTRUCTIES-ADFS 9). Het oude werkt daarna niet meer.' 'Zonder de schakelaar: "niet gevraagd". Met: het nieuwe geheim eenmalig op het scherm.' @(
            'if (-not $nieuwGeheim) { Write-Step ''Niet gevraagd: het bestaande clientgeheim is niet aangeraakt.'' }',
            'elseif (@(@(Get-AdfsServerApplication) | Where-Object { $_.Identifier -eq $clientId -and $_.ApplicationGroupIdentifier -eq $groepId }).Count -eq 0) { Write-Step "Er is (nog) geen servertoepassing $clientId in de groep $groepId; geen nieuw geheim." }',
            'elseif (Confirm-Change "NIEUW clientgeheim voor $clientId (het oude werkt daarna niet meer)" -Explicit) {',
            '    $nieuw = Set-AdfsServerApplication -TargetIdentifier $clientId -ResetClientSecret',
            '    Show-Secret $nieuw',
            '    Remove-Variable nieuw',
            '    Add-Created "Nieuw clientgeheim voor $clientId"',
            '}'
        )))
        $steps.Add((New-Step 6 'Web API met toegangsbeleid en claimregels' 'De Web API met dezelfde identifier als de client (dan is aud de client-ID), het toegangsbeleid en de acht claimregels (INSTRUCTIES-ADFS 3 en 4). Een bestaande Web API wordt niet overschreven: ontbrekende regels worden alleen gemeld, en alleen met $regelsToevoegen = $true (na een back-up) achter de bestaande gezet.' '"bestaat al", "aangemaakt", of de lijst met ontbrekende regels.' @(
            '$api = @(@(Get-AdfsWebApiApplication) | Where-Object { @($_.Identifier) -contains $clientId })',
            'if ($api.Count -eq 0) {',
            ('    if (Confirm-Change "Web API $clientId aanmaken met beleid ''$beleid'' en de acht claimregels") { ' + $cmd.WebApi + '; Add-Created "Web API $clientId" }'),
            '}',
            'else {',
            '    if ($api[0].Name -ne $apiNaam -and $namenGekozen.api) { Add-Difference "Web API $clientId heet ''$($api[0].Name)'', opgegeven ''$apiNaam'' (niet gewijzigd)" }',
            '    if ("$($api[0].AccessControlPolicyName)" -ne $beleid) { Add-Difference "Web API $clientId heeft beleid ''$($api[0].AccessControlPolicyName)'', verwacht ''$beleid'' (niet gewijzigd)" }',
            '    $huidig = "$($api[0].IssuanceTransformRules)"',
            '    $aanwezig = @([regex]::Matches($huidig, ''@RuleName\s*=\s*"([^"]*)"'') | ForEach-Object { $_.Groups[1].Value })',
            '    $ontbrekend = @(@($regelBlokken.Keys) | Where-Object { $aanwezig -notcontains $_ })',
            '    if ($ontbrekend.Count -eq 0) { Add-Existing "Web API $clientId (alle acht regels aanwezig)" }',
            '    elseif (-not $regelsToevoegen) { Add-Difference ((Select-Text $ontbrekend.Count "Web API ${clientId}: 1 ontbrekende regel: " "Web API ${clientId}: {0} ontbrekende regels: ") + ($ontbrekend -join ''; '') + " (niet gewijzigd; zie -RegelsToevoegen)") }',
            '    else {',
            '        # >>> BLOK REGELS TOEVOEGEN: alleen met $regelsToevoegen = $true (standaard uit). Eerst een back-up, dan alleen de ontbrekende regels erachter.',
            '        $back = Join-Path $script:backupMap ("adfs-regels-$clientId-" + (Get-Date -Format ''yyyyMMdd-HHmmss'') + ''.txt'')',
            '        if (Confirm-Change ((Select-Text $ontbrekend.Count "De ontbrekende regel achter de bestaande zetten" "De {0} ontbrekende regels achter de bestaande zetten") + " ($($ontbrekend -join ''; '')); de huidige regels eerst naar $back")) {',
            '            [System.IO.File]::WriteAllText($back, $huidig, (New-Object System.Text.UTF8Encoding($false)))',
            '            $erbij = @($ontbrekend | ForEach-Object { $regelBlokken[$_] }) -join "`r`n`r`n"',
            '            Set-AdfsWebApiApplication -TargetIdentifier $clientId -IssuanceTransformRules ($huidig.TrimEnd() + "`r`n`r`n" + $erbij)',
            '            Add-Created "Regels bij Web API ${clientId}: $($ontbrekend -join ''; '') (back-up: $back)"',
            '        }',
            '    }',
            '}'
        )))
        $steps.Add((New-Step 7 'Toestemming met de scopes' 'De client mag de Web API gebruiken met de scopes; allatclaims zorgt dat de claims uit de regels in het id_token komen (INSTRUCTIES-ADFS 3). Een bestaande toestemming wordt niet gewijzigd. Bij MSIS7625 bestaat de Web API niet (stap 6).' '"bestaat al" of "aangemaakt"; ontbrekende scopes worden alleen gemeld.' @(
            '$recht = @(@(Get-AdfsApplicationPermission) | Where-Object { $_.ClientRoleIdentifier -eq $clientId -and $_.ServerRoleIdentifier -eq $clientId })',
            'if ($recht.Count -gt 0) {',
            '    $mist = @($scopes | Where-Object { @($recht[0].ScopeNames) -notcontains $_ })',
            '    if ($mist.Count -gt 0) { Add-Difference (Select-Text $mist.Count "Toestemming voor ${clientId}: de scope $($mist -join '', '') ontbreekt (niet gewijzigd)" "Toestemming voor ${clientId}: de scopes $($mist -join '', '') ontbreken (niet gewijzigd)") } else { Add-Existing "Toestemming voor $clientId ($($scopes -join '', ''))" }',
            '}',
            ('elseif (Confirm-Change "Toestemming voor $clientId met de scopes $($scopes -join '', '')") { ' + $cmd.Permission + '; Add-Created "Toestemming voor $clientId" }')
        )))
    }
    else {
        $own = '$_.ApplicationGroupIdentifier -eq $groepId'
        $steps.Add((New-Step 2 'Toestemming intrekken (alleen van de eigen client)' 'Alleen de toestemming van de client in de eigen groep (INSTRUCTIES-ADFS 10.8).' '"ingetrokken" of "bestaat niet".' @(
            ('$eigen = @(@(Get-AdfsServerApplication) | Where-Object { $_.Identifier -eq $clientId -and ' + $own + ' }).Count -gt 0'),
            '$recht = @(@(Get-AdfsApplicationPermission) | Where-Object { $_.ClientRoleIdentifier -eq $clientId -and $_.ServerRoleIdentifier -eq $clientId })',
            '# Altijd beide identifiers, nooit via de pijplijn: met alleen de client zou ADFS meer kunnen intrekken dan deze ene toestemming.',
            'if (-not $eigen -or $recht.Count -eq 0) { Write-Step "Geen toestemming van $clientId in de groep $groepId om in te trekken." }',
            ('elseif (Confirm-Change "Toestemming van $clientId intrekken") { ' + $cmd.RevokePermission + '; Add-Removed "Toestemming van $clientId" }')
        )))
        $steps.Add((New-Step 3 'Web API verwijderen (alleen in de eigen groep)' 'Alleen een Web API met deze identifier in de eigen groep.' '"verwijderd" of "bestaat niet".' @(
            ('$api = @(@(Get-AdfsWebApiApplication) | Where-Object { @($_.Identifier) -contains $clientId -and ' + $own + ' })'),
            'if ($api.Count -eq 0) { Write-Step "Geen Web API $clientId in de groep $groepId." }',
            ('elseif (Confirm-Change "Web API $clientId verwijderen") { ' + $cmd.RemoveWebApi + '; Add-Removed "Web API $clientId" }')
        )))
        $steps.Add((New-Step 4 'Servertoepassing verwijderen (alleen in de eigen groep)' 'Alleen de client in de eigen groep; het clientgeheim verdwijnt mee.' '"verwijderd" of "bestaat niet".' @(
            ('$server = @(@(Get-AdfsServerApplication) | Where-Object { $_.Identifier -eq $clientId -and ' + $own + ' })'),
            'if ($server.Count -eq 0) { Write-Step "Geen servertoepassing $clientId in de groep $groepId." }',
            ('elseif (Confirm-Change "Servertoepassing $clientId verwijderen") { ' + $cmd.RemoveServer + '; Add-Removed "Servertoepassing $clientId" }')
        )))
        $steps.Add((New-Step 5 'Application Group verwijderen' 'Alleen de eigen groep, en alleen als er geen andere toepassing meer in staat.' '"verwijderd", "bestaat niet" of "niet leeg".' @(
            '$groep = @(@(Get-AdfsApplicationGroup) | Where-Object { $_.ApplicationGroupIdentifier -eq $groepId })',
            ('$rest = @(@(Get-AdfsServerApplication) | Where-Object { ' + $own + ' }) + @(@(Get-AdfsWebApiApplication) | Where-Object { ' + $own + ' })'),
            'if ($groep.Count -eq 0) { Write-Step "Geen Application Group $groepId." }',
            'elseif ($rest.Count -gt 0) { Add-Difference (Select-Text $rest.Count "Application Group $groepId bevat nog een toepassing en blijft staan" "Application Group $groepId bevat nog {0} toepassingen en blijft staan") }',
            ('elseif (Confirm-Change "Application Group $groepId verwijderen") { ' + $cmd.RemoveGroup + '; Add-Removed "Application Group $groepId" }')
        )))
        $steps.Add((New-Step 6 'Claimbeschrijvingen verwijderen (alleen ongebruikte van dit script)' 'Alleen de zes claimtypen van dit script onder de eigen namespace, en alleen als geen enkele andere toepassing ze nog gebruikt (INSTRUCTIES-ADFS 10.8). Twijfel: laten staan.' 'Per claimtype "verwijderd", "blijft staan (gebruikt door ...)" of "bestaat niet".' @(
            'foreach ($c in $claimTypen) {',
            '    if (@(@(Get-AdfsClaimDescription) | Where-Object { $_.ClaimType -eq $c.Type }).Count -eq 0) { continue }',
            '    $gebruik = @(@(Get-AdfsWebApiApplication) | Where-Object { "$($_.IssuanceTransformRules)" -like "*$($c.Type)*" }) + @(@(Get-AdfsRelyingPartyTrust) | Where-Object { "$($_.IssuanceTransformRules)" -like "*$($c.Type)*" }) + @(@(Get-AdfsClaimsProviderTrust) | Where-Object { "$($_.AcceptanceTransformRules)" -like "*$($c.Type)*" })',
            '    if ($gebruik.Count -gt 0) { Add-Difference "Claimbeschrijving $($c.Type) blijft staan (gebruikt door $(@($gebruik | ForEach-Object { $_.Name }) -join '', ''))" }',
            ('    elseif (Confirm-Change "Claimbeschrijving $($c.Type) verwijderen (door niets meer gebruikt)") { ' + $cmd.RemoveClaimDescription + '; Add-Removed "Claimbeschrijving $($c.Type)" }'),
            '}'
        )))
    }
    return $steps.ToArray()
}

# ---------------------------------------------------------------- helpers (shared by option 1 and the generated file)

function Get-AdfsHelperCode {
    # The small functions the steps use. Option 1 loads them; option 2 writes them at the top of the file.
    $code = @'
$script:AdfsCreated = New-Object System.Collections.ArrayList
$script:AdfsExisting = New-Object System.Collections.ArrayList
$script:AdfsDifferent = New-Object System.Collections.ArrayList
$script:AdfsRemoved = New-Object System.Collections.ArrayList
if (-not (Get-Variable -Name AdfsLog -Scope Script -ErrorAction SilentlyContinue)) { $script:AdfsLog = New-Object System.Collections.ArrayList }
if (-not (Get-Variable -Name WhatIfMode -Scope Script -ErrorAction SilentlyContinue)) { $script:WhatIfMode = $false }
if (-not (Get-Variable -Name AllConfirmed -Scope Script -ErrorAction SilentlyContinue)) { $script:AllConfirmed = $false }
if (-not (Get-Variable -Name AdfsLogFile -Scope Script -ErrorAction SilentlyContinue)) { $script:AdfsLogFile = Join-Path $env:TEMP ('deskslot-adfs-{0:yyyyMMdd-HHmmss}.log' -f (Get-Date)) }
$script:AdfsStep = ''
function Select-Text([int]$Count, [string]$One, [string]$Many) {
    # Singular or plural as two whole sentences; {0} in the plural is the number.
    if ($Count -eq 1) { return $One }
    return $Many.Replace('{0}', "$Count")
}
function Stop-Adfs([string]$Text) {
    # A stop with an own, readable message (no PowerShell error text).
    $e = New-Object System.InvalidOperationException($Text)
    $e.Data['AdfsOwn'] = $true
    throw $e
}
function Start-AdfsStep([string]$Title) { $script:AdfsStep = $Title; Write-Host ''; Write-Host ">> $Title" -ForegroundColor Cyan; [void]$script:AdfsLog.Add(('{0:HH:mm:ss} >> {1}' -f (Get-Date), $Title)) }
function Save-AdfsLog { try { [System.IO.File]::WriteAllLines($script:AdfsLogFile, [string[]]@($script:AdfsLog), (New-Object System.Text.UTF8Encoding($true))) } catch { } }
function Show-Failure($ErrorRecord) {
    # An error during a step in plain language: which step and command, what is done and what not. The raw text of
    # PowerShell or ADFS goes only to the log.
    $raw = "$($ErrorRecord.Exception.Message)"
    $own = $ErrorRecord.Exception.Data.Contains('AdfsOwn')
    $cmd = ''
    if ($ErrorRecord.InvocationInfo -and $ErrorRecord.InvocationInfo.MyCommand -and "$($ErrorRecord.InvocationInfo.MyCommand.Name)" -match '-Adfs') { $cmd = $ErrorRecord.InvocationInfo.MyCommand.Name }
    elseif ("$($ErrorRecord.ScriptStackTrace)" -match '([A-Za-z]+-Adfs\w+)') { $cmd = $Matches[1] }
    elseif ($ErrorRecord.InvocationInfo -and "$($ErrorRecord.InvocationInfo.Line)" -match '\b([A-Za-z]+-Adfs\w+)') { $cmd = $Matches[1] }
    [void]$script:AdfsLog.Add(('{0:HH:mm:ss} Fout in {1} ({2}): {3} | {4}' -f (Get-Date), $script:AdfsStep, $cmd, $raw, $ErrorRecord.ScriptStackTrace))
    Write-Host ''
    if ($own) { Write-Host "   $raw" -ForegroundColor Red }
    else {
        $where = $script:AdfsStep
        if (-not $where) { $where = 'het script' }
        if ($cmd) { Write-Host "   Fout in $where, bij het commando $cmd." -ForegroundColor Red } else { Write-Host "   Fout in $where." -ForegroundColor Red }
        $code = ''
        if ($raw -match '\b(MSIS\d{4}|POLICY\d{4})\b') { $code = $Matches[1] }
        if ($code -eq 'MSIS7605' -and $cmd -eq 'Add-AdfsServerApplication') { $why = "De naam '$serverNaam' van de servertoepassing is in ADFS al in gebruik door een andere client (MSIS7605: de naam van een client moet uniek zijn). Kies een andere naam met -ServerNaam (in een gegenereerd script: de variabele serverNaam in stap 0)." }
        elseif ($code -eq 'MSIS7605' -and $cmd -eq 'Add-AdfsWebApiApplication') { $why = "De naam '$apiNaam' van de Web API is in ADFS al in gebruik (MSIS7605: de naam moet uniek zijn). Kies een andere naam met -ApiNaam (in een gegenereerd script: de variabele apiNaam in stap 0)." }
        elseif ($code -eq 'MSIS7605') { $why = 'Een naam is in ADFS al in gebruik (MSIS7605: de naam van een client moet uniek zijn). Kies andere namen met -ServerNaam en -ApiNaam.' }
        elseif ($code -eq 'MSIS7625') { $why = 'De toestemming verwijst naar een Web API die niet bestaat (MSIS7625). Kijk bij stap 6 waarom de Web API er niet is.' }
        elseif ($code -like 'POLICY*') { $why = "ADFS kon de claimregels niet lezen ($code). Er is niets aan de regels gewijzigd; meld dit bij de applicatiebeheerder." }
        elseif ($code) { $why = "ADFS meldde $code." }
        else { $why = 'ADFS of PowerShell meldde een fout.' }
        Write-Host "   $why" -ForegroundColor Red
        Write-Host "   De volledige foutmelding staat in het logbestand: $($script:AdfsLogFile)"
    }
    $done = @(@($script:AdfsCreated | ForEach-Object { "aangemaakt: $_" }) + @($script:AdfsRemoved | ForEach-Object { "verwijderd: $_" }))
    if ($done.Count -eq 0) { Write-Host '   Voor de fout is er niets aangemaakt, gewijzigd of verwijderd.' }
    else {
        Write-Host '   Wel gedaan voor de fout:'
        foreach ($x in $done) { Write-Host "     $x" }
    }
    Write-Host '   Niet gedaan: de rest van deze stap en de stappen erna.'
    Write-Host '   Opnieuw draaien is veilig: wat er al is, wordt gemeld en blijft staan.'
    Save-AdfsLog
}
function Write-Step([string]$Text) { [void]$script:AdfsLog.Add(('{0:HH:mm:ss} {1}' -f (Get-Date), $Text)); Write-Host "   $Text" }
function Add-Created([string]$Text) { [void]$script:AdfsCreated.Add($Text); Write-Step "Aangemaakt: $Text" }
function Add-Existing([string]$Text) { [void]$script:AdfsExisting.Add($Text); Write-Step "Bestaat al, niet aangeraakt: $Text" }
function Add-Difference([string]$Text) { [void]$script:AdfsDifferent.Add($Text); Write-Step "Afwijking: $Text" }
function Add-Removed([string]$Text) { [void]$script:AdfsRemoved.Add($Text); Write-Step "Verwijderd: $Text" }
function Confirm-Change([string]$What, [switch]$Explicit) {
    # A change: -WhatIf only shows it; otherwise a question per change (A = yes to all), unless all is confirmed beforehand.
    if ($script:WhatIfMode) { Write-Step "(WhatIf) zou uitvoeren: $What"; return $false }
    if ($script:AllConfirmed -and -not ($Explicit -and -not $script:ExplicitConfirmed)) { Write-Step "Uitvoeren: $What"; return $true }
    $answer = Read-Host "   $What - uitvoeren? [J]a / [N]ee / [A]lles"
    if ($answer -match '^[Aa]') { $script:AllConfirmed = $true; Write-Step "Uitvoeren: $What"; return $true }
    if ($answer -match '^[JjYy]') { Write-Step "Uitvoeren: $What"; return $true }
    Write-Step "Overgeslagen: $What"
    return $false
}
function Show-Secret($Result) {
    # The client secret once on the screen, straight to the console: not in the log, not in this file and not in a
    # transcript of PowerShell. Never put it in a chat, e-mail, file or ticket.
    $secret = ''
    if ($null -ne $Result -and $Result.PSObject.Properties.Name -contains 'ClientSecret') { $secret = "$($Result.ClientSecret)" }
    if (-not $secret) { Write-Step 'ADFS gaf geen clientgeheim terug. Maak een nieuw met -NieuwGeheim (of $nieuwGeheim = $true), of: Set-AdfsServerApplication -TargetIdentifier $clientId -ResetClientSecret'; return }
    $lines = @('', '   CLIENTGEHEIM (verschijnt eenmalig en wordt nergens bewaard; zet het direct in de wachtwoordkluis en nooit in een chat, e-mail, bestand of ticket):', ('   ' + $secret), '')
    if ($Host.Name -eq 'ConsoleHost') { foreach ($l in $lines) { [Console]::WriteLine($l) } }
    else {
        # In a remote session (Enter-PSSession) or the ISE the console of this process is not visible: show it through
        # the host instead. A transcript of that session would then contain it, so none must be running.
        Write-Host 'Let op: geen console van dit proces (sessie op afstand of ISE); het geheim komt via het scherm van de sessie. Er mag geen transcript lopen.' -ForegroundColor Yellow
        foreach ($l in $lines) { Write-Host $l -ForegroundColor Yellow }
    }
    Write-Step 'Het clientgeheim is eenmalig op het scherm getoond (niet in het log).'
}
function Show-Summary {
    Write-Host ''
    Write-Host '>> Samenvatting' -ForegroundColor Cyan
    foreach ($x in $script:AdfsCreated) { Write-Host "   Aangemaakt:   $x" }
    foreach ($x in $script:AdfsExisting) { Write-Host "   Bestond al:   $x" }
    foreach ($x in $script:AdfsDifferent) { Write-Host "   Afwijking:    $x" -ForegroundColor Yellow }
    foreach ($x in $script:AdfsRemoved) { Write-Host "   Verwijderd:   $x" }
    Write-Host ''
    #HANDOVER#
}
function Show-Status {
    # The check of INSTRUCTIES-ADFS 10.6 as one table (only reading).
    Write-Host ''
    Write-Host '>> Stand in ADFS' -ForegroundColor Cyan
    $g = @(@(Get-AdfsApplicationGroup) | Where-Object { $_.ApplicationGroupIdentifier -eq $groepId })
    $s = @(@(Get-AdfsServerApplication) | Where-Object { $_.Identifier -eq $clientId })
    $a = @(@(Get-AdfsWebApiApplication) | Where-Object { @($_.Identifier) -contains $clientId })
    $p = @(@(Get-AdfsApplicationPermission) | Where-Object { $_.ClientRoleIdentifier -eq $clientId -and $_.ServerRoleIdentifier -eq $clientId })
    # Count against the same list the script creates ($claimTypen), never a fixed number.
    $eigen = @($claimTypen | ForEach-Object { $_.Type })
    $d = @(@(Get-AdfsClaimDescription) | Where-Object { $eigen -contains "$($_.ClaimType)" })
    $rows = New-Object System.Collections.ArrayList
    if ($g.Count -gt 0) { $t = "naam '$($g[0].Name)'" } else { $t = 'bestaat niet' }
    [void]$rows.Add([pscustomobject]@{ Onderdeel = "Application Group $groepId"; Stand = $t })
    if ($s.Count -gt 0) { $t = "groep $($s[0].ApplicationGroupIdentifier); redirect-URI's: $(@($s[0].RedirectUri) -join ', ')" } else { $t = 'bestaat niet' }
    [void]$rows.Add([pscustomobject]@{ Onderdeel = "Servertoepassing $clientId"; Stand = $t })
    if ($a.Count -gt 0) {
        $names = @([regex]::Matches("$($a[0].IssuanceTransformRules)", '@RuleName\s*=\s*"([^"]*)"') | ForEach-Object { $_.Groups[1].Value })
        $missing = @(@($regelBlokken.Keys) | Where-Object { $names -notcontains $_ })
        $t = "beleid '$($a[0].AccessControlPolicyName)'; " + (Select-Text $names.Count '1 regel' '{0} regels')
        if ($missing.Count -gt 0) { $t = "$t; ontbrekend: $($missing -join '; ')" }
    }
    else { $t = 'bestaat niet' }
    [void]$rows.Add([pscustomobject]@{ Onderdeel = "Web API $clientId"; Stand = $t })
    if ($p.Count -gt 0) { $t = "scopes: $(@($p[0].ScopeNames) -join ', ')" } else { $t = 'bestaat niet' }
    [void]$rows.Add([pscustomobject]@{ Onderdeel = "Toestemming $clientId"; Stand = $t })
    [void]$rows.Add([pscustomobject]@{ Onderdeel = "Claimbeschrijvingen onder $ns"; Stand = "$($d.Count) van de $($eigen.Count) (optioneel)" })
    $rows | Format-Table -AutoSize -Wrap | Out-String -Width 220 | Write-Host
}
'@
    return $code.Replace('#HANDOVER#', (@(Get-AdfsHandoverLines) -join "`r`n    "))
}

# ---------------------------------------------------------------- the generated file (option 2)

function New-AdfsScriptText {
    # The readable .ps1 of option 2: a header, the helpers and per step a comment block with the same code as option 1.
    param([Parameter(Mandatory)][object[]]$Steps, [Parameter(Mandatory)][System.Collections.IDictionary]$Invoer,
        [string]$By = '', [datetime]$At = (Get-Date), [switch]$Remove)
    $o = New-Object System.Collections.Generic.List[string]
    $doel = 'de ADFS-configuratie van DeskSlot aanmaken (Application Group, servertoepassing, Web API, claimregels en toestemming)'
    if ($Remove) { $doel = 'de ADFS-configuratie van DeskSlot weer verwijderen (alleen de eigen groep en ongebruikte claimbeschrijvingen van dit script)' }
    $o.Add('<#')
    $o.Add("    Doel:        $doel.")
    $o.Add("    Gemaakt:     $($At.ToString('yyyy-MM-dd HH:mm')) door $By met tools\Adfs\Configure-AdfsDeskSlot.ps1 (-Modus Genereren).")
    $o.Add('    Invoer:      hostnaam ' + $Invoer.HostNaam + '; client-ID ' + $Invoer.ClientId + '; groep ' + $Invoer.GroepId + ' (' + $Invoer.GroepNaam + '); namespace ' + $Invoer.Namespace + '; scopes ' + (@($Invoer.Scopes) -join ' ') + '; beleid ' + $Invoer.Beleid + '. Geen geheimen.')
    $o.Add('    Waar:        op de ADFS-server, als ADFS-beheerder, in Windows PowerShell; of in een sessie ernaartoe (Enter-PSSession -ComputerName <adfs-server>).')
    $o.Add('    Draaien:     powershell -ExecutionPolicy Bypass -File .\<dit bestand>.ps1   (of per stap plakken; plak je alles tegelijk, zet dan eerst $script:AllConfirmed = $true).')
    $o.Add('    Proef:       zet hieronder $script:WhatIfMode = $true: dan toont het alleen wat het zou doen.')
    if ($Remove) {
        $o.Add('    Let op:      dit bestand VERWIJDERT, maar alleen de eigen groep ' + $Invoer.GroepId + ' (toestemming, Web API, servertoepassing, groep) en claimbeschrijvingen van dit script die niets meer gebruikt. Elke stap vraagt bevestiging.')
    }
    else {
        $o.Add('    Let op:      dit bestand verwijdert niets en wijzigt geen bestaande onderdelen: wat bestaat, wordt gemeld en blijft staan. Alleen ontbrekende')
        $o.Add('                 redirect-URI''s worden toegevoegd. Ontbrekende claimregels toevoegen en een nieuw clientgeheim staan standaard uit ($regelsToevoegen, $nieuwGeheim).')
        $o.Add('    Geheim:      dit bestand bevat geen clientgeheim. Een nieuwe servertoepassing toont het geheim eenmalig op het scherm bij het uitvoeren;')
        $o.Add('                 zet het direct in de wachtwoordkluis, nooit in een chat, e-mail, bestand of ticket. Draai dit niet met Start-Transcript aan.')
    }
    $o.Add('    Achtergrond: docs\INSTRUCTIES-ADFS.md, sectie 10 (dezelfde stappen met uitleg).')
    $o.Add('#>')
    $o.Add('$ErrorActionPreference = ''Stop''')
    $o.Add('Set-StrictMode -Version 2.0')
    $o.Add('$script:WhatIfMode = $false      # $true = alleen tonen wat er zou gebeuren')
    $o.Add('$script:AllConfirmed = $false    # $true = niet per wijziging vragen')
    $o.Add('$script:ExplicitConfirmed = $false')
    $o.Add('# Bij een fout: in gewone taal welke stap en welk commando, en wat al wel is gedaan; de ruwe foutmelding alleen in het log.')
    $o.Add('trap { Show-Failure $_; if ($PSCommandPath) { exit 1 } else { break } }')
    $o.Add('')
    $o.Add('# ---------------------------------------------------------------- hulpfuncties (niet aanpassen)')
    foreach ($line in (Get-AdfsHelperCode).Replace("`r`n", "`n").Split("`n")) { $o.Add($line) }
    foreach ($s in $Steps) {
        $o.Add('')
        $o.Add('# ================================================================ Stap ' + $s.Number + ': ' + $s.Title)
        $o.Add('# Wat en waarom: ' + $s.Why)
        $o.Add('# Verwacht:      ' + $s.Expect)
        $o.Add('Start-AdfsStep ' + (ConvertTo-PsLiteral ('Stap ' + $s.Number + ': ' + $s.Title)))
        foreach ($line in $s.Code.Replace("`r`n", "`n").Split("`n")) { $o.Add($line) }
    }
    $o.Add('')
    $o.Add('Show-Summary')
    $o.Add('Save-AdfsLog')
    $o.Add('Write-Host "   Logbestand: $($script:AdfsLogFile)"')
    return (($o.ToArray()) -join "`r`n") + "`r`n"
}

# ---------------------------------------------------------------- the short file (-Kort)

function Get-AdfsRulesHereString {
    # The claim rules as one block between @' and '@ (PowerShell fills in nothing there), with {NS} for the namespace.
    # Built from Get-AdfsRuleDefinitions, the same source as the rules of option 1 and 2.
    $lines = New-Object System.Collections.Generic.List[string]
    $first = $true
    foreach ($r in Get-AdfsRuleDefinitions) {
        if (-not $first) { $lines.Add('') }
        $first = $false
        $lines.Add('@RuleName = "' + $r.Name + '"')
        $lines.AddRange([string[]]@($r.Lines))
    }
    return @($lines)
}

function New-AdfsShortScriptText {
    # The short, readable .ps1 of -Kort: only the changing commands, in the order of option 1 on an empty ADFS, with one
    # or two lines of explanation per part. No checks, no -WhatIf, no questions; never a secret.
    param([Parameter(Mandatory)][System.Collections.IDictionary]$Invoer, [datetime]$At = (Get-Date))
    $cmd = Get-AdfsCommands
    $o = New-Object System.Collections.Generic.List[string]
    $o.Add('<#')
    $o.Add('    DeskSlot en ADFS, korte versie. Gemaakt ' + $At.ToString('yyyy-MM-dd') + ' met tools\Adfs\Configure-AdfsDeskSlot.ps1 -Modus Genereren -Kort,')
    $o.Add('    uit dezelfde stappen als de lange versie. Voor een ADFS-beheerder die het script leest en zelf goedkeurt.')
    $o.Add('    Draaien: op de ADFS-server als ADFS-beheerder, in Windows PowerShell of in een sessie (Enter-PSSession); bijvoorbeeld')
    $o.Add('    powershell -ExecutionPolicy Bypass -File .\<dit bestand>.ps1. Geen Start-Transcript: het clientgeheim komt op het scherm.')
    $o.Add('    NIET gecontroleerd (de lange versie doet dat wel): of de groep, het client-ID of de namen al bestaan (ADFS eist unieke')
    $o.Add('    namen, MSIS7605); geen -WhatIf en geen vraag per stap. Bij een fout stopt het; wat al is aangemaakt, blijft staan (opruimen: onderaan).')
    $o.Add('    Dit bestand bevat geen geheim. Achtergrond: docs\INSTRUCTIES-ADFS.md, sectie 10.')
    $o.Add('#>')
    $o.Add('$ErrorActionPreference = ''Stop''')
    $o.Add('')
    $o.Add('# ---- (a) Waarden: pas alleen deze regels aan. Alles hieronder gebruikt alleen deze variabelen.')
    $o.AddRange([string[]]@(Get-AdfsVariableLines $Invoer))
    $o.Add('')
    $o.Add('# ---- (b) Claimbeschrijvingen: optioneel, alleen voor de federatiemetadata en netjes beheer (INSTRUCTIES-ADFS 2).')
    $o.Add('# Ze gelden voor de hele farm. Bestaan ze al (bijvoorbeeld van een eerdere installatie met dezelfde $ns), sla dit blok dan over.')
    $o.AddRange([string[]]@(Get-AdfsClaimTypeLines))
    if ($Invoer.ClaimBeschrijvingen) { $o.Add('foreach ($c in $claimTypen) { ' + $cmd.ClaimDescription + ' }') }
    else { $o.Add('# Overgeslagen bij het genereren (-GeenClaimBeschrijvingen).') }
    $o.Add('')
    $o.Add('# ---- (c) Application Group: de groep waarin de client en de Web API van deze applicatie staan.')
    $o.Add($cmd.Group)
    $o.Add('')
    $o.Add('# ---- (d) Server application (de client), met de redirect-URI''s en een nieuw clientgeheim.')
    $o.Add('# LET OP: het clientgeheim komt hieronder eenmalig op het scherm en nergens anders. Zet het meteen in de kluis;')
    $o.Add('# nooit in een chat, e-mail, bestand of ticket. Kwijt? Set-AdfsServerApplication -TargetIdentifier $clientId -ResetClientSecret')
    $o.Add($cmd.Server)
    $o.Add('$geheim = "   CLIENTGEHEIM (eenmalig; meteen in de kluis): $($app.ClientSecret)"')
    $o.Add('if ($Host.Name -eq ''ConsoleHost'') { [Console]::WriteLine($geheim) } else { Write-Host $geheim -ForegroundColor Yellow }   # console: niet in een transcript')
    $o.Add('Remove-Variable app, geheim')
    $o.Add('')
    $o.Add('# ---- (e) Web API met dezelfde identifier als de client (dan is aud de client-ID), het toegangsbeleid en de claimregels.')
    $o.Add('# De regels staan tussen @'' en ''@: PowerShell vult daar niets in. {NS} wordt daarna vervangen door $ns; de regeltaal kent geen $.')
    $o.Add('$regels = @''')
    $o.AddRange([string[]]@(Get-AdfsRulesHereString))
    $o.Add('''@')
    $o.Add('$regels = ($regels -replace ''\r?\n'', "`r`n").Replace(''{NS}'', $ns)')
    $o.Add('if ($regels -match ''\$'' -or ([regex]::Matches($regels, ''@RuleName'')).Count -ne 8) { throw ''De claimregels kloppen niet (een $ of niet acht regels); de Web API is niet aangemaakt.'' }')
    $o.Add($cmd.WebApi)
    $o.Add('')
    $o.Add('# ---- (f) Rechten: de client mag de Web API gebruiken met de scopes. De redirect-URI''s zijn bij (d) meegegeven;')
    $o.Add('# een adres later toevoegen kan met Set-AdfsServerApplication -RedirectUri, maar dat vervangt de hele lijst (INSTRUCTIES-ADFS 10.4).')
    $o.Add($cmd.Permission)
    $o.Add('')
    $o.Add('# ---- (g) Doorgeven aan de applicatiebeheerder, voor de tab SSO. Het clientgeheim alleen via de kluis.')
    $o.Add($script:AuthorityLine)
    $o.AddRange([string[]]@(Get-AdfsHandoverLines))
    $o.Add('')
    $o.Add('# ---- Opruimen: alleen de eigen groep, in deze volgorde. Draai NIET het hele bestand opnieuw: plak de waarden van (a) en')
    $o.Add('# $claimTypen uit (b), dan deze regels zonder #. Claimbeschrijvingen alleen als niets anders ze gebruikt (INSTRUCTIES-ADFS 10.8).')
    foreach ($k in 'RevokePermission', 'RemoveWebApi', 'RemoveServer', 'RemoveGroup') { $o.Add('# ' + $cmd[$k]) }
    $o.Add('# foreach ($c in $claimTypen) { ' + $cmd.RemoveClaimDescription + ' }')
    return (($o.ToArray()) -join "`r`n") + "`r`n"
}

Export-ModuleMember -Function Get-AdfsDefaults, Get-AdfsDefaultNames, Get-DefaultNamespace, Test-AdfsInput, Get-AdfsRuleDefinitions, ConvertTo-PsLiteral, ConvertTo-RuleLineCode, Get-AdfsCommands, Get-AdfsVariableLines, Get-AdfsClaimTypeLines, Get-AdfsHandoverLines, Get-AdfsValuesCode, Get-AdfsSteps, Get-AdfsHelperCode, New-AdfsScriptText, Get-AdfsRulesHereString, New-AdfsShortScriptText
