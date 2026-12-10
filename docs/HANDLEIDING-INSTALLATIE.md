# Handleiding installatie

**Stand:** 10 december 2026, versie 0.2.0. **Voor wie:** de beheerders die de app op een server zetten (AD, Exchange, server, netwerk en applicatie). **Duur:** ongeveer een halve dag, als de gegevens hieronder klaarliggen; het aanvragen van een certificaat of een firewallwijziging kan langer duren.

**De naam van de app.** In deze handleiding heet de app **DeskSlot**. De site en de app pool in IIS heten standaard ook zo.

**Wat je na afloop hebt:** de app draait op een Windows Server in IIS, met https op één vaste hostnaam, en je kunt inloggen op het beheer. Wat je daarna in de app instelt, staat in de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md).

## 0. Voor je begint

### Gegevens die je nodig hebt

Vul deze tabel eerst in. In de opdrachten staan de waarden tussen punthaken; vervang ze door je eigen waarde.

| Plaatshouder | Wat | Voorbeeld | Jouw waarde |
|---|---|---|---|
| `<hostnaam>` | De vaste naam van de app in DNS en in het certificaat | `deskslot.example.nl` | |
| `<server>` | De computernaam van de IIS-server | `IIS01` | |
| `<DOMEIN>` | De NetBIOS-naam van het domein (zonder punt) | `VOORBEELD` | |
| `<domeinnaam>` | De DNS-naam van het domein | `example.nl` | |
| `<serviceaccount>` | Het domeinaccount van de app (zonder postbus) | `svc-deskslot` | |
| `<beheernetwerk>` | De adressen van de vaste beheerwerkplekken of beheerservers van beheerders en balie | `192.0.2.0/24` | |
| `<eerste-beheerder>` | De gebruikersnaam van de eerste lokale beheerder (noodtoegang) | `beheer-nood` | |
| `<programmamap>` | Waar de app komt te staan | `D:\DeskSlot\app` | |
| `<installatiemap>` | Waar je de bestanden van de release neerzet | `C:\Install\DeskSlot` | |
| `<releasepagina>` | Het adres van de pagina *Releases* van de app | `https://github.com/DeskSlot/DeskSlot/releases` | |
| `<versie>` | De versie die je installeert, zoals op de releasepagina | (zie de releasepagina) | |
| `<pakket>` | De naam van het zip-bestand van die versie | `deskslot-<versie>-<commit>.zip` | |
| `<bron>` | De map met de installatiemedia van Windows Server | `D:\sources\sxs` | |
| `<topdesk-host>` | De naam van TOPdesk (alleen met de TOPdesk-koppeling) | `topdesk.example.nl` | |

### Wie doet wat

| Rol | Hoofdstuk |
|---|---|
| Serverbeheerder | 1, 3, 4, 5, 6, 7 |
| AD-beheerder | 2 |
| Netwerkbeheerder | 1 (DNS) en de [Netwerkbenodigheden](NETWERKBENODIGHEDEN.md) |
| ADFS-beheerder | 9 (via de [ADFS-handleiding](INSTRUCTIES-ADFS.md)) |
| Applicatiebeheerder | 8 en 9 (op de pagina SSO) |

### Opdrachten kopiëren

- Alle opdrachten draai je in **Windows PowerShell als administrator** (niet in PowerShell 7), tenzij er iets anders staat.
- Kopieer een opdracht uit dit document in zijn geheel. Typ je hem over, let dan op de streepjes: `-Package` is iets anders dan `Package`.
- Sommige hoofdstukken beginnen met een **invulblok**. Plak het in Kladblok, vul je waarden in, en plak het daarna in één keer in PowerShell. De waarden blijven bestaan zolang het PowerShell-venster openstaat.

## 1. De server klaarzetten

**Wie:** serverbeheerder (DNS: netwerkbeheerder).

1. Zorg voor **Windows Server 2022 of 2025**, geen domeincontroller.
   ```
   (Get-CimInstance Win32_OperatingSystem).Caption
   ```
   Verwacht: Windows Server 2022 of 2025.
2. Maak de server **lid van het domein**. Kerberos naar Exchange en het certificaat van de interne CA hebben dat nodig.
   ```
   (Get-CimInstance Win32_ComputerSystem).PartOfDomain
   ```
   Verwacht: `True`.
3. Laat de netwerkbeheerder een **DNS-record** maken: `<hostnaam>` wijst naar deze server. Gebruik één vaste naam; een alias of het IP-adres werkt niet voor het aanmelden met SSO.
   ```
   Resolve-DnsName <hostnaam>
   ```
   Verwacht: het IP-adres van deze server.
4. Controleer de **tijd**. Kerberos weigert een verschil van meer dan vijf minuten met de domeincontroller.
   ```
   w32tm /query /status
   ```
   Verwacht: als bron een domeincontroller (niet *Local CMOS Clock*).
5. Installeer de **Windows-updates** en herstart als dat nodig is.
6. Geef de [Netwerkbenodigheden](NETWERKBENODIGHEDEN.md) aan het netwerkteam. Vraag ze de verbindingen vrij te geven voordat je bij hoofdstuk 7 bent.

### De gegevens op de server beschermen

**Wie:** serverbeheerder. De app versleutelt de database en de back-ups niet zelf; dat doet de server. Regel deze vier punten vóór de eerste echte gegevens erin staan.

1. **Versleutel het volume met de datamap** met BitLocker (of een gelijkwaardige versleuteling, bijvoorbeeld van de virtuele schijf). *Waarom:* de database en de map `keys` bevatten persoonsgegevens en de sleutels van de sessies; een gestolen schijf of kopie van de schijf is dan onleesbaar.
   ```
   $schijf = Split-Path '<programmamap>' -Qualifier
   $volume = Get-BitLockerVolume -MountPoint $schijf
   $volume | Select-Object MountPoint, ProtectionStatus
   ```
   Verwacht: `ProtectionStatus` is `On`. Kies je bij de installatie een aparte datamap, controleer dan die schijf.
   **Gaat het mis?** "Get-BitLockerVolume is not recognized": BitLocker staat niet op deze server. Gebruikt de organisatie een andere versleuteling (bijvoorbeeld van de virtuele schijf), laat die dan bevestigen door de beheerder van de virtualisatie.
2. **Bewaar de back-up van de server versleuteld**, op een plek die even goed beveiligd is als de server zelf, met de mappen `data` en `keys` **samen**. *Waarom:* een back-up bevat dezelfde gegevens als de database, en zonder `keys` zijn het versleutelde SSO-geheim en de sessies niet meer te lezen.
3. **Kijk af en toe de rechten van de datamap na**, bijvoorbeeld na elke updateronde. *Waarom:* de sleutels in `keys` zijn alleen zo veilig als de rechten van die map.
   ```
   .\Install-DeskSlot.ps1 -Verify
   ```
   Verwacht: bij *Rechten datamap* staat **OK**. (Met de hand: `icacls <programmamap>\data`; alleen de app pool, Administrators en SYSTEM.)
4. **Doe één keer een hersteltest met `keys`**: zet een kopie van `data` met `keys` terug op een testserver en log in. *Waarom:* pas dan weet je dat de back-up echt bruikbaar is. De stappen staan in de technische naslag, bij het herstel van een back-up.
   Verwacht: je kunt inloggen en de instellingen (ook SSO) zijn er nog.

## 2. Het serviceaccount maken

**Wie:** AD-beheerder.

De app werkt met een eigen domeinaccount. Daarmee praat hij met Exchange. Het account heeft geen eigen postbus en geen beheerrechten.

**Gaat het mis?** Met de standaardidentiteit van IIS werkt de agendakoppeling niet (de verbindingstest meldt dan geen toegang tot de agenda). Gebruik dus altijd dit serviceaccount of een gMSA.

**Keuze A: een gewoon domeinaccount** (getest).

1. Vul het invulblok in en plak het in PowerShell (met de module ActiveDirectory).
   ```
   $account = '<serviceaccount>'
   $domein  = '<domeinnaam>'
   ```
2. Maak het account. Het wachtwoord heeft minstens 14 tekens; je typt het verborgen in.
   ```
   $p = @{
     Name                 = $account
     SamAccountName       = $account
     UserPrincipalName    = "$account@$domein"
     AccountPassword      = (Read-Host -AsSecureString 'Wachtwoord')
     Enabled              = $true
     PasswordNeverExpires = $true
     CannotChangePassword = $true
     Description          = 'Serviceaccount voor de app DeskSlot'
   }
   New-ADUser @p
   ```
3. Zet het wachtwoord **alleen in de wachtwoordkluis**. Nooit in een bestand, script, ticket of chat.
4. Controleer het account.
   ```
   $props = 'PasswordNeverExpires', 'mail', 'MemberOf'
   Get-ADUser $account -Properties $props |
     Format-List Enabled, PasswordNeverExpires, mail, MemberOf
   ```
   Verwacht: `Enabled : True`, `PasswordNeverExpires : True`, geen `mail`, en bij `MemberOf` niets (alleen *Domain Users*, die staat niet in deze lijst).
5. Kan het wachtwoord van jullie beleid niet "nooit verlopen"? Spreek dan een vaste procedure af om het op tijd te vervangen. Een verlopen wachtwoord stopt de agendakoppeling; na vier uur verschijnt melding 1004 in het Windows-logboek.
6. Noteer de naam voor hoofdstuk 6 in de vorm `<DOMEIN>\<serviceaccount>`, bijvoorbeeld `VOORBEELD\svc-deskslot`.

**Keuze B: een gMSA** (geen wachtwoord om te beheren; nog niet getest).

1. Maak de gMSA en geef de IIS-server het recht het wachtwoord op te halen. De naam van een gMSA heeft hooguit 15 tekens. Is er in het domein nog geen KDS-rootsleutel, dan maakt de AD-beheerder die eerst (`Add-KdsRootKey`).
   ```
   $p = @{
     Name                                       = $account
     DNSHostName                                = "$account.$domein"
     PrincipalsAllowedToRetrieveManagedPassword = '<server>$'
   }
   New-ADServiceAccount @p
   ```
2. Op de IIS-server (met de module ActiveDirectory):
   ```
   Install-ADServiceAccount <serviceaccount>
   Test-ADServiceAccount <serviceaccount>
   ```
   Verwacht: `True`.
3. In hoofdstuk 6 is de identiteit dan `<DOMEIN>\<serviceaccount>$` (met een dollarteken). Het script vraagt dan geen wachtwoord.

**Aanmelden als batchtaak.** IIS start de app als dit account. Beperkt jullie groepsbeleid het recht *Aanmelden als batchtaak* (*Log on as a batch job*), geef het dan op deze server aan het account (of aan de groep *IIS_IUSRS*, die het standaard heeft).

## 3. Het certificaat

**Wie:** serverbeheerder (en de beheerder van de interne CA).

1. Vraag een certificaat aan bij de **interne CA** voor `<hostnaam>`, met de privésleutel in de computeropslag. De makkelijkste weg: `certlm.msc` → *Persoonlijk* → *Certificaten* → *Alle taken* → *Nieuw certificaat aanvragen*, met de hostnaam als algemene naam én als DNS-naam. De uitgebreide uitleg staat in de [technische naslag](TECHNISCHE-NASLAG.md), kopje "Een certificaat voor de site aanvragen".
2. Controleer het certificaat.
   ```
   Get-ChildItem Cert:\LocalMachine\My |
     Format-List Subject, DnsNameList, NotAfter, Thumbprint, HasPrivateKey
   ```
   Verwacht: `<hostnaam>` bij `DnsNameList`, `HasPrivateKey : True`, een datum ver genoeg in de toekomst. Noteer de `Thumbprint` (de vingerafdruk).
3. Controleer dat de keten en de intrekking **zonder internet** te controleren zijn. Exporteer het certificaat (zonder sleutel) naar `C:\temp\site.cer` en draai:
   ```
   certutil -verify -urlfetch C:\temp\site.cer
   ```
   Verwacht: alleen interne adressen, allemaal geslaagd, en op de laatste regel dat de controle gelukt is.

**Gaat het mis?** Ziet `certutil` een internetadres of een time-out, dan heeft het certificaat iets van buiten nodig. Gebruik een certificaat van de interne CA, en zorg dat de CRL- en OCSP-adressen van die CA vanaf de server bereikbaar zijn.

### 3a. De verbinding met TOPdesk

**Wie:** serverbeheerder en het netwerkteam. **Alleen nodig** als jullie de TOPdesk-koppeling gebruiken; anders sla je dit over.

De app vraagt TOPdesk via de API, ook als TOPdesk in de cloud staat. Dat is de enige verbinding van de server naar buiten.

1. Vraag het netwerkteam de firewall open te zetten van `<server>` naar `<topdesk-host>`, TCP 443 (regel 6a van de [Netwerkbenodigheden](NETWERKBENODIGHEDEN.md)). Alleen die host; verder blijft de server zonder internet.
2. Controleer de verbinding.
   ```
   Test-NetConnection <topdesk-host> -Port 443
   ```
   Verwacht: `TcpTestSucceeded : True`.
3. Controleer de keten van het certificaat. *Waarom:* een server zonder internet haalt de basiscertificaten van Windows niet zelf op. Staat het basiscertificaat van de uitgever van TOPdesk er niet, dan weigert de app de verbinding. Plak dit blok (vul eerst de naam in):
   ```
   $h = '<topdesk-host>'
   $tcp = New-Object Net.Sockets.TcpClient($h, 443)
   $cb = [Net.Security.RemoteCertificateValidationCallback]{ $true }
   $ssl = New-Object Net.Security.SslStream($tcp.GetStream(), $false, $cb)
   $ssl.AuthenticateAsClient($h)
   $rc = $ssl.RemoteCertificate
   $c = [Security.Cryptography.X509Certificates.X509Certificate2]::new($rc)
   $ch = [Security.Cryptography.X509Certificates.X509Chain]::new()
   $ch.ChainPolicy.RevocationMode = 'NoCheck'
   $ch.Build($c)
   $ch.ChainElements | ForEach-Object { $_.Certificate.Subject }
   $ch.ChainStatus | ForEach-Object { $_.StatusInformation }
   $ssl.Dispose(); $tcp.Dispose()
   ```
   Verwacht: `True`, daarna de namen van de keten (eerst TOPdesk, als laatste het basiscertificaat) en geen regels met een fout. Het blok leest alleen het certificaat; het stuurt niets naar TOPdesk.

**Gaat het mis?**
- `False` met een regel als "A certificate chain could not be built to a trusted root authority": het basiscertificaat ontbreekt. Haal het op een werkplek met internet op bij de uitgever (de laatste naam in de keten), breng het naar de server en zet het in de opslag van de computer:
  ```
  $f = 'C:\temp\basis.cer'
  Import-Certificate -FilePath $f -CertStoreLocation Cert:\LocalMachine\Root
  ```
  Ontbreekt een tussencertificaat, zet dat dan in `Cert:\LocalMachine\CA`. Draai het blok van stap 3 opnieuw.
- De keten eindigt bij de firewall in plaats van bij een publieke uitgever: de firewall doet TLS-inspectie. Vraag het netwerkteam die verbinding uit te zonderen, of zet het basiscertificaat van de firewall in de opslag.
- `Test-NetConnection` mislukt: de firewall staat nog dicht, of DNS kent `<topdesk-host>` niet.
- De server heeft een IPv6-adres (bijvoorbeeld via Router Advertisement): dan moet IPv6 naar `<topdesk-host>` werken, of de firewall moet het direct weigeren (niet stil laten wegvallen). **Verbinding testen** laat het zien: stap c toont IPv4 en IPv6 apart, en "IPv6 is niet bereikbaar; de app gebruikt IPv4." is goed. Heeft de server zelf geen IPv6-adres, dan geeft Windows geen IPv6-adressen terug en staat bij stap b "IPv6: geen."; ook dat is goed.
- **Verbinding testen** gaat ooit plotseling mis bij stap d, terwijl er niets is veranderd: controleer eerst de keten met het blok van stap 3. Een publieke uitgever (zoals Let's Encrypt) wisselt geregeld van tussen- en basiscertificaten, en een server zonder internet krijgt een nieuw basiscertificaat alleen via Windows Update of WSUS. Zorg dat de basiscertificaten van Windows op de server zo worden bijgehouden.

De app controleert hetzelfde met **Verbinding testen** op de pagina TOPdesk (stap d). Het inrichten van de koppeling in de app staat in de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md), kopje *4c. TOPdesk*.

## 4. IIS en de Hosting Bundle

**Wie:** serverbeheerder.

1. Installeer IIS met *Application Initialization*. Zonder internet geef je de installatiemedia op als bron.
   ```
   $rollen = 'Web-Server', 'Web-AppInit', 'Web-Mgmt-Console'
   Install-WindowsFeature $rollen -Source <bron>
   ```
   Verwacht: `Success : True`.
2. Verwijder **Directory Browsing**. *Waarom:* `Web-Server` installeert dat onderdeel standaard mee, maar de app heeft het niet nodig; minder onderdelen is minder aanvalsoppervlak.
   ```
   Uninstall-WindowsFeature Web-Dir-Browsing
   ```
   Verwacht: `Success : True` en `Restart Needed : Yes`, met de waarschuwing "You must restart this server to finish the removal process." Dat is goed: het verwijderen is pas af na de herstart van stap 3. Was het onderdeel er niet, dan zegt Windows `NoChangeNeeded`; dat is ook goed, en de herstart mag je dan overslaan. De controle van hoofdstuk 7 meldt **LET OP** bij *Directory browsing* zolang het onderdeel nog geïnstalleerd is (ook als de herstart nog niet is gedaan).
3. Herstart de server, vóór je de Hosting Bundle installeert. *Waarom nu:* zo valt de herstart die het verwijderen vraagt, samen met het begin van de installatie, en hoef je later niet nog een keer te herstarten.
   ```
   Restart-Computer
   ```
   Verwacht: de server start opnieuw; meld je daarna weer aan.
4. Haal op een werkplek met internet de **ASP.NET Core Hosting Bundle 10.0** op (bij Microsoft, de pagina van .NET 10, de link *Hosting Bundle*). Neem de nieuwste versie 10.0.x, en nooit een oudere dan de versie waarmee de release is getest. Het bestand heet `dotnet-hosting-<versie>-win.exe` (bijvoorbeeld `dotnet-hosting-10.0.16-win.exe`) en installeert zonder internet. Breng het via het interne kanaal naar de server.
5. Installeer de Hosting Bundle **na** IIS. Was IIS er nog niet, voer de installatie dan opnieuw uit (herstellen).
6. Herstart IIS.
   ```
   net stop was /y
   net start w3svc
   ```
7. Controleer.
   ```
   & "$env:ProgramFiles\dotnet\dotnet.exe" --list-runtimes
   ```
   Verwacht: `Microsoft.AspNetCore.App 10.0.x` en `Microsoft.NETCore.App 10.0.x`.

**De versie van de Hosting Bundle.** Het uitrolscript meldt later onder *Hosting Bundle* bijvoorbeeld "Microsoft.AspNetCore.App 10.0.17 is nieuwer dan de geteste versie 10.0.16; dat is goed." Dat is **goed**: een nieuwere 10.0.x dan de geteste versie mag, en is zelfs beter (beveiligingsupdates). Een probleem is alleen:
- een **oudere** 10.0.x dan de geteste versie: het script stopt met "… is ouder dan de versie waarmee de app is getest (…)". De melding noemt de versie die je nodig hebt en het installatiebestand, en zegt dat er nog niets is gewijzigd;
- **geen** 10.0 (bijvoorbeeld alleen .NET 9 of 11): het script stopt met "De ASP.NET Core Hosting Bundle 10.0 ontbreekt".

Installeer in beide gevallen de nieuwste Hosting Bundle 10.0.x en draai het script opnieuw.

**Gaat het mis?** Het uitrolscript controleert IIS, Application Initialization, de module van ASP.NET Core en de versie zelf, en stopt met de reden. Zet de server niet vol met andere hulpmiddelen: geen .NET SDK, Git of Visual Studio.

## 5. De release op de server krijgen

**Wie:** serverbeheerder.

1. Open op een werkplek met internet `<releasepagina>` in een browser. Je hebt geen account nodig.
2. Kies de versie die je wilt installeren (`<versie>`, meestal de bovenste) en download onder *Assets* deze **zeven bestanden**:

| Bestand | Waarvoor |
|---|---|
| `deskslot-<versie>-<commit>.zip` | De app (dit is `<pakket>`) |
| `deskslot-<versie>-<commit>.zip.sha256` | De controlesommen van de bestanden |
| `Install-DeskSlot.ps1` | Het uitrolscript |
| `DeskSlot.Deploy.psm1` | Hoort bij het uitrolscript |
| `Configure-AdfsDeskSlot.ps1` | Het script voor de ADFS-beheerder (hoofdstuk 9) |
| `DeskSlot.Adfs.psm1` | Hoort bij het ADFS-script |
| `instellingen.voorbeeld.psd1` | Een voorbeeld van een instellingenbestand (hoofdstuk 6, route 2) |

3. Noteer de controlesom van de zip die op de releasepagina of in het `.sha256`-bestand staat.
4. Breng de zeven bestanden via het interne kanaal naar `<installatiemap>` op de server. Geef de twee ADFS-bestanden ook aan de ADFS-beheerder. Zorg dat alleen beheerders in `<installatiemap>` mogen schrijven: het script controleert het pakket en pakt het daarna uit.
5. Open **Windows PowerShell als administrator**, ga naar die map, haal de blokkade van Windows weg en sta scripts toe voor dit venster.
   ```
   Set-Location <installatiemap>
   Get-ChildItem | Unblock-File
   Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
   ```
   Verwacht: geen melding. (Bij de laatste regel kan Windows om een bevestiging vragen; antwoord **J** of **Y**.) Dit geldt alleen voor dit venster; houd het open tot en met hoofdstuk 8.
6. Controleer de controlesom.
   ```
   (Get-FileHash .\<pakket> -Algorithm SHA256).Hash
   ```
   Verwacht: dezelfde waarde als in het `.sha256`-bestand en op de releasepagina.
7. Controleer het pakket (wijzigt niets).
   ```
   .\Install-DeskSlot.ps1 -CheckPackage -Package .\<pakket>
   ```
   Verwacht: onder *Controles vooraf* twee keer **OK** en als laatste regel "Resultaat: geslaagd. Het pakket is in orde." De lijst met bestanden staat in het logbestand (de regel *Logbestand* bovenaan).

## 6. Installeren

**Wie:** serverbeheerder, in het PowerShell-venster uit hoofdstuk 5.

**Het serviceaccount noteer je als `<DOMEIN>\<serviceaccount>`**, bijvoorbeeld `VOORBEELD\svc-deskslot`, en bij een gMSA met een `$` erachter. De vorm met een `@` (zoals `svc-deskslot@example.nl`) werkt **niet**: het script weigert die.

Kies één van de drie routes. Doe altijd eerst een proef met `-WhatIf`: het script toont dan alleen wat het zou doen.

**Route 1, de eenvoudigste: alleen het pakket opgeven en de vragen beantwoorden.**

1. Draai het script met alleen het pakket.
   ```
   .\Install-DeskSlot.ps1 -Package .\<pakket> -WhatIf
   ```
2. Het script vraagt om de **programmamap**, de **hostnaam**, de **identiteit** van de app pool, het **beheernetwerk** en het **certificaat** (kies het nummer uit de lijst). Antwoord met de waarden uit de tabel bovenaan.
   **Let op:** bij de identiteit typ je `<DOMEIN>\<serviceaccount>`. Druk je alleen op Enter, dan krijgt de app de standaardidentiteit van IIS en werkt de agendakoppeling later niet.
3. Verwacht: bovenaan wat het script gaat doen (de versie, de site, het logbestand), de *Controles vooraf* met **OK**, de lijst *Dit gaat er gebeuren:* en als laatste regel "Resultaat: niets gewijzigd (WhatIf)." Draai dan dezelfde regel zonder `-WhatIf` en beantwoord de vragen opnieuw.

**Route 2: een instellingenbestand** (niets te plakken, en herhaalbaar).

1. Open Kladblok, plak dit, vul je waarden in en sla het op als `instellingen.psd1` in `<installatiemap>`. Het bestand staat ook op de releasepagina, als `instellingen.voorbeeld.psd1`: kopieer het naar `instellingen.psd1` en vul je waarden in. Laat een waarde leeg (`''`) als het script ernaar mag vragen. Zet hier **nooit** een wachtwoord in.
   ```
   @{
     Package               = '.\<pakket>'
     ProgramFolder         = '<programmamap>'
     HostName              = '<hostnaam>'
     CertificateThumbprint = '<vingerafdruk uit hoofdstuk 3>'
     AppPoolIdentity       = '<DOMEIN>\<serviceaccount>'
     AdminNetwork          = '<beheernetwerk>'
     AdminUser             = '<eerste-beheerder>'
   }
   ```
2. Draai het script eerst als proef, daarna echt.
   ```
   .\Install-DeskSlot.ps1 -SettingsFile .\instellingen.psd1 -WhatIf
   .\Install-DeskSlot.ps1 -SettingsFile .\instellingen.psd1
   ```
   Verwacht: bij de proef bovenaan de regel *Instellingen* met het bestand en de namen die het heeft gebruikt. Een waarde die je ook op de opdrachtregel zet, gaat voor op het bestand.

**Route 3: een invulblok in PowerShell.**

1. Plak dit in Kladblok, vul je waarden in en plak het in PowerShell.
   ```
   $p = @{
     Package               = '.\<pakket>'
     ProgramFolder         = '<programmamap>'
     HostName              = '<hostnaam>'
     CertificateThumbprint = '<vingerafdruk uit hoofdstuk 3>'
     AppPoolIdentity       = '<DOMEIN>\<serviceaccount>'
     AdminNetwork          = '<beheernetwerk>'
     AdminUser             = '<eerste-beheerder>'
   }
   ```
2. Draai het script eerst als proef, daarna echt.
   ```
   .\Install-DeskSlot.ps1 @p -WhatIf
   .\Install-DeskSlot.ps1 @p
   ```

**Wat er daarna gebeurt (alle routes).**

1. Het script doet eerst **alle controles** en stelt **alle vragen**: de waarden die nog ontbreken, het **wachtwoord van het serviceaccount** (verborgen; niet bij een gMSA; het komt alleen versleuteld in IIS, niet in een bestand of log) en de **gebruikersnaam van de eerste beheerder**.
2. Daarna toont het de lijst *Dit gaat er gebeuren:* met alleen wat echt verandert, en vraagt één keer `Doorgaan? (J/N):`. Typ **J** en Enter. Al het andere (ook alleen Enter) stopt met "Niet bevestigd. Er is niets gewijzigd."
3. Het script voert de stappen uit, elk op één regel met **OK** (groen), **LET OP** (geel), **OVERGESLAGEN** (geel) of **MISLUKT** (rood). Bij de eerste beheerder vraagt de app zelf het **wachtwoord**: minstens 14 tekens, twee keer. Bewaar het in de wachtwoordkluis; het is de noodtoegang.
4. Het script maakt de mappen, zet strenge rechten, maakt de app pool en de site (alleen https), stelt de IP-beperking voor lokaal inloggen in op `<beheernetwerk>`, start de app en draait de controles van hoofdstuk 7.

Zo ziet het eruit (ingekort):
```
DeskSlot installeren
  Versie       : <versie> (<commit>)
  Site         : DeskSlot (https://<hostnaam>)
  Programmamap : <programmamap>
  Logbestand   : <programmamap>\logs\uitrolscript-<datum>.log

Dit gaat er gebeuren:
  1. Mappen maken
  2. Programmabestanden van versie <versie> kopiëren
  (enzovoort)

Doorgaan? (J/N): J

[ 1/11] Mappen maken ................................ OK
(enzovoort)
[11/11] Controleren met de controles van -Verify .... OK

Resultaat: geslaagd. DeskSlot draait nu versie <versie>.
Nog doen met de hand: de recycle-proef (...).
```

Verwacht:
- Als laatste "Resultaat: geslaagd." en de regel **Nog doen met de hand: de recycle-proef**: dat is hoofdstuk 7, stap 2. Gaf een stap **LET OP**, dan noemt de eindregel dat: "Resultaat: geslaagd (1 keer LET OP). …"; de reden staat onder die stap.
- Details (de mappen, de uitvoer van icacls, de instellingen van IIS) staan **alleen in het logbestand**, niet op het scherm.
- De app pool krijgt vanzelf **precies één werkproces** (*Maximum Worker Processes* = 1) en **geen overlappende recycle** (*Disable Overlapped Recycle* = True). Waarom: de app bewaakt het aantal plekken alleen binnen één proces; twee processen tegelijk kunnen dezelfde plek twee keer vergeven.
- Draai je dezelfde opdracht later nog een keer, dan zegt het script "Er is niets te wijzigen." en vraagt het niets.

**Zonder vraag, of een vraag per stap.**
- `-Yes`: geen vraag, voor een herhaalbare of geplande uitvoer. Zet het achter de opdracht, bijvoorbeeld `.\Install-DeskSlot.ps1 -SettingsFile .\instellingen.psd1 -Yes`. Verwacht: geen regel `Doorgaan?`, meteen de stappen. (`-Confirm:$false` betekent hetzelfde.)
- `-Confirm`: een vraag vóór elke stap die iets wijzigt, bijvoorbeeld `[3/6] App pool stoppen. Doorgaan? (J/N):`. De stap *Controleren met de controles van -Verify* leest alleen en vraagt niets. Een N stopt bij die stap; wat ervoor is gedaan, blijft gedaan.
- **Gaat het mis?** "Er kan niet om een bevestiging worden gevraagd (geen interactieve sessie)": het script draait zonder iemand die kan antwoorden (bijvoorbeeld als geplande taak). Gebruik `-Yes`. "Kies -Yes … of -Confirm …, niet allebei": laat een van de twee weg.

**Gaat het mis?**
- Een controle vooraf is **MISLUKT**: de reden staat eronder, de laatste regel is "Resultaat: mislukt; er is niets gewijzigd." Los de reden op en draai dezelfde opdracht opnieuw.
- Een stap is **MISLUKT**: de reden en wat je kunt doen staan eronder, en de laatste regel noemt het logbestand met de details. Draai dezelfde opdracht opnieuw: het script slaat over wat al goed staat.
- "A positional parameter cannot be found that accepts argument …": je hebt een parameter zonder streepje ingetypt (bijvoorbeeld `ProgramFolder` in plaats van `-ProgramFolder`). Kopieer de opdracht opnieuw, of gebruik route 2.
- "Het pakket bestaat niet": geef de volledige naam met `.zip`, en draai het script in `<installatiemap>`.
- De identiteit wordt geweigerd ("gebruik ApplicationPoolIdentity, DOMEIN\account of DOMEIN\gmsa$"): gebruik de vorm `<DOMEIN>\<serviceaccount>`, niet de vorm met een `@`.
- Het instellingenbestand wordt geweigerd: de melding zegt waarom (bestaat niet, geen geldig bestand, of een onbekende naam). Vergelijk met het voorbeeld hierboven; elke waarde staat tussen enkele aanhalingstekens.
- Het wachtwoord van de eerste beheerder wordt geweigerd (te kort, niet gelijk, te eenvoudig): het script vraagt het opnieuw, hooguit drie keer. Lukt het niet, dan draai je het script later opnieuw met `-AdminUser <eerste-beheerder>`.
- Het logbestand van het script staat in `<programmamap>\logs`, met `uitrolscript-` en de datum in de naam.

## 7. Controleren

**Wie:** serverbeheerder.

1. Draai de controle. Ze wijzigt niets.
   ```
   .\Install-DeskSlot.ps1 -Verify
   ```
   Verwacht: twintig regels **OK** en als laatste "Resultaat: geslaagd (20 van 20)." Bij **LET OP** staat de reden eronder; het resultaat blijft geslaagd (bijvoorbeeld "Resultaat: geslaagd (19 van 20 OK, 1 keer LET OP)."). Bij **MISLUKT** staat de reden eronder en is de afsluitcode 2.

| Controle | Wat wordt gecontroleerd | Als het mislukt |
|---|---|---|
| Versie | De versie en commit van het pakket | Het pakket is niet goed gekopieerd: draai de installatie opnieuw |
| App pool | Geen beheerde code, altijd aan, één werkproces, geen overlappende recycle, de juiste identiteit, gestart | Draai de installatie opnieuw; die zet de instellingen terug |
| Site | Het pad, *preloadEnabled* aan, gestart | Start de site in IIS-beheer of draai de installatie opnieuw |
| Bindings | Alleen https op `<hostnaam>` met SNI, geen http | Verwijder een extra binding in IIS-beheer |
| Certificaat | Geldig, de juiste naam, keten en intrekking te controleren | Zie hoofdstuk 3 |
| Rechten programmamap | Alleen lezen voor de app pool | Draai de installatie opnieuw |
| Rechten datamap | Wijzigen voor de app pool; geen andere accounts dan Administrators en SYSTEM | Draai de installatie opnieuw |
| Rechten logmap | Wijzigen voor de app pool | Draai de installatie opnieuw |
| Https | De site antwoordt op deze server met een vertrouwd certificaat en een HSTS-kop | Kijk bij Certificaat en Opstartfouten |
| Beveiligingskoppen | Hetzelfde antwoord heeft alle beveiligingskoppen van de app met de juiste waarde, de afgedwongen CSP (niet alleen melden) en geen `Server:` of `X-Powered-By:` | De reden noemt de kop. Een `Server:`- of `X-Powered-By:`-kop: de `web.config` in de programmamap is vervangen of aangepast; draai de installatie opnieuw met `-Update` en hetzelfde pakket |
| Gezondheid | `https://<hostnaam>/health` geeft `ok` | De app kan de database of de datamap niet gebruiken: kijk bij Rechten en Opstartfouten |
| Gebeurtenisbron | De bron *DeskSlot* in het Windows-logboek bestaat | Draai de installatie opnieuw |
| Opstartfouten | Geen startfouten van de app in het Windows-logboek | De oorzaak staat in de melding; vaak de Hosting Bundle of de rechten |
| Sleutels | Er staan sleutels in de map `keys` | De app is nog niet gestart: open de site één keer en draai de controle opnieuw |
| Eén proces | Er draait precies één werkproces | Stop een losse kopie van de app; zie de app pool |
| Licenties | De licentie van het lettertype staat in de programmamap | Het pakket is niet compleet: kopieer het opnieuw |
| Database | De commando's van de app gebruiken dezelfde database als de site | Controleer de datamap |
| IP-beperking | Er is een beperking voor lokaal inloggen | Zie hoofdstuk 8 |
| Application Initialization | Het onderdeel van IIS is geïnstalleerd | Zie hoofdstuk 4 |
| Directory browsing | Staat uit voor de site; **LET OP** als het onderdeel *Web-Dir-Browsing* nog geïnstalleerd is | Hoofdstuk 4, stap 2 en 3 (verwijderen en daarna de server herstarten). Staat het **aan** (MISLUKT): zet het uit in IIS-beheer (*Directory Browsing*, *Disable*) en verwijder het onderdeel |

2. **Ingelogd blijven na een recycle.** Het script noemt deze controle na een eerste installatie op de laatste regel ("Nog doen met de hand: de recycle-proef"), maar doet haar niet zelf. Ze bewijst dat de sleutels van de app goed bewaard blijven.
   1. Log in op `https://<hostnaam>/admin/` als `<eerste-beheerder>` (hoofdstuk 8, stap 1).
   2. Recycle de app pool, in het PowerShell-venster op de server:
      ```
      Import-Module IISAdministration
      $pools = (Get-IISServerManager).ApplicationPools
      $pools['DeskSlot'].Recycle()
      ```
   3. Ververs de pagina in de browser.

   Verwacht: je bent nog aangemeld.

   Zolang SSO nog niet is ingericht (hoofdstuk 9), kun je alleen als beheerder inloggen; de gebruikerspagina werkt pas na hoofdstuk 9. Doe deze controle met de gebruikerskant daarom later nog een keer.

## 8. Eerste keer inloggen

**Wie:** applicatiebeheerder, op een werkplek in `<beheernetwerk>`.

1. Open `https://<hostnaam>/admin/` en log in met `<eerste-beheerder>` en het wachtwoord uit hoofdstuk 6.
   Verwacht: de app vraagt een nieuw wachtwoord. Kies er een en zet het in de wachtwoordkluis. Later wijzig je het met de knop **Wachtwoord wijzigen** in de kopbalk.
2. Ga in het menu links naar **Instellingen** (tabblad **Algemeen**) en vul de **organisatienaam** en de **tijdzone** in. Klik op **Opslaan**.
3. Kijk op hetzelfde tabblad bij *Je bent nu verbonden vanaf*. Verwacht: het adres van jouw werkplek, binnen `<beheernetwerk>`.

**De IP-beperking.** Lokaal inloggen en de rechten van beheerders en baliemedewerkers werken alleen vanaf `<beheernetwerk>`. Gewone gebruikers die een afspraak maken, worden niet beperkt. Komen gebruikers via een ZTNA-firewall of een proxy, dan ziet de app voor hen allemaal het adres van die firewall of proxy. Laat beheerders en baliemedewerkers daarom werken via vaste beheerwerkplekken of beheerservers die rechtstreeks bij de server komen, en zet alleen die adressen in de IP-beperking, nooit het adres van de firewall of proxy.

**Gaat het mis?**
- "Lokaal inloggen is vanaf dit netwerk niet toegestaan": je werkplek valt buiten `<beheernetwerk>`. Komt je werkplek via een ZTNA-firewall of proxy binnen, dan ziet de app het adres van de firewall; werk vanaf een beheerwerkplek of beheerserver die rechtstreeks bij de server komt. Zie de [Netwerkbenodigheden](NETWERKBENODIGHEDEN.md).
- Toon de beperking op de server (in `<programmamap>`, als administrator):
  ```
  .\DeskSlot.Web.exe --show-ip-restriction
  ```
- Heb je jezelf buitengesloten, zet de beperking dan uit en stel hem daarna op de pagina Instellingen (tabblad Algemeen) opnieuw in:
  ```
  .\DeskSlot.Web.exe --reset-ip-restriction
  ```
- Geen eerste beheerder, of het wachtwoord kwijt? Maak er een (of zet het wachtwoord opnieuw):
  ```
  .\DeskSlot.Web.exe --create-admin <eerste-beheerder>
  ```

## 9. Inloggen met SSO

**Wie:** ADFS-beheerder (bij ADFS) en applicatiebeheerder (in de app).

Gebruikers loggen in met SSO (OpenID Connect). De lokale beheerder blijft de noodtoegang.

1. De ADFS-beheerder volgt de [ADFS-handleiding](INSTRUCTIES-ADFS.md), het liefst met het ADFS-script uit hoofdstuk 5. De twee adressen die hij nodig heeft:
   - het terugkeeradres: `https://<hostnaam>/signin-oidc`
   - het adres na afmelden: `https://<hostnaam>/`
2. Hij geeft drie gegevens terug: het **adres van de aanbieder**, de **client-ID** en het **clientgeheim** (dit laatste alleen via de wachtwoordkluis).
3. De applicatiebeheerder vult op de pagina **SSO**, tabblad **Verbinding**, de drie gegevens in en klikt **Opslaan**; op het tabblad **Claims** de namen van de claims (die staan in de ADFS-handleiding) en weer **Opslaan**. Daarna klikt hij op het tabblad **Verbinding** op **Verbinding testen**.
   Verwacht: de stappen zijn *Gelukt*. Bij ADFS meldt de stap over PKCE alleen *Let op*; dat is normaal.
4. Zet **SSO aan** en klik **Opslaan** op het tabblad **Verbinding**.
5. Open in een InPrivate-venster `https://<hostnaam>/` en kies **Aanmelden met SSO**.
   Verwacht: na het aanmelden zie je de tegels.

Entra ID werkt op dezelfde manier, maar is nog niet getest.

**Gaat het mis?** De meest voorkomende oorzaak is een ander adres dan `<hostnaam>`: de terugkeeradressen bij de aanbieder moeten precies `https://<hostnaam>/signin-oidc` en `https://<hostnaam>/` zijn.

## 10. Klaar

De app draait en je kunt inloggen. Ga verder met de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md): daar staat wat je in de app instelt (diensten, Exchange, back-up) en wat je regelt voordat de Servicedesk ermee gaat werken.

## Zo update je later

**Wie:** serverbeheerder.

1. Haal de nieuwe versie op zoals in hoofdstuk 5 (stap 1 tot en met 6), in `<installatiemap>`.
2. Kijk of de Hosting Bundle nog nieuw genoeg is.
   ```
   .\Install-DeskSlot.ps1 -CheckPackage -Package .\<pakket>
   ```
   Verwacht: onder *Controles vooraf* bij *Hosting Bundle* **OK** en als laatste "Resultaat: geslaagd. Het pakket is in orde."
   **Gaat het mis?** Staat er bij *Hosting Bundle* **LET OP** met "… is ouder dan de versie waarmee de app is getest", installeer dan eerst die Hosting Bundle of een nieuwere (hoofdstuk 4, stap 4 tot en met 7). Doe je dat niet, dan stopt `-Update` met dezelfde melding, vóór er iets verandert.
3. Werk bij. Kijk eerst met `-WhatIf` wat er gaat gebeuren; dat verandert niets.
   ```
   .\Install-DeskSlot.ps1 -Update -Package .\<pakket> -WhatIf
   .\Install-DeskSlot.ps1 -Update -Package .\<pakket>
   ```
   Het script toont de huidige en de nieuwe versie, de lijst met stappen en vraagt `Doorgaan? (J/N):`. Typ **J**. Het stopt de app pool, maakt een kopie van de programmamap en van de database (in `data\backup`, met `app-before-update-` in de naam), zet de nieuwe bestanden neer, start de app weer, draait de controles van hoofdstuk 7 en ruimt daarna de kopie van de programmamap op. De site is daarbij even niet bereikbaar.
   ```
   DeskSlot bijwerken
     Huidige versie : <oude versie> (<commit>)
     Nieuwe versie  : <versie> (<commit>)
     Site           : DeskSlot (https://<hostnaam>)
     Logbestand     : <programmamap>\logs\uitrolscript-update-<datum>.log
   (de controles en de lijst)
   [1/6] App pool stoppen .............................. OK
   (enzovoort)
   Resultaat: geslaagd. DeskSlot draait nu versie <versie>.
   ```
   Verwacht: zes regels **OK** en "Resultaat: geslaagd." Geeft een stap **LET OP** (bijvoorbeeld *Directory browsing* bij de controles), dan staat er "Resultaat: geslaagd (1 keer LET OP). …", met de reden onder die stap. Draai je `-Update` nog een keer met hetzelfde pakket, dan staat onder *Bestaande installatie* "Versie … staat er al" en zegt het script "Er is niets te wijzigen.", zonder vraag en met afsluitcode 0.
4. Controleer.
   ```
   .\Install-DeskSlot.ps1 -Verify
   ```
   Verwacht: "Resultaat: geslaagd (20 van 20)."
   Let op: ga je terug naar een versie waarin het webadres van de app nog op de pagina Agenda en e-mail stond, dan is het webadres daarna leeg. Vul het dan opnieuw in op Agenda en e-mail › Verbinding.

**Gaat het mis?** Een stap is **MISLUKT**: de reden staat eronder en de laatste regel noemt het logbestand. Is de app pool al gestopt, dan zegt de regel onder de stap wat je doet. Werkt de nieuwe versie niet, ga dan terug naar de vorige versie (hieronder).

**Terug naar de vorige versie.** De kopie van de vorige versie staat in `<programmamap>-vorige` (het script ruimt hem alleen op als de nieuwe versie werkt). De opdrachten met de echte paden staan ook in het logbestand van de update.
1. Stop de app pool, zet de vorige versie terug en start de app pool weer:
   ```
   $prog = '<programmamap>'
   $appcmd = "$env:windir\System32\inetsrv\appcmd.exe"
   & $appcmd stop apppool /apppool.name:DeskSlot
   robocopy "$prog-vorige" $prog /E /XD data logs
   & $appcmd start apppool /apppool.name:DeskSlot
   ```
   Verwacht: robocopy eindigt zonder `ERROR`; afsluitcode van robocopy kleiner dan 8.
2. Alleen als de nieuwe versie de database heeft bijgewerkt (er staat dan een `app-before-migration-…` van vandaag in `data\backup`): zet ook de kopie van de database terug, met de app pool gestopt. Wat sinds de update is ingevoerd, gaat dan verloren. De stappen staan in de technische naslag, bij het herstel van een back-up.
3. Controleer met `.\Install-DeskSlot.ps1 -Verify`.

Doe een update niet tijdens een actie.

## Zo verwijder je alles

**Wie:** serverbeheerder, in een venster zoals in hoofdstuk 5, stap 5.

**Let op:** het script verwijdert nooit gegevens. Verwijder je daarna zelf de datamap (stap 3), dan zijn de database en de sleutels voorgoed weg. Dat kun je niet terugdraaien.

1. Verwijder de site en de app pool.
   ```
   .\Install-DeskSlot.ps1 -Remove
   ```
   Wil je ook de programmabestanden weg, zet er dan `-RemoveProgramFiles` achter. Het script vraagt dat twee keer.
   ```
   .\Install-DeskSlot.ps1 -Remove -RemoveProgramFiles
   ```
   Verwacht: de lijst met wat er wordt verwijderd en één vraag `Doorgaan? (J/N):`; met `-RemoveProgramFiles` vraagt het script tijdens die stap een **tweede bevestiging** (ook J/N). Aan het eind "Resultaat: geslaagd." en de regel "Blijven staan (het script verwijdert nooit gegevens)" met de datamap en de logmap.
2. Lees de tabel hieronder. Dit blijft altijd staan, ook met `-RemoveProgramFiles`. De map `<programmamap>` zelf blijft ook staan, want de datamap en de logmap staan er standaard in.

| Wat | Waarom het blijft | Zo verwijder je het |
|---|---|---|
| De database (de datamap, standaard `<programmamap>\data`) | Bevat alle afspraken en instellingen. Het script verwijdert nooit gegevens | De map verwijderen (stap 3) |
| De back-ups (map `backup` in de datamap) | Bevatten dezelfde gegevens als de database | Gaan mee met de datamap |
| De sleutels (map `keys` in de datamap) | Nodig om versleutelde instellingen (zoals het SSO-geheim) en sessies te lezen. Ze horen bij de database | Gaan mee met de datamap. Bewaar of verwijder de database en de sleutels altijd samen |
| De logs (de logmap, standaard `<programmamap>\logs`) | Kunnen nog nodig zijn voor onderzoek | De map verwijderen (stap 3) |
| De gebeurtenisbron *DeskSlot* in het logboek *Toepassing* | Verwijderen is een bewuste handeling | Met een opdracht (stap 4) |
| Het certificaat van de site | Het script heeft het niet gemaakt. Alleen een testcertificaat van het script zelf biedt `-Remove` aan om te verwijderen | Met `certlm.msc` (stap 5) |

3. **Let op: dit kun je niet terugdraaien.** Verwijder je de datamap, dan zijn de database, de back-ups en de sleutels weg. Kopieer de datamap eerst naar een andere plek als je de gegevens nog nodig kunt hebben. Vul de mappen in (heb je bij de installatie een aparte datamap of logmap gekozen, vul dan die in):
   ```
   $prog = '<programmamap>'
   $data = "$prog\data"
   $logs = "$prog\logs"
   ```
   Verwijder daarna de mappen:
   ```
   Remove-Item -LiteralPath $data -Recurse -Force
   Remove-Item -LiteralPath $logs -Recurse -Force
   ```
   Heb je ook `-RemoveProgramFiles` gebruikt, dan is `<programmamap>` nu leeg. Verwijder die dan ook:
   ```
   Remove-Item -LiteralPath $prog -Recurse -Force
   ```
   Controleer:
   ```
   Test-Path -LiteralPath $data
   Test-Path -LiteralPath $logs
   ```
   Verwacht: twee keer `False`.

   Gaat het mis? Een melding dat een bestand in gebruik is: de app draait nog. Doe eerst stap 1. Een melding over toegang: start PowerShell als administrator.
4. Verwijder de gebeurtenisbron. Doe dat alleen als je de oude meldingen in het logboek niet meer nodig hebt.
   ```
   Remove-EventLog -Source DeskSlot
   [System.Diagnostics.EventLog]::SourceExists('DeskSlot')
   ```
   Verwacht: de eerste regel geeft geen uitvoer, de tweede geeft `False`.

   Gaat het mis? Een melding dat de bron niet bestaat: die was al weg, je hoeft niets te doen. Een melding over toegang: start PowerShell als administrator.
5. Verwijder het certificaat alleen als niets anders het gebruikt. Open `certlm.msc`, ga naar *Persoonlijk*, *Certificaten*, kies het certificaat van `<hostnaam>` en kies *Verwijderen*.
   Verwacht: het certificaat staat niet meer in de lijst.

## Meest voorkomende fouten

| Wat je ziet | Oorzaak | Oplossing |
|---|---|---|
| Het script start niet ("cannot be loaded") | De bestanden zijn geblokkeerd, of scripts zijn in dit venster niet toegestaan | De drie regels van hoofdstuk 5, stap 5 |
| "Start dit script met Windows PowerShell 5.1" | Gestart in PowerShell 7 | Open *Windows PowerShell* (niet *PowerShell 7*) |
| "A positional parameter cannot be found …" | Een parameter zonder streepje | Kopieer de opdracht opnieuw, of gebruik het instellingenbestand (hoofdstuk 6, route 2) |
| De identiteit wordt geweigerd | De vorm met `@` gebruikt | Gebruik `<DOMEIN>\<serviceaccount>` (bij een gMSA met `$`) |
| "Het account is niet gevonden in het domein" | Een typefout of de server ziet het domein niet | Controleer `<DOMEIN>\<serviceaccount>` |
| "… is ouder dan de versie waarmee de app is getest" | Een te oude Hosting Bundle | Installeer de versie uit de melding of een nieuwere 10.0.x (hoofdstuk 4) en draai het script opnieuw; er is nog niets gewijzigd |
| "De ASP.NET Core Module V2 ontbreekt" | De Hosting Bundle ontbreekt of is vóór IIS geïnstalleerd | Installeer of herstel de Hosting Bundle (hoofdstuk 4) |
| Het certificaat staat niet in de lijst of wordt geweigerd | Geen sleutel, een andere naam, of de keten is niet te controleren | Zie hoofdstuk 3 |
| De browser waarschuwt voor het certificaat | De werkplek vertrouwt de interne CA niet, of je gebruikt een andere naam | Gebruik `https://<hostnaam>/`; de root van de interne CA staat op de werkplekken |
| "Niet bevestigd. Er is niets gewijzigd." | Op de vraag `Doorgaan? (J/N):` niet met J geantwoord | Draai de opdracht opnieuw en typ **J** |
| "Er kan niet om een bevestiging worden gevraagd (geen interactieve sessie)" | Het script draait zonder iemand die kan antwoorden | Zet `-Yes` achter de opdracht |
| `-Verify`: *Directory browsing* LET OP | Het onderdeel *Web-Dir-Browsing* van IIS staat er nog, of het is verwijderd en de server is nog niet herstart | `Uninstall-WindowsFeature Web-Dir-Browsing` en daarna de server herstarten (hoofdstuk 4, stap 2 en 3); het script zegt het ook in de regel onder LET OP |
| `-Verify`: *App pool* of *Eén proces* MISLUKT | Meer dan één werkproces of een overlappende recycle | Draai de installatie opnieuw; die zet *Maximum Worker Processes* op 1 en *Disable Overlapped Recycle* op True |
| De agenda geeft geen toegang (later, bij de verbindingstest) | De app pool draait niet als het serviceaccount (bijvoorbeeld Enter gedrukt bij de identiteit) | Draai de installatie opnieuw met `-AppPoolIdentity` en `<DOMEIN>\<serviceaccount>` |
| Na een tijd werkt de agenda niet meer, melding 1004 | Het wachtwoord van het serviceaccount is verlopen of gewijzigd | Zet het nieuwe wachtwoord: draai de installatie opnieuw met dezelfde identiteit |
| Je komt niet meer in het beheer, "Lokaal inloggen is vanaf dit netwerk niet toegestaan" | De IP-beperking op de pagina Instellingen sluit je eigen werkplek uit | Zet de beperking uit op de server (in `<programmamap>`, als administrator) met `.\DeskSlot.Web.exe --reset-ip-restriction` en stel hem daarna opnieuw in (hoofdstuk 8) |

## Meer weten

- De verbindingen voor het netwerkteam: [Netwerkbenodigheden](NETWERKBENODIGHEDEN.md).
- Inrichten en overdragen: [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md).
- ADFS: de [ADFS-handleiding](INSTRUCTIES-ADFS.md).
- Alle technische details (ook een pakket zelf bouwen, de installatie met de hand, back-up en herstel): de [technische naslag](TECHNISCHE-NASLAG.md).
