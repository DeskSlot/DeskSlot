# Technische naslag

> **Voor wie is dit document?** Dit is het document voor **ontwikkelaars** (de ontwikkel-VM, .NET, Git, tests) en de **technische naslag** voor de server (sectie 8). Ben je beheerder en wil je de app installeren of inrichten, begin dan met de handleidingen:
> - [Handleiding installatie](HANDLEIDING-INSTALLATIE.md): van een Windows Server tot een werkende installatie waarop je kunt inloggen;
> - [Netwerkbenodigheden](NETWERKBENODIGHEDEN.md): de verbindingen en poorten voor het netwerkteam;
> - [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md): wat je in de app instelt en regelt voordat de Servicedesk ermee werkt.

Alles hieronder is gratis. Doe het in de VM waarin je gaat ontwikkelen (Windows of Ubuntu). De commando's werken in PowerShell (Windows) en in een terminal (Ubuntu).

---

## 1. .NET SDK en Visual Studio Code

**.NET SDK 10 (LTS)**
1. Ga naar https://dotnet.microsoft.com/download en kies **.NET 10 SDK** voor jouw besturingssysteem. Installeer met de standaardkeuzes.
2. Controleer: open een nieuwe terminal en typ `dotnet --version`. Er moet een versie `10.x` verschijnen.
3. De .NET-versie van het project staat op één plek, in `Directory.Build.props`: `TargetFramework` is `net10.0` en `EfCoreVersion` (de versie van EF Core) is `10.0.16`; EF Core 10 hoort bij .NET 10. Andere .NET-versies zijn niet getest; gebruik .NET 10.

**Visual Studio Code**
1. Download via https://code.visualstudio.com en installeer.
2. Open VS Code, ga naar Extensions (Ctrl+Shift+X) en installeer **"C#"** van Microsoft (id `ms-dotnettools.csharp`).
3. Installeer **niet** "C# Dev Kit": die is voor professioneel gebruik in een organisatie niet gratis (hij vraagt een Visual Studio-licentie). De gewone "C#"-extensie is voldoende.
4. Open de projectmap via *File > Open Folder*.

---

## 2. Git en GitHub (eerste keer)

**Git installeren**
1. Download Git van https://git-scm.com (Windows: "Git for Windows"). Kies bij de installatie: editor = Visual Studio Code, standaardnaam hoofdbranch = **main**, PATH = aanbevolen optie.
2. Controleer met `git --version`.
3. Stel je naam in (eenmalig):
   ```
   git config --global user.name "Jouw Naam"
   git config --global user.email "jij@voorbeeld.nl"
   ```

**GitHub-account en privé-repository**
1. Maak een account op https://github.com (gratis). Zet direct **tweestapsverificatie** aan (Settings > Password and authentication).
2. Klik rechtsboven op **+** > **New repository**. Naam: `deskslot`. Kies **Private**. Vink *geen* README, .gitignore of licentie aan (die zitten al in het project). Klik *Create repository*.
3. Ga in de terminal naar de projectmap (de map met dit bestand en `Directory.Build.props`) en voer uit:
   ```
   git init -b main
   git add .
   git commit -m "Eerste versie: stap 1 en 2"
   git remote add origin https://github.com/JOUW-GEBRUIKERSNAAM/deskslot.git
   git push -u origin main
   ```
4. Bij de eerste `git push` opent een venster of de browser om in te loggen bij GitHub (Git Credential Manager). Log in; daarna onthoudt Git dit.

**Dagelijks gebruik**
```
git status                      # wat is er veranderd?
git add .                       # alles klaarzetten
git commit -m "korte omschrijving"
git push                        # naar GitHub sturen
```
**Een eerdere stand bekijken of terughalen**
- Wat er eerder was: `git log --oneline` toont de vastgelegde stappen met hun code (bijv. `550f96b`).
- Een oud bestand bekijken zonder iets te veranderen: `git show <code>:README.md`.
- Verder werken vanaf een eerdere stand: maak daar een **nieuwe branch** van, `git switch -c probeer-oud <code>`. Je oude werk op `main` blijft dan onaangeroerd. Terug naar de gewone stand met `git switch main`.
- Gebruik **niet** `git checkout <code>` zonder branch: dan sta je in een toestand zonder branch ("detached HEAD"), waarin wijzigingen makkelijk zoekraken. Ben je daar toch beland, ga dan terug met `git switch main`.
- Twijfel je, vraag dan eerst hulp voordat je iets terugzet.

**Let op, vooral omdat je voor je werk bouwt**
- Zet geen echte gegevens van je organisatie in de repository: geen echte hostnamen, wachtwoorden, client-secrets, TOPdesk-exports of namen van medewerkers.
- Het `.gitignore` sluit de database (`data/`, `*.db`) en `appsettings.Production.json` al uit. Controleer met `git status` dat die er niet bij staan voordat je pusht.
- Controleer of je organisatie het goed vindt dat je dit thuis bouwt en op GitHub zet.

---

## 3. DB Browser for SQLite (database bekijken)

1. Download via https://sqlitebrowser.org/dl/ en installeer.
2. Start de applicatie minstens één keer (zie 7), zodat `src/DeskSlot.Web/data/app.db` bestaat.
3. In DB Browser: *Open Database* en kies dat bestand. Kies **Read Only**, zodat je niets per ongeluk wijzigt terwijl de app draait.
4. Tabellen (tab *Browse Data*): `Services` (diensten), `Reservations` (afspraken), `Holds` (tijdelijk vastgehouden sloten), `Settings` (instellingen en teksten, als JSON), `CapacityOverrides` (afwijkend aantal plekken), `LocalUsers` (lokale accounts) en `AuditLog`. De keuzelijst bij *Table* toont altijd alle tabellen.

---

## 4. Playwright (schermtests)

Playwright komt met het project mee (NuGet-pakket); je hoeft alleen eenmalig de browser te installeren.

1. Installeer **PowerShell 7** (Windows: `winget install Microsoft.PowerShell`; Ubuntu: zie https://learn.microsoft.com/powershell). Het commando heet `pwsh`.
2. Bouw het testproject: `dotnet build tests/DeskSlot.UiTests`
3. Installeer de browser (eenmalig):
   ```
   pwsh tests/DeskSlot.UiTests/bin/Debug/net10.0/playwright.ps1 install chromium
   ```
4. Start de app in een eerste terminal: `dotnet run --project src/DeskSlot.Web`
5. In een tweede terminal (Windows PowerShell):
   ```
   $env:DESKSLOT_URL = "http://localhost:5080"
   dotnet test tests/DeskSlot.UiTests
   ```
   Ubuntu: `DESKSLOT_URL=http://localhost:5080 dotnet test tests/DeskSlot.UiTests`
6. De screenshots staan daarna in `tests/DeskSlot.UiTests/bin/Debug/net10.0/screenshots/`. Zonder `DESKSLOT_URL` doet de test niets.
7. De test boekt een testafspraak. Wil je opnieuw beginnen, stop de app en verwijder (of hernoem) `src/DeskSlot.Web/data/app.db` **samen met** `app.db-wal` en `app.db-shm` als die er staan; een achtergebleven `-wal`-bestand kan de nieuwe database beschadigen. Hoe je ze samen hernoemt, staat in de README (onder "Starten"). **Let op:** daarmee verdwijnt álles uit de database, ook je lokale beheerder, de instellingen (organisatienaam, tijdzone, IP-ranges), de regels, je eigen diensten en de teksten van de startpagina. Maak daarna eerst weer een beheerder aan met `dotnet run -- --create-admin <naam>` (in `src\DeskSlot.Web`). Bewaar desgewenst eerst een kopie van `app.db`.

---

## 4a. Hulpprogramma's voor ontwikkeling (alleen op de ontwikkel-VM)

Bij het ontwikkelen worden een paar losse programma's gebruikt. Ze horen **alleen** op de ontwikkel-VM: niet in de app, niet in Git en niet op de server. Ze staan daarom niet in THIRD-PARTY.md (dat gaat over onderdelen in de app of de repository). Installeren met winget, de pakketbeheerder van Windows (PowerShell, op de VM):

| Programma | Waarvoor | Installeren | Controleren |
|---|---|---|---|
| **Poppler** (25.07.0) | PDF's lezen: pagina's als afbeelding bekijken (`pdftoppm`) en tekst doorzoeken (`pdftotext`), bijvoorbeeld de PDF-versies van FO en TO controleren | `winget install --id oschwartz10612.Poppler -e` | `pdftoppm -v` toont `pdftoppm version 25.07.0` |
| **sqlite3** (3.53.4) | Een (test)database op de opdrachtregel bekijken of vullen, naast DB Browser for SQLite (sectie 3) | `winget install --id SQLite.SQLite -e` | `sqlite3 --version` toont `3.53.4 …` |
| **Python** (3.15) | Kleine hulpscripts; was al geïnstalleerd. Niet nodig voor de app, de tests of de PDF's | (al aanwezig) | `python --version` |

**Na het installeren: open een nieuw venster.** Winget zet de programma's in het zoekpad (*PATH*) van je gebruikersaccount, maar een programma dat al draaide, ziet dat pas na een herstart. Sluit je terminal of editor en open een **nieuw** PowerShell-venster.

Poppler staat in `%LOCALAPPDATA%\Microsoft\WinGet\Packages\oschwartz10612.Poppler_…\poppler-25.07.0\Library\bin`; die map zet winget zelf in het zoekpad.

---

## 5. EWS-tests (voor later, bij de Exchange-koppeling; alleen Windows)

Deze heb je pas nodig als we de Exchange-koppeling gaan testen, tegen jullie **testmailbox** (niet de echte balie-agenda).
- **EWS Editor** (gratis, van Microsoft): zoek op GitHub naar "OfficeDev EWSEditor" en download de nieuwste release. Hiermee kijk je in een mailbox en test je of EWS bereikbaar is, met dezelfde Kerberos-aanmelding als de app.
- **PowerShell**: Windows PowerShell 5.1 zit in Windows. Commando's voor het controleren van de EWS-instellingen draai je in de **Exchange Management Shell** op de Exchange-server (dat doet jullie Exchange-beheerder):
  ```
  Get-WebServicesVirtualDirectory | Format-List Server,InternalUrl,BasicAuthentication,WindowsAuthentication,OAuthAuthentication
  ```

---

## 6. ADFS-tokens: veilig omgaan met claims

- Plak een ADFS-token of ID-token **nooit** in publieke decodeersites (zoals jwt.io of jwt.ms). Een token kan voor een tijdje gelden als sleutel tot iemands account.
- Nu kun je de ontvangen claims bekijken op de ontwikkelpagina `/dev/claims` (alleen in Development, zie 8.8). Een **diagnosepagina** voor beheerders, die de claims ook op de server veilig toont, is gepland (nog niet gebouwd). Gebruik die pagina's om de ADFS-configuratie te controleren.
- Voor nu is er op de ontwikkel-pc de ontwikkelpagina **`/dev/claims`** (alleen in Development, zie 8.8). Die toont de ontvangen claims, maar nooit de tokens zelf.

---

## 7. Eerste keer draaien (controle dat alles werkt)

Maak eerst eenmalig een beheerder aan met `dotnet run -- --create-admin jouwnaam` in `src/DeskSlot.Web` (het wachtwoord wordt gevraagd, minstens 14 tekens, en moet je bij de eerste login wijzigen). Open het beheer op http://localhost:5080/admin/ (met de slash aan het eind).

```
dotnet tool restore                           # eenmalig: haalt dotnet-ef (alleen nodig voor migraties)
dotnet test                                   # unit-tests (alle moeten slagen)
dotnet run --project src/DeskSlot.Web     # start de app
```
Open daarna http://localhost:5080 in de browser. De app luistert ook op https://localhost:5443 (nodig voor SSO, 8.8). Zegt de browser dat het certificaat niet vertrouwd is, vertrouw dan eenmalig het .NET-ontwikkelcertificaat met `dotnet dev-certs https --trust` (Windows vraagt om bevestiging). De app toont bij de start welk databasebestand hij gebruikt (bij `dotnet run`: `src\DeskSlot.Web\data\app.db`). Een nieuwe database krijgt zes voorbeelddiensten die nog niet actief zijn: zet er een op **Actief** op de pagina **Diensten** van het beheer voordat je een afspraak probeert. Wat je zonder SSO kunt proberen, staat in 9.4.

---

## 8. Server zonder internet: wat is er nodig?

De applicatie heeft op de server **geen internet** nodig: alles wat de browser of de server nodig heeft, komt mee met de app. Alleen verbindingen met de interne ADFS en Exchange zijn toegestaan, plus de TOPdesk-API van de organisatie, ook als die in de cloud staat (alleen naar die ene host, poort 443). Alles wat van internet komt, haal je op de **ontwikkel-VM** (die wel internet heeft) en breng je via jullie gebruikelijke interne weg naar de server.

> 8.0 tot en met 8.5 zijn de voorbereiding en de achtergrond. De installatie in IIS staat in **8.6**: met het uitrolscript (aanbevolen, 8.6a) of met de hand (terugval, 8.6b), en de uitrol-checklist in 8.6c. De dagelijkse back-up, de serverback-up en het herstel staan in **8.9**.

### 8.0 Voorbereiding van een server

Dit moet klaarstaan voordat het uitrolscript (8.6a) draait. Het script controleert de meeste punten zelf en stopt met een duidelijke melding als iets ontbreekt; de rest controleer je met de opdracht in de laatste kolom (PowerShell als administrator).

| Onderdeel | Eis | Zelf controleren |
|---|---|---|
| Windows Server | 2022 of 2025; niet op een domeincontroller | `(Get-CimInstance Win32_OperatingSystem).Caption`; het script eist build 20348 of hoger |
| Domein | De server is lid van het domein (nodig voor Kerberos naar Exchange, een gMSA en de certificaten van de interne CA) | `(Get-CimInstance Win32_ComputerSystem).PartOfDomain` moet `True` zijn |
| Hostnaam | Eén vaste hostnaam in DNS die naar deze server wijst, bijvoorbeeld `deskslot.voorbeeld.nl`. Dezelfde naam staat in het certificaat, bij de SSO-aanbieder (redirect URI en terugkeeradres) en in de koppeling naar de gebruikers | `Resolve-DnsName deskslot.voorbeeld.nl` |
| IIS | De rollen *Web-Server* en *Web-AppInit* (Application Initialization), met de beheerconsole. Zonder internet: de installatiemedia als bron | `Install-WindowsFeature Web-Server, Web-AppInit, Web-Mgmt-Console -Source D:\sources\sxs` (pas de schijfletter aan); controle: `Get-WindowsFeature Web-Server, Web-AppInit` |
| Hosting Bundle | ASP.NET Core Hosting Bundle 10.0.x, **ná** IIS geïnstalleerd (8.2); dezelfde of een nieuwere patchversie dan in het manifest van het pakket (`runtime.tested`) | `& "$env:ProgramFiles\dotnet\dotnet.exe" --list-runtimes` |
| Certificaat | Van de interne CA (aanvragen: 8.3a), met privésleutel, in de computeropslag *Persoonlijk*, met de hostnaam in de alternatieve namen (SAN) en het doel *Server Authentication*. Keten en intrekkingslijst zijn vanaf de server bereikbaar zonder internet | `Get-ChildItem Cert:\LocalMachine\My \| Format-List Subject, DnsNameList, NotAfter, Thumbprint, HasPrivateKey` |
| Identiteit van de app pool | Voor de Exchange-koppeling een **gMSA** (aanbevolen: geen wachtwoord om te beheren) of een serviceaccount zonder eigen postbus (TO 7). Zonder Exchange volstaat de standaardidentiteit van de app pool | gMSA: `Install-ADServiceAccount <naam>` en `Test-ADServiceAccount <naam>` (module ActiveDirectory) geeft `True` |
| Netwerk | Poort 443 open vanaf de werkplekken (en vanaf de ZTNA-gateway, als die er is). Vanaf de server bereikbaar: de SSO-aanbieder (ADFS, 443), Exchange (443), de domeincontroller (DNS, Kerberos) en de intrekkingsadressen (CDP en AIA) van de interne CA | `Test-NetConnection <adfs-hostnaam> -Port 443` |
| Bestanden | De vier bestanden van het publicatiescript (8.1) in één map, bijvoorbeeld `C:\Install\DeskSlot`, de installatiemedia van Windows Server en het installatiebestand van de Hosting Bundle, via het interne kanaal | `Get-FileHash .\deskslot-<versie>.zip -Algorithm SHA256` geeft dezelfde waarde als het `.sha256`-bestand en als de waarde die apart is doorgegeven |
| Niet op de server | Geen .NET-SDK, geen Visual Studio of VS Code, geen Git, geen Python en geen internettoegang | `& "$env:ProgramFiles\dotnet\dotnet.exe" --list-sdks` toont niets |

Verder nodig, maar buiten het script: de IP-range van het beheernetwerk (de werkplekken van de beheerders, bijvoorbeeld `192.0.2.0/24`) en de gebruikersnaam voor de eerste lokale beheerder.

### 8.1 Op de ontwikkel-VM: de app klaarzetten (publish)

**Aanbevolen: het publicatiescript**. In PowerShell, in de projectmap `C:\Dev\DeskSlot`, met de app gestopt:

```
powershell -ExecutionPolicy Bypass -File tools\Deploy\Publish-DeskSlot.ps1
```

Het script stopt zonder pakket als de werkboom van Git niet schoon is (een pakket hoort bij precies één commit), als de app nog draait, als `dotnet test` niet groen is, als de offline-controle (ONDERHOUD-EN-BEVEILIGING 1.7) iets anders vindt dan de bekende uitzonderingen in `quill.js`, als de versie in `Directory.Build.props` geen MAJOR.MINOR.PATCH is, als de publicatie niet compleet is (`web.config`, `e_sqlite3.dll`, `wwwroot` met Quill, `licenses\LICENSE-LiberationSans.txt`), of als de zip iets bevat dat er niet in hoort (een database, sleutels, user-secrets, instellingen of geheimen van een omgeving, of testbestanden; de zip wordt dan weer verwijderd). `<versie>` is de versie uit `Directory.Build.props` (bijvoorbeeld `0.1.0`), `<commit>` de korte commit. Daarna staan in de map `C:\Dev\publish` (naast de repository; een andere map met `-OutputFolder`):

| Bestand | Inhoud |
|---|---|
| `deskslot-<versie>-<commit>.zip` | De publicatie, met `manifest.json`: versie, pakketnaam, commit, datum, de runtime waarmee getest is en de PDF-bibliotheek |
| `deskslot-<versie>-<commit>.zip.sha256` | De SHA-256-controlesom van de zip, de vier scripts en het voorbeeld van het instellingenbestand |
| `Install-DeskSlot.ps1` en `DeskSlot.Deploy.psm1` | Het uitrolscript voor de server (8.6a) |
| `Configure-AdfsDeskSlot.ps1` en `DeskSlot.Adfs.psm1` | Het ADFS-script voor de ADFS-beheerder (INSTRUCTIES-ADFS 10; ook in de zip onder `tools\Adfs`) |
| `instellingen.voorbeeld.psd1` | Een voorbeeld van een instellingenbestand voor `-SettingsFile` (8.6a) |
| `deskslot-<versie>-<commit>\` | De uitgepakte publicatie, om lokaal te proberen (niet naar de server) |
| `testuitslag-<datum-tijd>\` | De uitslag van `dotnet test`: per testproject een `.trx`-bestand. Bij een mislukte test staan daarin de foutmelding en de stack trace (zoek op `outcome="Failed"`); het scherm toont alleen de samenvatting. Gaat niet naar de server |

Mislukt een test, dan stopt het script zonder pakket, en de laatste regel noemt de map `testuitslag-…` met de foutmelding. Slaagt alles, dan blijft die map ook staan; het script noemt hem onder *Klaar*. Ruim oude mappen zelf op.

Breng de eerste vier bestanden via het interne kanaal naar de server, in één map. Noteer de controlesom van de zip ook apart (bijvoorbeeld in het wijzigingsverzoek): het `.sha256`-bestand reist met de zip mee en beschermt alleen tegen beschadiging; de apart doorgegeven waarde laat zien dat het hetzelfde bestand is.

Na de installatie staan de versie, de korte commit en de .NET-runtime op de tab *Instellingen*, in het blok *Versie* (alleen voor beheerders).

### 8.1b Een geteste versie als GitHub Release (alleen door de beheerder van de repository)

Een release is een vaste, geteste versie met het pakket erbij, op de pagina *Releases* van de repository op GitHub. **Alleen** van een versie die in `main` staat, op een testserver is getest, en waarvoor de beheerder van de repository zelf de opdracht geeft. Er zijn geen GitHub Actions: bouwen en testen gebeuren op de ontwikkel-VM.

**Eenmalig: gh installeren en aanmelden** (de GitHub CLI; alleen op de ontwikkel-VM, nooit op de server). In PowerShell:

```
winget install GitHub.cli
```

Open daarna een **nieuw** PowerShell-venster (dan kent het `gh`) en meld je zelf aan; kies GitHub.com, HTTPS en aanmelden met de browser:

```
gh auth login
gh auth status
```

`gh auth status` moet zeggen dat je bent aangemeld. Het releasescript vraagt nooit om een token en bewaart er nooit een; zet ook zelf nooit een token in een bestand, de repository of het gesprek.

**Een release maken.** Eerst het versienummer: je kiest het (bijvoorbeeld van `0.1.0` naar `0.2.0`), en de nieuwe versie komt in `Directory.Build.props` (een eigen commit in `main`, gepusht). Schrijf de notities in een bestand **buiten** de repository, bijvoorbeeld `C:\Dev\publish\notities-0.2.0.md`, met de drie kopjes uit `tools\Release\notities-voorbeeld.md` (*Nieuw*, *Getest*, *Niet getest*), afgeleid van de beschrijving van de stappen sinds de vorige release. Daarna, in de projectmap `C:\Dev\DeskSlot`, met de app gestopt, eerst de proef:

```
powershell -ExecutionPolicy Bypass -File tools\Release\New-Release.ps1 -Notities C:\Dev\publish\notities-0.2.0.md -WhatIf
```

Je ziet de controles (elk GESLAAGD of MISLUKT: gh, aangemeld, werkmap schoon, branch `main`, gelijk aan `origin/main`, de versie, de tag bestaat nog niet en is hoger dan de vorige, de notities), het bouwen van het pakket (met alle tests, een paar minuten; de testuitslag komt in de map `testuitslag-…` in de map van het pakket, en bij een mislukte test noemt het script die map), de controle van de zip en een samenvatting (versie, tag, commit, de zeven bestanden en de notities). Met `-WhatIf` wordt er geen tag en geen release gemaakt. Klopt alles, draai het dan zonder `-WhatIf`; het script vraagt dan de versie letterlijk in te typen (bijvoorbeeld `0.2.0`) en maakt pas daarna de tag `v0.2.0` en de release met zeven bestanden: de zip, het `.sha256`-bestand en de vijf bestanden die daarin staan (`Install-DeskSlot.ps1`, `DeskSlot.Deploy.psm1`, `Configure-AdfsDeskSlot.ps1`, `DeskSlot.Adfs.psm1` en `instellingen.voorbeeld.psd1`). Zo staat elk bestand uit het `.sha256`-bestand ook los bij de release, en hoeft de ADFS-beheerder de zip niet uit te pakken. Iets anders intypen stopt het script zonder iets te maken.

**Een release downloaden en installeren.** De release staat op de pagina *Releases* van de repository; downloaden kan in een browser zonder account (handleiding installatie, hoofdstuk 5), of met gh in een lege map:

```
gh release download v0.2.0
```

Breng de zip, het `.sha256`-bestand en de twee uitrolscripts via het interne kanaal naar de server (de server heeft geen internet) en installeer of werk bij zoals in 8.6a (`-Update`, daarna `-Verify`). De twee ADFS-scripts zijn voor de ADFS-beheerder (INSTRUCTIES-ADFS 10).

**Bewaarregel en opruimen.** Bewaard blijven altijd de laatste 5 releases en de versie die in productie draait. Opruimen is verwijderen; het script toont eerst de lijst en verwijdert alleen als je `VERWIJDEREN` intypt. Alleen de release met zijn bestanden verdwijnt; de tag blijft staan. Eerst de proef:

```
powershell -ExecutionPolicy Bypass -File tools\Release\New-Release.ps1 -Opruimen -InProductie 0.1.0 -WhatIf
```

Opslag: een gratis account volstaat (per release elk bestand hooguit 2 GiB en hooguit 1000 bestanden; een totaallimiet is niet gedocumenteerd).

**Met de hand** (wat het publicatiescript doet): `dotnet publish` maakt één map met alles wat de app nodig heeft: de programmabestanden, de SQLite-engine en de schermen (`wwwroot`, met Quill). In PowerShell, in de projectmap `C:\Dev\DeskSlot`, op één regel:

```
dotnet publish src\DeskSlot.Web -c Release -r win-x64 --self-contained false -p:RestoreLockedMode=true -o C:\Dev\publish\deskslot
```

- `-c Release`: de versie voor productie (niet de ontwikkelversie).
- `-r win-x64`: alleen de onderdelen voor 64-bit Windows, waaronder `e_sqlite3.dll` (de SQLite-engine).
- `--self-contained false`: .NET zelf zit er niet in; dat komt op de server uit de Hosting Bundle (8.2).
- `-p:RestoreLockedMode=true`: gebruik precies de versies uit de lockbestanden (`packages.lock.json`). Past iets niet, dan stopt de publicatie met een foutmelding (NU1004) in plaats van een andere versie te kiezen.

Je moet onderaan `DeskSlot.Web -> C:\Dev\publish\deskslot\` zien. In die map staan onder meer `DeskSlot.Web.exe`, `DeskSlot.Web.dll`, `e_sqlite3.dll`, `web.config`, `appsettings.json` en de map `wwwroot` (met `lib\quill\quill.js`). Er staat **geen** database in; die maakt de app zelf aan. Pak de map in (zip) en breng hem naar de server.

**De gepubliceerde app lokaal proberen** kan zonder extra instelling: start `C:\Dev\publish\deskslot\DeskSlot.Web.exe`, vanuit welke map ook. De database komt in `C:\Dev\publish\deskslot\data\app.db`.

### 8.1a Waar staat de database op de server?

- **Standaard** in de map `data` in de programmamap, bijvoorbeeld `D:\DeskSlot\app\data\app.db`. Dat geldt voor de app in IIS én voor de commando's, ongeacht de map waarin je een commando start. De app en elk commando tonen bij de start het volledige pad.
- **Eigen datamap buiten de programmamap** (aanbevolen als je de programmamap bij updates helemaal wilt vervangen): zet een absoluut pad in `appsettings.Production.json` in de programmamap. Een voorbeeld staat in [appsettings.Production.example.json](appsettings.Production.example.json) (`D:\DeskSlot\data\app.db`). Dat voorbeeld komt niet mee in de publicatie; kopieer het en pas het pad aan.
- **Kopieën vóór een databasewijziging** komen in de map `backup` naast de database (zie [ONDERHOUD-EN-BEVEILIGING.md](ONDERHOUD-EN-BEVEILIGING.md), sectie 4). Daar staan ook de dagelijkse back-ups. Ze bevatten persoonsgegevens; de app ruimt ze zelf op (dagelijkse back-ups na 14 dagen, kopieën vóór een migratie of update na 30 dagen; 8.9).
- **De sleutels** (waarmee de app de login-cookie en versleutelde geheimen beveiligt) komen in de map `keys` naast de database. Ze horen bij de database: nooit leegmaken, weggooien of apart bewaren (ONDERHOUD-EN-BEVEILIGING.md, sectie 5).

> **Let op bij updates.** Staat de database in de programmamap (de standaard), dan neemt een update die de hele programmamap wist of vervangt de database mee. Kopieer bij een update daarom de nieuwe bestanden **over** de bestaande map heen, en laat de map `data` staan (met `backup` en `keys` erin). Bij de eerste start na de update werkt de app de database zelf bij (migraties), na een automatische kopie.

Controleer vóór het overzetten: `dotnet test` is groen, inclusief `OfflineTests` (zie [ONDERHOUD-EN-BEVEILIGING.md](ONDERHOUD-EN-BEVEILIGING.md), 1.7).

### 8.2 Op de server: IIS en de ASP.NET Core Hosting Bundle

1. **IIS** met de onderdelen *Web Server* en *Application Initialization* (`Web-Server`, `Web-AppInit`). Deze komen uit de Windows-installatiebronnen, niet van internet. Haalt de server onderdelen normaal via Windows Update, geef dan de installatiemedia op als bron (`Install-WindowsFeature ... -Source`).
2. **ASP.NET Core Hosting Bundle 10.0.x.** Download het installatiebestand op de ontwikkel-VM via https://dotnet.microsoft.com/download/dotnet/10.0 (kolom *Run apps - Runtime*, link **Hosting Bundle**). Neem dezelfde of een nieuwere patchversie dan de runtime waarmee getest is (nu 10.0.16; zie `THIRD-PARTY.md`). Het offline installatiebestand heet `dotnet-hosting-<versie>-win.exe`. Breng het bestand naar de server.
3. Installeer de Hosting Bundle **ná** IIS, als administrator. Is IIS later geïnstalleerd, voer het installatieprogramma dan opnieuw uit (herstellen). Host je geen 32-bit apps, dan kan de optie `OPT_NO_X86=1` op de opdrachtregel.
4. Herstart IIS (administrator-opdrachtprompt):
   ```
   net stop was /y
   net start w3svc
   ```
5. Controle: `dotnet --list-runtimes` moet `Microsoft.AspNetCore.App 10.0.x` en `Microsoft.NETCore.App 10.0.x` tonen. De versie van de IIS-module staat bij `%PROGRAMFILES%\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll` (Eigenschappen → Details).

**Niet nodig op de server:** de .NET-SDK, Visual Studio Code, Git, Playwright, Node.js of een browser-download. (De SDK stuurt bovendien telemetrie; die hoort niet op de server.)

**Eerlijk punt:** Microsoft levert de Hosting Bundle als één installatiebestand, maar de documentatie zegt niet uitdrukkelijk dat de installatie zonder internet werkt. Probeer het daarom eerst op een **testserver zonder internet** en kijk in het installatielog (`%TEMP%\dd_DotNetCoreWinSvrHosting_*.log`) of alles is gelukt. Alleen op oude Windows-versies (bijv. Server 2012 R2) is daarnaast de Visual C++-redistributable nodig; ook die download je vooraf.

### 8.3 Certificaten controleren (zonder internet)

Zonder internet kan Windows geen intrekkingslijsten (CRL), OCSP of ontbrekende tussencertificaten van internet ophalen. Zorg daarom dat alle certificaatcontroles intern kunnen:

1. **HTTPS-certificaat van de site:** bij voorkeur van de **interne CA**. De volledige keten (root en tussencertificaten) staat in het computercertificaatarchief van de server, en de root bij de werkplekken (bijv. via GPO). Een certificaat van een publieke CA heeft intrekkingsadressen op internet; die controle lukt vanaf een server zonder internet niet.
2. **Intrekkingsadressen (CDP en AIA) van de interne CA** moeten vanaf de server én vanaf de werkplekken bereikbaar zijn.
3. **Uitgaande verbindingen van de app** (de SSO-aanbieder, zoals ADFS, en Exchange via HTTPS; met de TOPdesk-koppeling ook TOPdesk): de server moet de certificaten van ADFS en Exchange kunnen vertrouwen met alleen interne bronnen. Rol de interne root uit via GPO; de automatische update van rootcertificaten van Windows werkt zonder internet niet. Staat TOPdesk in de cloud, dan moet ook het basiscertificaat van de uitgever van TOPdesk in de opslag van de computer staan (de handleiding installatie, kopje *3a. De verbinding met TOPdesk*).
4. **Testen op de server**, per certificaat (site, ADFS, Exchange), met het certificaat als `.cer`-bestand:
   ```
   certutil -verify -urlfetch C:\temp\certificaat.cer
   ```
   In de uitvoer moeten alle opgehaalde adressen **intern** zijn en geslaagd (*Verified*), en de laatste regel moet melden dat de controle gelukt is. Een poging naar een internetadres, of een time-out, betekent dat er iets van buiten nodig is.
5. Zet nooit certificaten of privésleutels in Git.

### 8.3a Een certificaat voor de site aanvragen

De site heeft een certificaat nodig voor de vaste hostnaam (8.0), met de privésleutel in het **computerarchief** van de IIS-server (`Cert:\LocalMachine\My`, in de console *Certificaten - Lokale computer*, `certlm.msc`). Gebruik bij voorkeur de interne CA (Active Directory Certificate Services, AD CS). In de voorbeelden staat `deskslot.voorbeeld.nl`; vervang die door jullie eigen hostnaam.

> **Wat is getest:** de aanvraag via `certlm.msc` op de IIS-server (Windows Server 2025) met een eigen, al bestaande en gepubliceerde sjabloon op basis van *Web Server*, bij een interne CA (AD CS op een Server Core-domeincontroller), en daarna het koppelen door het uitrolscript en `-Verify`. **Niet getest** (uit de Microsoft-documentatie): het maken en publiceren van een sjabloon en het geven van de rechten (stap A), de webinschrijving, `certreq` en het zelfondertekende certificaat met `New-SelfSignedCertificate`.

**A. Eenmalig op de CA** (door de beheerder van de CA; niet getest). Op een CA op Server Core gebeurt dit vanaf een andere server met de beheerhulpmiddelen (`Install-WindowsFeature RSAT-ADCS-Mgmt`): de consoles *Certificate Templates* (`certtmpl.msc`) en *Certification Authority* (`certsrv.msc`, verbinden met de CA).

1. **Sjabloon.** Gebruik de standaardsjabloon *Web Server*, of maak een eigen sjabloon: in `certtmpl.msc` rechtsklikken op *Web Server* → *Duplicate Template*. Let bij een eigen sjabloon op:
   - **General:** een eigen naam en een geldigheidsduur die past bij jullie beleid.
   - **Subject Name:** *Supply in the request* (de hostnaam komt uit de aanvraag).
   - **Extensions** → *Application Policies*: **Server Authentication** staat erin.
   - **Request Handling:** de privésleutel hoeft niet exporteerbaar te zijn (*Allow private key to be exported* uit), zodat hij op de server blijft.
   - **Cryptography:** een sleutel van minstens 2048 bits (RSA).
   - **Security:** het **computeraccount** van de IIS-server (bijvoorbeeld `VOORBEELD\IIS01$`) of een groep waar het in zit, krijgt **Read** en **Enroll**. Een aanvraag in `certlm.msc` gebeurt namens de computer, niet namens jou; zonder deze rechten toont de lijst de sjabloon niet.
2. **Publiceren.** In `certsrv.msc` → *Certificate Templates* → *New* → *Certificate Template to Issue* → de sjabloon kiezen. Of op de CA zelf (PowerShell als administrator): `Add-CATemplate -Name <sjabloonnaam> -Force`. Controle: `certutil -CATemplates` toont de sjabloon.
3. Is het computeraccount net aan een groep toegevoegd, herstart dan de IIS-server (het lidmaatschap van een groep geldt pas na een nieuwe aanmelding van de computer).

**B. Aanvragen op de IIS-server met `certlm.msc`** (getest):

1. Start `certlm.msc` als administrator → *Persoonlijk* (*Personal*) → *Certificaten* → rechtsklik → *Alle taken* → *Nieuw certificaat aanvragen* (*Request New Certificate*) → *Volgende* → *Active Directory Enrollment Policy* → *Volgende*.
2. Vink de sjabloon aan en klik op de regel *Meer informatie is vereist…* (*More information is required to enroll for this certificate. Click here to configure settings.*).
3. Tabblad *Onderwerp* (*Subject*): bij *Onderwerpnaam* type **Algemene naam** (*Common name*) de hostnaam `deskslot.voorbeeld.nl` → *Toevoegen*; bij *Alternatieve naam* type **DNS** dezelfde hostnaam → *Toevoegen*. Browsers kijken alleen naar de alternatieve naam (SAN); zonder die naam waarschuwt de browser.
4. *OK* → *Inschrijven* (*Enroll*) → *Voltooien*. Het certificaat staat nu onder *Persoonlijk* → *Certificaten*, met een sleutelsymbool (de privésleutel is er).
5. Controle (PowerShell als administrator): `Get-ChildItem Cert:\LocalMachine\My | Format-List Subject, DnsNameList, NotAfter, Thumbprint, HasPrivateKey` toont de hostnaam bij `DnsNameList` en `HasPrivateKey : True`. De keten en de intrekking: zie 8.3, punt 4.

**C. Andere wegen** (niet getest):

- **Webinschrijving van de CA** (`https://<ca-server>/certsrv`): vraagt de rol *Certification Authority Web Enrollment* op de CA, die er op een Server Core-domeincontroller meestal niet is. De sleutel komt dan in het archief van de gebruiker in de browser en moet daarna naar het computerarchief; daarom minder geschikt. Gebruik bij voorkeur B.
- **`certreq` met een `.inf`-bestand**, op de IIS-server (PowerShell als administrator), bijvoorbeeld `deskslot.inf`:
  ```
  [NewRequest]
  Subject = "CN=deskslot.voorbeeld.nl"
  KeyLength = 2048
  KeySpec = 1
  KeyUsage = 0xA0
  MachineKeySet = TRUE
  Exportable = FALSE
  RequestType = PKCS10
  [Extensions]
  2.5.29.17 = "{text}"
  _continue_ = "dns=deskslot.voorbeeld.nl"
  [RequestAttributes]
  CertificateTemplate = <sjabloonnaam>
  ```
  Daarna `certreq -new deskslot.inf deskslot.req`, `certreq -submit -config "<ca-server>\<naam-van-de-ca>" deskslot.req deskslot.cer` en `certreq -accept deskslot.cer`. `MachineKeySet = TRUE` zet de sleutel in het computerarchief.

**D. Zonder CA, alleen voor een testomgeving** (niet getest):

```
New-SelfSignedCertificate -DnsName "deskslot.voorbeeld.nl" -CertStoreLocation Cert:\LocalMachine\My
```

Beperkingen: de browser waarschuwt, tenzij het certificaat (zonder sleutel, als `.cer`) op elke werkplek bij *Vertrouwde basiscertificeringsinstanties* wordt geïmporteerd. Het uitrolscript weigert een certificaat waarvan het de keten niet kan controleren; importeer het dan ook op de server zelf bij de vertrouwde basiscertificeringsinstanties, of gebruik voor een proef de schakelaar `-CreateTestCertificate` van het script (8.6a). `-Verify` meldt een zelfondertekend certificaat van het script altijd als MISLUKT. Nooit in productie.

**E. Koppelen en controleren.** Het uitrolscript toont de certificaten uit `Cert:\LocalMachine\My` met onderwerp, namen, vervaldatum, vingerafdruk en of ze geschikt zijn, en je kiest het nummer (of geef `-CertificateThumbprint` mee). Het controleert de privésleutel, de geldigheid, de hostnaam in de alternatieve namen, het doel *Server Authentication*, en de keten en de intrekking met alleen interne bronnen. Daarna koppelt het het certificaat aan de https-binding van de site op de hostnaam, met SNI. Controleren:

- `-Verify`: de regels *Bindings* en *Certificaat* zijn OK.
- `netsh http show sslcert hostnameport=deskslot.voorbeeld.nl:443` toont de vingerafdruk (*Certificate Hash*) van het gekozen certificaat.
- In IIS-beheer: site → *Bindings* → `https` → het certificaat en *Require Server Name Indication* aangevinkt.
- In de browser op een werkplek: `https://deskslot.voorbeeld.nl/` opent zonder waarschuwing.

Een nieuw certificaat (bijvoorbeeld na het verlopen): aanvragen zoals in B en het script opnieuw draaien met `-CertificateThumbprint <nieuwe vingerafdruk>`; het zet de binding om.

### 8.4 Na de installatie: controleren dat niets naar buiten gaat

Op een (test)server waar uitgaand verkeer naar internet in de firewall geblokkeerd is:

1. Open de site en het beheer in een browser op een werkplek. Alles moet laden: tegels, iconen, de editor op de tab *Startpagina*.
2. Kijk in de *Event Viewer* (Application) of er geen fouten van de app of van *IIS AspNetCore Module V2* staan.
3. Kijk welke verbindingen het werkproces heeft (PowerShell als administrator):
   ```
   Get-Process w3wp | ForEach-Object { Get-NetTCPConnection -OwningProcess $_.Id -ErrorAction SilentlyContinue } | Where-Object RemoteAddress -notin '0.0.0.0','::','127.0.0.1','::1' | Select-Object RemoteAddress, RemotePort, State
   ```
   Alleen interne adressen (de SSO-aanbieder zoals ADFS, Exchange) mogen voorkomen, en met de TOPdesk-koppeling het adres van TOPdesk (ook in de cloud).
4. Controleer de beveiligingskoppen (PowerShell, vervang de hostnaam): `curl.exe -s -D - -o NUL https://deskslot.voorbeeld.nl/api/organization`. Verwacht onder meer `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY`, `Cache-Control: no-store` en `Strict-Transport-Security: max-age=2592000`, en **geen** regels `Server:` of `X-Powered-By:`. Staat er toch `Server: Microsoft-IIS/10.0`, dan is de `web.config` uit de publicatie niet gebruikt of overschreven. Ook moet er een regel `Content-Security-Policy:` staan (afgedwongen) en **geen** regel `Content-Security-Policy-Report-Only:`.
5. **CSP-meldingen** (de CSP is afgedwongen): loop in Edge alle schermen langs met F12 open (tabblad *Console*). Een overtreding houdt de browser tegen, met in de console "Refused to …" en de regel. Er hoort er geen te zijn, behalve bij plakken uit Word met een opgemaakte lijst (`style-src-attr`, onschuldig: alleen de opmaak van dat lijstpunt valt weg). De app schrijft ze samengevat (per combinatie hooguit één keer per uur) als waarschuwing "CSP-melding (tegengehouden door de browser)" in het applicatielog; onder IIS is dat het Windows-logboek *Toepassing*. Werkt een scherm na een update niet meer door de CSP, zet dan het vorige pakket terug met `-Update -Package <vorig pakket>` (deze stap heeft geen migratie, dus teruggaan is veilig); er is geen schakelaar.
6. **CSRF-controle** (PowerShell, vervang de hostnaam): `curl.exe -s -o NUL -w "%{http_code}" -X POST https://deskslot.voorbeeld.nl/api/auth/logout` moet `403` geven (geen eigen kopregel). Met `-H "X-DeskSlot-Request: 1"` erbij moet het `200` geven. Geeft het eerste ook `200`, dan draait er een oude versie.
7. **Limiet op inloggen:** log op de inlogpagina van het beheer 11 keer achter elkaar fout in met dezelfde gebruikersnaam. De 11e keer (of eerder, als je in dezelfde minuut al had ingelogd) toont het scherm "Te veel pogingen in korte tijd. Wacht een minuut en probeer het dan opnieuw." In de auditlog staat één regel "te veel inlogpogingen" met jouw adres (zonder de gebruikersnaam). Met een andere gebruikersnaam kun je meteen inloggen; met dezelfde na een minuut. Alle limieten staan in TO 13; ze tellen in het geheugen, dus een herstart of recycle van de app pool zet ze op nul.
8. **IP-beperking ingesteld** (verplicht vóór ingebruikname, 8.6 stap 8a): op de tab *Instellingen* staat bij *Toegestane IP-adressen en ranges voor lokaal inloggen en beheer* de range van het beheernetwerk, niet `0.0.0.0`, en de waarschuwing "Let op: er is geen IP-beperking ingesteld …" staat er niet meer. Log vanaf een werkplek buiten die range in: dat moet geweigerd worden ("Lokaal inloggen is vanaf dit netwerk niet toegestaan."). Geldt voor lokaal inloggen en voor de beheerrechten van SSO-gebruikers (beheerder en baliemedewerker); gewone gebruikers die een afspraak maken worden niet beperkt.
9. **Proxy, loadbalancer of ZTNA-gateway** (vóór de livegang): open de tab *Instellingen* vanaf de werkplek van een beheerder én vraag een collega die via de ZTNA-gateway werkt, en kijk bij *Je bent nu verbonden vanaf* welk adres de app ziet. Is dat het eigen adres van de werkplek, dan is het goed. Is het voor iedereen hetzelfde adres (van een proxy, loadbalancer of gateway), dan delen alle gebruikers één teller voor de limieten per adres (TO 13) en werkt de IP-beperking niet per werkplek. Dan is een lijst met vertrouwde proxy-adressen nodig (TO 5.5); **nooit `X-Forwarded-For` zomaar vertrouwen**. Meld het, want dat vraagt een aanpassing in de app.
   **Achter een ZTNA-firewall of proxy die alleen zijn eigen IP-adres meegeeft** (zonder client-IP en zonder `X-Forwarded-For`) hebben alle gebruikers die erdoorheen komen voor de app **hetzelfde adres**. Gevolgen:
   - **IP-beperking voor beheer** (lokaal inloggen en de rechten van SSO-beheerders en -baliemedewerkers): die onderscheidt alleen werkplekken die **niet** via de ZTNA-firewall komen. Zet het adres van de firewall nooit in de range: dan is de beperking voor iedereen achter de firewall open, en bereikt elke gebruiker het inlogscherm van het beheer (alleen het wachtwoord, de blokkade en de rol beschermen dan nog). **Advies:** laat beheerders en baliemedewerkers werken via vaste beheerwerkplekken of beheerservers die rechtstreeks (zonder de firewall) bij de server komen, zet alleen die adressen in de range, en controleer bij *Je bent nu verbonden vanaf* dat de app daar het eigen adres ziet.
   - **Limieten per adres** gelden voor alle gebruikers samen: het plafond van 20.000 verzoeken per minuut, de 2000 aanmeldverzoeken per minuut voor SSO en de 60 inlogpogingen per minuut op het lokale inlogscherm. Daarom heeft elke aangemelde gebruiker ook een eigen limiet (600 per minuut), zodat één gebruiker met een lus de rest niet blokkeert. Lokaal inloggen telt ook per gebruikersnaam (10 per minuut per naam en adres, 20 per naam): foute pogingen van één gebruiker blokkeren alleen die naam, niet de noodtoegang met een ander account. De aanmeldroute van SSO kent geen limiet per persoon (vóór de aanmelding is er geen persoon); dat is bewust zo.
   - **Het IP-adres in de auditlog en het logboek** is voor gebruikers achter de firewall altijd het adres van de firewall; het zegt dan niet wie het was.

### 8.5 Instellingen en noodcommando's op de server

**Wat staat waar.** In `appsettings.json` staat alleen nog wat de app nodig heeft vóórdat hij de database kan lezen: de database-verbinding (`ConnectionStrings:Default`), plus het logniveau en `AllowedHosts` van ASP.NET. De omgeving komt uit de omgevingsvariabele `ASPNETCORE_ENVIRONMENT`; IIS zet die niet, en zonder die variabele draait de app als `Production` (zo bedoeld; zet hem op de server niet op `Development`). Alle beheerinstellingen (lokale login, IP-ranges, organisatienaam, tijdzone, regels, diensten, teksten) staan in de database en wijzig je in het beheerportaal. Het volledige overzicht staat in de tabel hieronder.

| Instelling | Waar | Hoe wijzigen |
|---|---|---|
| Database-verbinding (`ConnectionStrings:Default`) | `appsettings.json` (standaard `data/app.db`); optioneel een absoluut pad in `appsettings.Production.json` (voorbeeld: `docs/appsettings.Production.example.json`) | Bestand (nodig vóór de app de database kan lezen). Een relatief pad geldt vanaf de projectmap (`dotnet run`) of de programmamap (gepubliceerde app); een absoluut pad wint |
| Omgeving (Development of Production) | Omgevingsvariabele `ASPNETCORE_ENVIRONMENT` (lokaal: `Properties/launchSettings.json`) | Omgeving van de server |
| Logniveau, `AllowedHosts` | `appsettings.json` | Bestand (standaard van ASP.NET; geen beheerinstelling) |
| Lokale login, IP-ranges, organisatienaam, webadres van de app, tijdzone | Database (tabel `Settings`, sleutel `portal`; tijdzone in `scheduling`) | Beheer, pagina **Instellingen** |
| Openingstijden, pauzes, plekken, marge, stap voor begintijden, venster, vasthoudtijd, gesloten dagen, afwijkingen | Database (`Settings`, sleutel `scheduling`; tabel `CapacityOverrides`) | Beheer, pagina **Regels en capaciteit** |
| Diensten, met de Soorten van TOPdesk | Database (tabellen `Services` en `ServiceAssetTypes`) | Beheer, pagina **Diensten** |
| Toegangsregels per dienst | Database (tabellen `ServiceAccessRules` en `ServiceAccessConditions`; scheidingsteken van afdelingen in `Settings`, sleutel `access`) | Beheer, pagina **Diensten** (blok Toegang); scheidingsteken op de pagina **Gebruikers** |
| Persoonlijke uitzonderingen per dienst | Database (tabel `PersonalAccess`) | Beheer, pagina **Diensten** (blok Persoonlijke uitzonderingen) |
| Teksten van de startpagina en de mededeling | Database (`Settings`, sleutels `startPage` en `announcement`) | Beheer, pagina **Startpagina** |
| Agendakoppeling, herinneringen, opnieuw uitnodigen, annuleren door de balie, dagrapport, meldingen per e-mail | Database (`Settings`, sleutels `calendar`, `reminders`, `invitation`, `cancellation`, `dayReport` en `alerts`); de verzendstatus in de tabellen `CalendarSync`, `Reminders`, `Invitations`, `DeskCancellations` en `DayReports` | Beheer, pagina **Agenda en e-mail** |
| SSO | Database (`Settings`, sleutel `sso`; het clientgeheim versleuteld onder `ssoSecret`; de uitkomst van de laatste verbindingstest onder `ssoTest`) | Beheer, pagina **SSO** |
| TOPdesk | Database (`Settings`, sleutels `topdesk` en `topdeskFilter`; het applicatiewachtwoord versleuteld onder `topdeskSecret`; de uitkomst van de laatste verbindingstest onder `topdeskTest`) | Beheer, pagina **TOPdesk** |
| Uitnodigingscampagnes | Database (tabellen `Campaigns`, `CampaignServices`, `CampaignPeople` en `CampaignMails`) | Beheer, pagina **Campagnes** |
| Logo in de PDF's | Database (`Settings`, sleutel `logo`) | Beheer, pagina **Instellingen** (blok Logo in de PDF's) |
| Dagelijkse back-up en de uitkomst van de laatste | Database (`Settings`, sleutels `backup` en `backupStatus`) | Beheer, pagina **Instellingen** (blok Back-up) |
| Opschoontaak voor de bewaartermijn en de uitkomst van de laatste run | Database (`Settings`, sleutels `retention` en `retentionStatus`) | Beheer, pagina **Instellingen** (blok Bewaartermijn) |
| Lokale beheerders | Database (tabel `LocalUsers`) | `--create-admin` |
| Noodherstel van de IP-beperking | | `--reset-ip-restriction` |
| IP-beperking bij de eerste inrichting | | `--set-ip-restriction <ranges>` (het uitrolscript), daarna de pagina **Instellingen** |

**Eerste start.** De app legt dan eenmalig de beginwaarden in de database vast: uit `appsettings.json` als daar nog `Scheduling` of `LocalLogin` staat (een oudere installatie), anders neutrale standaardwaarden: 09:00-16:30 met pauze 12:30-13:00, 5 plekken, marge 5 minuten, venster 1 dag tot 9 weken, vasthoudtijd 10 minuten, de tijdzone van de server, lokale login aan, geen IP-beperking en organisatienaam "Reserveringssysteem". Daarna is de database leidend; wat later nog in `appsettings.json` staat, wordt genegeerd. Stel daarna in het beheer, tab **Instellingen**, de organisatienaam, de tijdzone en de IP-ranges van de beheerwerkplekken in.

**Commando's op de server.** Open PowerShell **als administrator** (met de strenge datamap uit 8.6, stap 6, mag alleen een administrator naast de app in `data` schrijven; vanuit een gewone prompt stopt het commando met de melding dat het niet kan schrijven, met de map en je account erbij), en voer uit (in de map van de app, of met het volledige pad naar `DeskSlot.Web.exe` vanuit een andere map; de commando's gebruiken altijd dezelfde database als de app):

```
DeskSlot.Web.exe --create-admin <gebruikersnaam>
DeskSlot.Web.exe --reset-ip-restriction
DeskSlot.Web.exe --set-ip-restriction 192.0.2.0/24
DeskSlot.Web.exe --show-ip-restriction
```

- `--create-admin` maakt een lokale beheerder aan of zet het wachtwoord opnieuw (moet bij de eerste login gewijzigd worden).
- `--reset-ip-restriction` zet de IP-ranges terug naar `0.0.0.0`, zet lokale login aan en schrijft een auditregel met bron "opdrachtregel". Gebruik dit als een beheerder zichzelf heeft buitengesloten.
- `--set-ip-restriction <ranges>` stelt de IP-beperking voor lokaal inloggen in, met dezelfde controle als de tab *Instellingen* (meerdere ranges gescheiden door komma's) en een auditregel "IP-beperking ingesteld (opdrachtregel)". `0.0.0.0` weigert het (daarvoor is `--reset-ip-restriction`); dezelfde waarde nog eens verandert niets. Het uitrolscript gebruikt dit bij de eerste inrichting.
- `--show-ip-restriction` toont de beperking en of de tab *Instellingen* waarschuwt dat er geen is, en wijzigt niets. Afsluitcode 0: er is een beperking; 2: geen beperking (de waarschuwing staat er).
- Beide commando's tonen het volledige pad van het databasebestand, en melden het als er nog geen database stond (dan is er een nieuwe, lege aangemaakt; controleer dan het pad in `appsettings.Production.json`).
- Ze werken ook als de site in IIS draait: de app leest de inloginstellingen bij elk verzoek opnieuw uit de database, dus de wijziging geldt meteen.

**Limieten per adres achter een proxy of ZTNA-gateway.** De limieten per adres (60 inlogpogingen per minuut, 20.000 verzoeken per minuut voor de gebruikers-API's) en de IP-beperking gaan uit van het adres dat de server ziet. Achter een proxy, loadbalancer of ZTNA-gateway delen alle gebruikers dan één teller. Controleer dit vóór de livegang (8.4, regel 9).
- `DeskSlot.Web.exe --help` toont de lijst met commando's. Een typefout in een commando start de app niet, maar geeft de melding "Onbekend argument" met dezelfde lijst.

**Achter een proxy of load balancer.** De app gebruikt voor de IP-controle het adres van de directe verbinding en vertrouwt geen `X-Forwarded-For`. Staat er een proxy of load balancer vóór de app, dan ziet de app alleen dat adres. Dat vraagt een aanpassing (alleen de kopregel van vaste, vertrouwde proxy-adressen accepteren); zie TO 5.5. Tot die tijd: laat de app niet achter een proxy draaien, of stel de IP-beperking niet in.

### 8.6 IIS inrichten, stap voor stap

Er zijn twee wegen. **Aanbevolen: het uitrolscript (8.6a)**, één herhaalbare, controleerbare stap. De stappen **met de hand (8.6b)** blijven staan als terugval en als uitleg van wat het script doet. In beide gevallen hoort de uitrol-checklist (8.6c) erbij.

#### 8.6a Met het uitrolscript (aanbevolen)

> **Getest** op Windows Server 2025 Datacenter (lid van een domein): `-CheckPackage`, `-WhatIf`, installeren, opnieuw draaien (herhaalbaar), `-Verify`, de recycle-proef met een ingelogde sessie, `-Update` en `-Remove`, met een certificaat van een interne CA (AD CS op een Server Core-domeincontroller, aangevraagd met `certlm.msc`). Ook getest: een domein-serviceaccount als identiteit van de app pool met Kerberos naar Exchange; de PDF onder IIS (het lettertype ingebed, de map `licenses` aanwezig, de eerste PDF na een recycle in 2 seconden); SSO en afmelden met de echte hostnaam, met het terugkeeradres en de verbindingstest, met een Application Group die met de PowerShell-route van INSTRUCTIES-ADFS sectie 10 is gemaakt. **Nog niet getest:** een gMSA als identiteit van de app pool en het gedrag over uren; ze staan als vaste vervolgtests in de uitrol-checklist (TECHNISCHE-NASLAG 8.6c, punt 10). Daarnaast getest: de logica van het script (tests onder Windows PowerShell 5.1 in `dotnet test`). Op een eigen pc met IIS kun je de installatie als administrator proberen met `tools\Deploy\tests\Test-LocalIis.ps1` (zie het commentaar bovenin dat bestand); die proef ruimt alles weer op.

**Starten.** Zet de vier bestanden uit 8.1 in één map op de server, bijvoorbeeld `C:\Install\DeskSlot`. Open **Windows PowerShell als administrator** (niet PowerShell 7) en ga naar die map:

```
Set-Location C:\Install\DeskSlot
Get-ChildItem | Unblock-File
powershell -ExecutionPolicy Bypass -File .\Install-DeskSlot.ps1 -Package .\deskslot-<versie>-<commit>.zip -WhatIf
```

- `Unblock-File` haalt het kenmerk "van een andere computer" weg dat Windows aan gekopieerde bestanden kan hangen; `-ExecutionPolicy Bypass` geldt alleen voor deze ene aanroep.
- Eerst het pakket controleren (snel, zonder administratorrechten, wijzigt niets): `powershell -ExecutionPolicy Bypass -File .\Install-DeskSlot.ps1 -CheckPackage -Package .\deskslot-<versie>.zip`. Het moet eindigen met "Resultaat: geslaagd. Het pakket is in orde." (de lijst met bestanden en de map waarin het op proef is uitgepakt, staan in het logbestand; het pad staat bovenaan bij *Logbestand*).
- Met `-WhatIf` toont het script de koptekst, de controles vooraf en de lijst *Dit gaat er gebeuren:*, en eindigt met "Resultaat: niets gewijzigd (WhatIf)."; het wijzigt niets. Alleen bij een bestaande installatie leest het met `--show-ip-restriction` of er al een IP-beperking is. Daarna dezelfde regel zonder `-WhatIf`.
- Ontbreekt een waarde, dan vraagt het script erom (programmamap, hostnaam, identiteit, IP-range, eerste beheerder, certificaat uit een lijst). Je kunt ze ook als parameter meegeven (tabel hieronder) of in een instellingenbestand (`-SettingsFile`).
- Een parameter zonder streepje (bijvoorbeeld `ProgramFolder` in plaats van `-ProgramFolder`) geeft de fout "A positional parameter cannot be found" (`PositionalBinding` uit); vroeger werd die als waarde van een andere parameter gelezen.
- **Bevindingen op Windows Server 2025:**
  - `-Package` vraagt de **volledige bestandsnaam met `.zip`** (bijvoorbeeld `.\deskslot-<versie>-<commit>.zip`); zonder `.zip` meldt het script dat het pakket niet bestaat.
  - Het wachtwoord van de eerste beheerder heeft **minimaal 14 tekens**, en je typt het twee keer. Is het te kort, niet twee keer gelijk, staat de gebruikersnaam erin of is het te eenvoudig, dan zegt het script waarom en vraagt het opnieuw, hooguit drie keer; daarna stopt het met de melding hoe je de beheerder later aanmaakt (`DeskSlot.Web.exe --create-admin <naam>`, als administrator). Het wachtwoord vraagt de app zelf, verborgen; het komt niet in het script of het log.
  - Geef je bij `-Package` een naam zonder `.zip` op (of een pad dat niet bestaat) en bestaat dezelfde naam met `.zip` wel, dan zegt het script "Bedoelde je <naam>.zip?" en stopt het zonder iets te wijzigen.
  - **Een eerste run die stopt, kun je gewoon opnieuw draaien** met dezelfde regel: het script is herhaalbaar en slaat over wat al goed staat.
  - Op de server is `%TEMP%` soms een korte naam (zoals `C:\Users\ADMINI~1\…`), en een script dat met `-WhatIf` start, laat in Windows PowerShell 5.1 ook lees-opdrachten niets doen. Het script houdt daar rekening mee.
- **De uitvoer:** eerst een koptekst (wat het script doet, de versies (bij `-Update` oud en nieuw, met de korte commit), de site met het adres en het logbestand), dan *Controles vooraf* met per controle OK, LET OP of MISLUKT, dan de lijst *Dit gaat er gebeuren:* met **alleen wat echt verandert**, één vraag `Doorgaan? (J/N):` en de genummerde stappen (`[3/6] App pool stoppen ..... OK`), elk op één regel met OK (groen), LET OP of OVERGESLAGEN (geel) of MISLUKT (rood); het woord staat er altijd, de kleur is nooit het enige teken. Daaronder hooguit een paar regels uitleg. Als laatste één regel `Resultaat:` (geslaagd, met het aantal LET OP uit de stappen als dat er is ("geslaagd (1 keer LET OP)"), mislukt bij stap n met het pad van het logbestand, niets gewijzigd, of bij `-Verify` het aantal). Alle vragen (ontbrekende waarden, het wachtwoord van het serviceaccount, de gebruikersnaam van de eerste beheerder) komen vóór de lijst; alleen het wachtwoord van de eerste beheerder vraagt de app zelf tijdens die stap. Een herhaalde run die niets hoeft te doen, zegt "Er is niets te wijzigen." en vraagt niets.
- **Bevestigen:** alleen **J** of **j** gaat door; al het andere (ook Enter) stopt met "Niet bevestigd. Er is niets gewijzigd." en afsluitcode 1. Er komt geen Engelse vraag van PowerShell meer. `-Yes` draait zonder vraag (voor een herhaalbare of geplande uitvoer; werkt ook via `powershell -File`); `-Confirm:$false` (binnen een PowerShell-venster) betekent hetzelfde. `-Confirm` vraagt per stap die iets wijzigt (`[3/6] App pool stoppen. Doorgaan? (J/N):`; de stap *Controleren met de controles van -Verify* leest alleen en vraagt niets); een N stopt bij die stap, behalve bij een stap die mag worden overgeslagen (het opruimen van de kopie na `-Update`, het testcertificaat bij `-Remove`): die wordt OVERGESLAGEN. `-Yes` en `-Confirm` samen weigert het script. Zonder interactieve sessie (bijvoorbeeld een geplande taak of `powershell -NonInteractive`) en zonder `-Yes` stopt het script met "Er kan niet om een bevestiging worden gevraagd (geen interactieve sessie)." in plaats van te wachten.
- **Logbestand** van het script: `<logmap>\uitrolscript-<datum>-<tijd>.log` (en `uitrolscript-update-…`, `-verify-…`, `-remove-…`; zolang de logmap er nog niet is, en bij `-CheckPackage`, in `%TEMP%`). Daarin staan de details die niet meer op het scherm komen: de bestandslijst van het pakket, de tijdelijke map, de volledige commit, de controlesom, de uitvoer van `icacls`, `curl` en de app-commando's, de instellingen van IIS, de antwoorden op de vragen (nooit een wachtwoord) en per stap "Uitgevoerd: …". Er komen geen wachtwoorden of geheimen in. **Afsluitcode:** 0 gelukt (ook "Er is niets te wijzigen." en `-WhatIf`), 1 gestopt (controle vooraf, fout of niet bevestigd), 2 een of meer controles van `-Verify` mislukt (ook als laatste stap van installeren of `-Update`).

**Parameters**

| Parameter | Betekenis | Standaard |
|---|---|---|
| `-Package` | Het zip-bestand (Install en `-Update`); het `.sha256`-bestand moet ernaast staan | gevraagd |
| `-ExpectedSha256` | De apart doorgegeven controlesom; wint van het `.sha256`-bestand | uit het `.sha256`-bestand |
| `-ProgramFolder` | De programmamap, bijvoorbeeld `D:\DeskSlot\app` | gevraagd |
| `-DataFolder` | Een aparte datamap, bijvoorbeeld `D:\DeskSlot\data`; dan schrijft het script `appsettings.Production.json` met het absolute databasepad (8.1a) | `<programmamap>\data` |
| `-LogFolder` | De map voor het stdout-log (8.6b, stap 9) en het log van het script | `<programmamap>\logs` (het pad in de `web.config` van de publicatie) |
| `-SiteName`, `-AppPoolName` | De naam van de site en de app pool in IIS | `DeskSlot` (de app pool krijgt de naam van de site) |
| `-HostName`, `-Port` | De vaste hostnaam en de https-poort | gevraagd; `443` |
| `-CertificateThumbprint` | Het certificaat in `Cert:\LocalMachine\My`; zonder: een lijst met onderwerp, namen, vervaldatum, vingerafdruk en of het geschikt is | keuze uit de lijst |
| `-CreateTestCertificate` | **Alleen voor een testomgeving:** een zelfondertekend certificaat voor de hostnaam (90 dagen). `-Verify` meldt het als MISLUKT | uit |
| `-AppPoolIdentity` | `ApplicationPoolIdentity`, `DOMEIN\gmsa$` (aanbevolen voor Exchange) of `DOMEIN\account` (dan vraagt het script het wachtwoord verborgen; het staat daarna alleen versleuteld in de IIS-configuratie) | `ApplicationPoolIdentity` |
| `-AdminNetwork` | De IP-range(s) van het beheernetwerk, bijvoorbeeld `192.0.2.0/24` (meerdere met komma's) | gevraagd zolang er geen beperking is |
| `-AdminUser`, `-SkipFirstAdmin` | De eerste lokale beheerder; of de vraag overslaan. Gevraagd alleen bij een eerste installatie; bij een herhaalde run alleen met `-AdminUser` op de opdrachtregel (een naam uit het instellingenbestand zet dan geen nieuw wachtwoord) | gevraagd bij een eerste installatie (Enter = overslaan) |
| `-AllowClientWindows` | **Alleen proef:** Windows 10/11 met IIS toestaan | uit |
| `-CheckPackage` | Alleen het pakket controleren: de controlesom, het manifest, de inhoud en een proef met uitpakken (daarna weer verwijderd), en de Hosting Bundle. Op het scherm de versie en twee controles; in het logbestand (in `%TEMP%`) het pad, de controlesom, het aantal bestanden met alle namen, de tijdelijke map en per verwacht bestand gevonden of niet, met de reden. Wijzigt niets en vraagt **geen** administratorrechten | — |
| `-Yes` | Zonder vraag uitvoeren (voor een herhaalbare of geplande uitvoer); hetzelfde als `-Confirm:$false`. De tweede bevestiging van `-RemoveProgramFiles` blijft | uit (één vraag) |
| `-SettingsFile` | Een `.psd1`-bestand met de waarden hierboven (dezelfde namen, zonder streepje); een waarde op de opdrachtregel gaat voor; nooit een wachtwoord in het bestand. Voorbeeld: `tools\Deploy\instellingen.voorbeeld.psd1`. Een onbekende naam, een ongeldig bestand of een verkeerde poort stopt het script | — |
| `-Verify`, `-Update`, `-Remove`, `-RemoveProgramFiles` | Zie hieronder | — |

**Installeren** (zonder schakelaar). Het script doet dit in deze volgorde, en zet in de lijst alleen de stappen die echt iets veranderen; de kolom *Controle* is de checklist voor de beheerder.

| Stap | Wat het script doet | Controle door de beheerder |
|---|---|---|
| 1. Controle vooraf | Windows PowerShell 5.1, administrator, Windows Server 2022/2025, IIS met Web-Server en Web-AppInit, de ASP.NET Core Module, de controlesom van de zip, het manifest, de Hosting Bundle tegen de geteste versie, de mappen, de hostnaam, de identiteit (bestaat het account in het domein?), de IP-range, het certificaat (sleutel, geldig, naam, doel, keten en intrekking) en of een andere site de hostnaam al gebruikt. **Er wordt nog niets gewijzigd** | Het script toont de gevonden versies en het gekozen certificaat; stopt het, dan staat de reden erbij |
| 2. Mappen | Programmamap, `data` met `backup` en `keys`, en de logmap | — |
| 3. Programmabestanden | Kopieert de publicatie (met `manifest.json`). Staat er al dezelfde versie, dan niets; een andere versie: stop, gebruik `-Update` | — |
| 4. `appsettings.Production.json` | Alleen met `-DataFolder`: het absolute databasepad. Staat er al een ander pad, dan stopt het script | — |
| 5. App pool | No Managed Code, `startMode` AlwaysRunning, `idleTimeout` 0, `disallowOverlappingRotation` aan en `maxProcesses` 1 (in IIS-beheer *Disable Overlapped Recycle* = True en *Maximum Worker Processes* = 1: één proces, ook bij een recycle; het boekslot werkt alleen binnen één proces, en twee processen tegelijk kunnen dezelfde plek twee keer vergeven; TO 4), en de identiteit. `-Verify` controleert beide (*App pool* en *Eén proces*). Wat al klopt, blijft staan | — |
| 6. Rechten | Programmamap: alleen lezen en uitvoeren voor de app pool; datamap en logmap: wijzigen; overal Administrators en SYSTEM volledig, geen overerving, geen Users en geen persoonlijke accounts; alles in de datamap erft alleen van de map. Gecontroleerd met `icacls` | `icacls <datamap>` toont alleen de app pool, Administrators en SYSTEM |
| 7. IP-beperking | Is er nog geen beperking: `--set-ip-restriction` met de range van het beheernetwerk en daarna `--show-ip-restriction` (de tab *Instellingen* waarschuwt dan niet meer). Is er al een beperking (een herhaalde run), dan blijft die staan. De eerste regel van elk commando moet het databasepad van de site zijn | De uitvoer toont de range en "Gecontroleerd met --show-ip-restriction" |
| 8. Eerste beheerder | `--create-admin <naam>`; het wachtwoord vraagt de app zelf (verborgen); het script controleert de eerste regel (`Database: …`) | Log in op `https://<hostnaam>/admin/` vanaf een werkplek in het beheernetwerk en wijzig het wachtwoord |
| 9. Site | Alleen een https-binding op de hostnaam met SNI en het certificaat, het pad, de app pool en `preloadEnabled` | — |
| 10. Starten en -Verify | Start de app pool en de site, doet een eerste verzoek, wacht tot `/health` `ok` geeft (hooguit ongeveer een minuut) en voert de controles van `-Verify` uit (op het scherm alleen wat niet OK is) | "Resultaat: geslaagd." en na een eerste installatie de regel "Nog doen met de hand: de recycle-proef" |

**Geen http.** Het script maakt **geen http-binding** en meldt er een als MISLUKT. Reden: zonder binding is er geen onversleutelde toegang, ook niet tot het beheer; de beheercookie werkt toch alleen over https, en na het eerste https-bezoek stuurt de browser de hostnaam 30 dagen lang zelf naar https (HSTS). Doorsturen van http naar https zou een tweede onderdeel van IIS (URL Rewrite) of een extra binding vragen. Gebruikers krijgen daarom de link met `https://`.

**Herhalen.** Het script is herhaalbaar: een tweede run met dezelfde waarden verandert niets ("klopt al"), en zet een afwijking (bijvoorbeeld een extra account op de datamap of een gewijzigde instelling van de app pool) terug naar het model.

**Controleren: `-Verify`** (ook los te draaien, wijzigt niets; alleen `--show-ip-restriction` start de app kort als commando):

```
powershell -ExecutionPolicy Bypass -File .\Install-DeskSlot.ps1 -Verify -SiteName DeskSlot
```

De twintig controles, elk genummerd met OK, LET OP of MISLUKT (bij LET OP en MISLUKT de reden eronder): de versie (uit `manifest.json`), de app pool (de instellingen van stap 5 en gestart), de site (pad, `preloadEnabled`, gestart), de bindings (alleen https met SNI), het certificaat (geldig, naam, keten en intrekking), de rechten van programmamap, datamap en logmap, het https-antwoord op deze server met een vertrouwd certificaat en een HSTS-kop, de **beveiligingskoppen** van hetzelfde antwoord (elke kop van de app met de juiste waarde, de afgedwongen CSP en geen `Content-Security-Policy-Report-Only`, geen `Server:` en geen `X-Powered-By:`), de opstartfouten (gebeurtenis 1035 en 1007 van *IIS AspNetCore Module V2* in het logboek *Toepassing*), de sleutels in `keys`, één werkproces (en geen losse `DeskSlot.Web.exe` op dezelfde map), de map `licenses`, de database (dezelfde als die van de commando's) en de IP-beperking, Application Initialization, de **gezondheid** (`https://<hostnaam>/health` antwoordt op deze server 200 met `ok`) de **gebeurtenisbron** (de bron *DeskSlot* bestaat in het logboek *Toepassing*; 8.6d) en **Directory browsing** (staat het aan voor de site, dan MISLUKT; staat het uit maar is de rol *Web-Dir-Browsing* geïnstalleerd, dan LET OP, met `Uninstall-WindowsFeature Web-Dir-Browsing`; de waarde komt uit de effectieve configuratie van de site). De laatste regel is "Resultaat: geslaagd (20 van 20)."; een LET OP laat het resultaat geslaagd ("geslaagd (19 van 20 OK, 1 keer LET OP)", afsluitcode 0), een MISLUKT niet (afsluitcode 2). Nagekeken en **geen** eigen controle gekregen: de andere onderdelen die `Web-Server` standaard installeert (*Default Document*, *HTTP Errors*, *Static Content*, *HTTP Logging*, *Static Content Compression*, *Request Filtering*): ze geven geen inhoud prijs die de app niet zelf serveert (de module van ASP.NET Core neemt alle verzoeken over), en *Request Filtering* is juist een bescherming.

**De recycle-proef (met de hand; het script noemt hem na een eerste installatie op één regel, niet na `-Update` of `-Verify`): ingelogd blijven na een recycle.** Meld je aan op `/admin/` (lokaal) en in een tweede venster als gebruiker. Recycle dan als administrator de app pool: `Import-Module IISAdministration; (Get-IISServerManager).ApplicationPools['DeskSlot'].Recycle()` (of in IIS-beheer: *Application Pools* → *Recycle*). Ververs beide vensters: je moet nog aangemeld zijn (de sleutels staan in `keys`). Een SSO-beheerder moet na een recycle opnieuw aanmelden voor de rechten (de inactiviteit staat in het geheugen; TO 5.6).

**Identiteit van de app pool wijzigen (bijvoorbeeld naar een serviceaccount voor Exchange).** Draai het installatiescript opnieuw (geen `-Update`) met dezelfde waarden en de nieuwe identiteit, eerst met `-WhatIf`:

```
powershell -ExecutionPolicy Bypass -File .\Install-DeskSlot.ps1 -Package .\deskslot-<versie>-<commit>.zip -ProgramFolder <programmamap> -HostName <hostnaam> -SiteName DeskSlot -AppPoolIdentity DOMEIN\<serviceaccount> -SkipFirstAdmin -WhatIf
```

Daarna dezelfde regel zonder `-WhatIf` (het script vraagt het wachtwoord van het account verborgen; bij een gMSA, `DOMEIN\<gmsa>$`, niet), en tot slot `-Verify` (de rechten op de mappen staan dan op het nieuwe account). `-Update` neemt een andere identiteit **niet** over; die laat de app pool zoals hij is.

> **Aantekening:** met de standaardidentiteit (`IIS AppPool\<site>`) lukten vanaf de server de Kerberos-stappen van *Verbinding testen* op de tab *Agenda en e-mail*, maar de stap voor de agenda van de balie gaf `NoMailboxAccess`: naar buiten werkt die identiteit als het **computeraccount** van de server, en dat heeft geen FullAccess op de balie-postbus. Na het omzetten naar het domein-serviceaccount met FullAccess (8.7) slaagden alle stappen, ook het opzoeken van het adres. Gebruik voor de agendakoppeling dus een serviceaccount of gMSA, niet de standaardidentiteit.

**Bijwerken: `-Update`**

```
powershell -ExecutionPolicy Bypass -File .\Install-DeskSlot.ps1 -Update -Package .\deskslot-<nieuwe versie>-<commit>.zip -SiteName DeskSlot
```

1. Controle vooraf (zoals stap 1, met de controlesom van het nieuwe pakket), en welke bestanden van het pakket anders zijn dan in de programmamap (grootte en SHA-256). Zijn alle bestanden gelijk, de bron er en de app pool gestart, dan is er niets te wijzigen ("Versie … staat er al"). De lijst heeft normaal zes stappen: app pool stoppen, kopie van programma en database, programma vervangen, app pool starten en wachten op de app, controleren met de controles van `-Verify`, de kopie van de vorige versie opruimen.
2. De app pool stoppen en wachten tot het werkproces weg is (de site antwoordt dan even met 503).
3. Een kopie van de programmamap naar `<programmamap>-vorige` (zonder `data` en `logs`).
4. Een kopie van de database in `backup`: `app-before-update-yyyyMMdd-HHmmss.db` (met `-wal`/`-shm` als die er zijn), naast de kopieën die de app zelf maakt vóór een migratie (`app-before-migration-…`).
5. De nieuwe bestanden over de programmamap heen; `data`, `backup`, `keys`, `logs` en `appsettings.Production.json` blijven staan. Het script wist nooit de datamap.
6. De gebeurtenisbron *DeskSlot* in het logboek *Toepassing* aanmaken als die er nog niet is (een extra stap in de lijst; 8.6d). Daarna de app pool starten en `-Verify`. Bij een databasewijziging maakt de app bij de start zelf ook een kopie.
7. Werkt alles, dan verwijdert de laatste stap `<programmamap>-vorige` (met `-Confirm` kun je die stap overslaan). Werkt het niet, dan is die stap niet uitgevoerd, blijft de kopie staan en zegt de regel onder de mislukte stap waar de terugweg staat (de [Handleiding installatie](HANDLEIDING-INSTALLATIE.md), kopje "Zo update je later"); de opdrachten met de echte paden staan in het logbestand: app pool stoppen, `robocopy "<programmamap>-vorige" "<programmamap>" /E /XD data logs`, alleen bij een bijgewerkte database de kopie uit `backup` terugzetten (wat sinds de update is ingevoerd gaat dan verloren), app pool starten en opnieuw `-Verify`. Ga je zo terug naar een versie waarin het webadres van de app nog op *Agenda en e-mail* › *Verbinding* stond, dan is het daar leeg (zet je ook de kopie van de database van vóór de update terug, dan staat het er nog). Vul het dan daar opnieuw in.

**Verwijderen: `-Remove`.** De gebeurtenisbron *DeskSlot* blijft staan, zodat oude meldingen leesbaar blijven; verwijderen is een bewuste stap met de hand (`Remove-EventLog -Source DeskSlot`, PowerShell als administrator). Verwijdert na de ene vraag alleen de site (met de binding en de certificaatkoppeling) en de app pool, en een testcertificaat van het script. Met `-RemoveProgramFiles` en een **tweede bevestiging** (J/N, tijdens die stap, ook met `-Yes`; zonder interactieve sessie blijven de bestanden staan, OVERGESLAGEN) ook de programmabestanden en `<programmamap>-vorige`. Aan het eind de regel "Blijven staan (het script verwijdert nooit gegevens): …". De datamap (database, `backup`, `keys`) en de logmap blijven altijd staan, en dus ook de programmamap als die mappen erin staan; gegevens verwijdert het script nooit. Wat blijft staan en hoe je het zelf verwijdert: de [Handleiding installatie](HANDLEIDING-INSTALLATIE.md), kopje "Zo verwijder je alles" (een database en de map `keys` altijd samen bewaren of samen verwijderen).

#### 8.6b Met de hand (terugval)

> **Deze stappen met de hand zijn getest op Windows 11 met IIS (clientversie).** Op Windows Server is de installatie met het uitrolscript getest (8.6a). Niet getest: certificaten van een interne CA, Kerberos naar Exchange, een service-account als app-poolidentiteit, en het gedrag van *AlwaysRunning* en *Application Initialization* over langere tijd. **Wel getest** (tweede ronde, zelfde dag): de strenge datamap zonder Users en zonder eigen account (stap 6), de sleutels in `data\keys`, ingelogd blijven na een herstart, de commando's vanuit een gewone prompt (duidelijke weigering) en als administrator, en de startfout bij ontbrekende schrijfrechten (stap 9).

Alle commando's in **PowerShell als administrator**. De voorbeelden gebruiken `D:\DeskSlot`, de site- en app-poolnaam `DeskSlot` en de hostnaam `deskslot.voorbeeld.nl`; vervang ze door jullie eigen waarden. Zet die eigen waarden nooit in Git.

**1. IIS-onderdelen.** Op Windows Server:
```
Install-WindowsFeature Web-Server, Web-AppInit, Web-Mgmt-Console
```
*Web-AppInit* (Application Initialization) is nodig voor `preloadEnabled` (stap 6). Op Windows 11 heten de onderdelen *IIS-WebServerRole*, *IIS-ApplicationInit* en *IIS-ManagementConsole* (Windows-onderdelen in- of uitschakelen). In de proef was IIS al aanwezig; deze installatiestap zelf is niet opnieuw uitgevoerd.

**2. Hosting Bundle.** Zie 8.2: installeren **ná** IIS, daarna `net stop was /y` en `net start w3svc`. Controle: `%ProgramFiles%\IIS\Asp.Net Core Module\V2\aspnetcorev2.dll` bestaat en `dotnet --list-runtimes` toont `Microsoft.AspNetCore.App 10.0.x`.

**3. Map-indeling.** Kopieer de publicatiemap (8.1) naar de programmamap. De app maakt `data` zelf aan, maar maak hem vooraf, zodat je de rechten kunt zetten:

| Map | Inhoud | Rechten app-poolidentiteit |
|---|---|---|
| `D:\DeskSlot\app` | programma (`DeskSlot.Web.exe`, `web.config`, `wwwroot`) | lezen en uitvoeren |
| `D:\DeskSlot\app\data` | `app.db` (plus `app.db-wal` en `app.db-shm`); strenger dan de rest: **geen** toegang voor Users (stap 6) | **wijzigen** |
| `D:\DeskSlot\app\data\backup` | de dagelijkse back-ups (`app-daily-…`) en de kopieën vóór een migratie (`app-before-migration-…`) of update (`app-before-update-…`); de app ruimt ze zelf op (8.9) | wijzigen (erft van `data`) |
| `D:\DeskSlot\app\data\keys` | sleutels van de app (login-cookie, versleutelde geheimen); maakt de app zelf aan | wijzigen (erft van `data`) |
| `D:\DeskSlot\logs` | stdout-log, alleen als je dat aanzet (stap 9) | **wijzigen** |

Let op: `backup` en `keys` staan **in** `data`, naast het databasebestand. Kies je met `appsettings.Production.json` een eigen datamap (8.1a), dan geldt hetzelfde voor die map.

```
New-Item -ItemType Directory -Force D:\DeskSlot\app\data\backup, D:\DeskSlot\logs
```

**4. Overgeërfde rechten controleren.** Kijk eerst wat de map van zijn bovenliggende map erft:
```
icacls D:\DeskSlot
```
Staat daar `NT AUTHORITY\Authenticated Users:(I)(OI)(CI)(IO)(M)` (of een andere brede groep met `M` of `F`), dan mag **elk** account, ook de app pool, overal in de map schrijven. Dat is de standaard voor zelfgemaakte mappen direct onder de root van een NTFS-schijf (in de proef onder `C:\`). Verbreek dan de overerving en verwijder die groep (`S-1-5-11` is *Authenticated Users*):
```
icacls D:\DeskSlot /inheritance:d
icacls D:\DeskSlot /remove:g "*S-1-5-11" /t /c
```
Daarna houden Administrators en SYSTEM volledige rechten en Users alleen lezen. Controleer opnieuw met `icacls`.

**5. App pool.** No Managed Code (de .NET-runtime komt uit de Hosting Bundle, niet uit IIS):
```
& "$env:windir\System32\inetsrv\appcmd.exe" add apppool /name:DeskSlot /managedRuntimeVersion:"" /managedPipelineMode:Integrated
```
Getest met de standaardidentiteit *ApplicationPoolIdentity* (`IIS AppPool\DeskSlot`). Voor Exchange komt hier later het service-account (TO 7); dat is niet getest.

**Altijd maar één proces (nog niet getest).** De app bewaakt de capaciteit met een slot in het geheugen (TO 4). Dat klopt alleen als er nooit twee processen van de app tegelijk draaien. Daarom horen bij deze app pool twee instellingen:
- **Geen overlappende recycle:** standaard start IIS bij een recycle eerst een nieuw proces en stopt het oude pas daarna, zodat er kort twee naast elkaar draaien. Zet dat uit (`disallowOverlappingRotation`; in IIS-beheer: *Recycling* → *Disable Overlapped Recycle* = True).
- **Geen web garden:** maximaal één werkproces (`maxProcesses` = 1, de standaard; in IIS-beheer *Process Model* → *Maximum Worker Processes* = 1). Twee processen tegelijk kunnen dezelfde plek twee keer vergeven, omdat het boekslot alleen binnen één proces werkt.
```
& "$env:windir\System32\inetsrv\appcmd.exe" set apppool DeskSlot /recycling.disallowOverlappingRotation:true /processModel.maxProcesses:1
```
Controleren: `& "$env:windir\System32\inetsrv\appcmd.exe" list apppool DeskSlot /config` moet `disallowOverlappingRotation="true"` tonen (staat het er niet bij, dan geldt de standaard: false), en geen `maxProcesses` hoger dan 1. Het uitrolscript zet en controleert dit; bij een inrichting met de hand moet je het zelf doen, want de standaard van IIS is overlappend.

**6. Rechten voor de app-poolidentiteit.** Lezen en uitvoeren op de programmamap, wijzigen **alleen** op `data` en `logs`:
```
icacls D:\DeskSlot\app  /grant "IIS AppPool\DeskSlot:(OI)(CI)RX"
icacls D:\DeskSlot\app\data /grant "IIS AppPool\DeskSlot:(OI)(CI)M"
icacls D:\DeskSlot\logs /grant "IIS AppPool\DeskSlot:(OI)(CI)M"
```
Gebruik je een service-account als identiteit, vervang dan `IIS AppPool\DeskSlot` door dat account.

**De datamap strenger dan de groep Users (verplicht).** In `data` staan de database met persoonsgegevens en de sleutels van de app (`keys`). **De beveiliging van die sleutels leunt volledig op deze mapbeveiliging:** ze zijn versleuteld met DPAPI op machineniveau, en dat betekent dat elk account op de server dat de bestanden kan lezen, ze ook kan ontsleutelen (en daarmee bijvoorbeeld het SSO-clientgeheim). Na stap 4 erft `data` nog *Users: lezen* van de bovenliggende map, en soms ook rechten voor het account dat de map maakte. Verbreek daarom ook op `data` de overerving en verwijder Users (`S-1-5-32-545`) en eventuele persoonlijke accounts, zodat alleen de app-poolidentiteit (wijzigen), Administrators en SYSTEM (volledig) overblijven:
```
icacls D:\DeskSlot\app\data /inheritance:d
icacls D:\DeskSlot\app\data /remove:g "*S-1-5-32-545" /t /c
icacls D:\DeskSlot\app\data
```
De laatste regel moet alleen `IIS APPPOOL\DeskSlot`, `BUILTIN\Administrators` en `NT AUTHORITY\SYSTEM` tonen (de app pool mag twee keer voorkomen). Staat er nog een persoonlijk account, haal het dan weg met `icacls D:\DeskSlot\app\data /remove:g "<domein>\<account>" /t /c`. Zo getest in de proef (tweede ronde). Gevolg: de commando's van stap 8 werken alleen in PowerShell **als administrator**. Geef je eigen account geen rechten op `data` om dat te omzeilen.

**7. Site en binding (https).** De beheerlogin gebruikt een cookie met de vlag `Secure`: buiten Development stuurt de browser die alleen over **https** mee. Over http lijkt inloggen te lukken, maar je komt direct terug op het inlogscherm. *Pas op bij testen:* op `http://localhost` werkt het wél, omdat browsers `localhost` als veilig behandelen; via een gewone hostnaam over http niet (zo vastgesteld in de proef). Test daarom altijd via de echte hostnaam.
```
& "$env:windir\System32\inetsrv\appcmd.exe" add site /name:DeskSlot /bindings:"https/*:443:deskslot.voorbeeld.nl" /physicalPath:D:\DeskSlot\app
& "$env:windir\System32\inetsrv\appcmd.exe" set app "DeskSlot/" /applicationPool:DeskSlot
```
Koppel het certificaat van de interne CA (8.3) aan de binding, bijvoorbeeld in IIS-beheer (*Site* → *Bindings* → *https* → *SSL certificate*, en vink *Require Server Name Indication* aan bij een hostnaam). In de proef is in plaats daarvan een zelfondertekend testcertificaat voor `localhost` gebruikt (`New-SelfSignedCertificate` en `netsh http add sslcert`); de browser waarschuwt dan, wat bij een test acceptabel is maar op de server niet. Een http-binding is niet nodig; wil je er een (alleen om door te sturen naar https), dan valt dat buiten deze proef.

De app stuurt buiten Development over https een HSTS-kop (30 dagen, alleen voor deze hostnaam). Daarna gaat de browser voor die hostnaam 30 dagen lang altijd naar https, ook als je http intypt. Dat is de bedoeling op de server.

**Let op bij testen met https op `localhost` (HSTS).** Een browser onthoudt HSTS per hostnaam, ongeacht de poort. Heeft een browser ooit een HSTS-kop voor `localhost` gekregen (bijvoorbeeld bij een https-proef zoals de IIS-proef, of van een ander programma), dan stuurt hij daarna ook `http://localhost:5080` naar https, en lijkt de ontwikkelversie onbereikbaar. De app zelf stuurt geen HSTS in Development, en ook buiten Development niet voor `localhost`, `127.0.0.1` en `[::1]` (standaard van ASP.NET). Wissen in Edge: open `edge://net-internals/#hsts`, vul bij *Delete domain security policies* `localhost` in en klik *Delete* (in Chrome: `chrome://net-internals/#hsts`).

Voor de achtergrondtaken (later: Exchange, herinneringen) hoort de app altijd te draaien (TO 14.1). **Niet getest in de proef** (Application Initialization was niet geïnstalleerd):
```
& "$env:windir\System32\inetsrv\appcmd.exe" set apppool DeskSlot /startMode:AlwaysRunning /processModel.idleTimeout:00:00:00
& "$env:windir\System32\inetsrv\appcmd.exe" set app "DeskSlot/" /preloadEnabled:true
```

**8. Eerste start en eerste beheerder.** Open de site één keer in de browser (de app maakt dan `data\app.db` aan), of maak meteen de beheerder aan; het commando maakt de database zo nodig zelf. Vanuit welke map ook:
```
D:\DeskSlot\app\DeskSlot.Web.exe --create-admin <gebruikersnaam>
```
De eerste regel van de uitvoer moet `Database: D:\DeskSlot\app\data\app.db` zijn, hetzelfde pad als dat van de site (in de proef bevestigd, ook terwijl de site draaide). Gebruik PowerShell **als administrator**. Vanuit een gewone prompt stopt het commando vóór de wachtwoordvraag met *"Het commando kan niet schrijven in de map … en stopt daarom. Er is niets gewijzigd."*, met je account en de oplossing (opnieuw als administrator). Beide zijn getest in de proef. Log daarna in op `https://deskslot.voorbeeld.nl/admin/`, wijzig het wachtwoord en stel op de tab *Instellingen* de organisatienaam, tijdzone en IP-ranges in (8.5). Zolang er geen beheerder is, noemt de startmelding in het log het volledige pad naar `DeskSlot.Web.exe --create-admin`.

**8a. IP-beperking instellen (verplicht vóór ingebruikname).** Stel op de tab *Instellingen* bij *Toegestane IP-adressen en ranges voor lokaal inloggen en beheer* de range van het beheernetwerk in (bijv. `192.0.2.0/24`; alleen de werkplekken van beheerders en baliemedewerkers). Geldt voor lokaal inloggen en voor de beheerrechten van SSO-gebruikers (beheerder en baliemedewerker); gewone gebruikers die een afspraak maken worden niet beperkt. Reden: zonder beperking kan iedereen die het inlogscherm bereikt, een bestaand lokaal account met 5 foute pogingen 15 minuten vergrendelen, en wachtwoorden proberen (beperkt tot 10 pogingen per minuut per adres). Zolang er geen beperking is (`0.0.0.0`), toont de tab buiten Development de waarschuwing "Let op: er is geen IP-beperking ingesteld. Lokaal inloggen is nu vanaf elk adres mogelijk. Stel de IP-range van het beheernetwerk in voordat de applicatie in gebruik wordt genomen." Let op: het adres dat de app ziet is het adres van de directe verbinding. Staat er een proxy, loadbalancer of ZTNA-gateway vóór de app, dan ziet de app alleen dat adres (zie *Achter een proxy of load balancer* in 8.5 en TO 5.5); controleer onder *Je bent nu verbonden vanaf* welk adres de app van jouw werkplek ziet, vóór je opslaat. Buitengesloten? Gebruik het noodcommando `--reset-ip-restriction` (8.5).

**9. Als het niet start of niet werkt.**
- **HTTP-fout 500.30** ("ASP.NET Core app failed to start"): de app stopte bij het opstarten. Kijk in *Logboeken* → *Windows-logboeken* → *Toepassing*, bron **IIS AspNetCore Module V2** (start en stop) en **.NET Runtime** (meldingen van de app zelf). Daar staat vaak alleen de categorie; de volledige melding staat in het stdout-log.
- **Stdout-log aanzetten** (tijdelijk): zet in `D:\DeskSlot\app\web.config` bij `<aspNetCore ...>`:
  ```
  stdoutLogEnabled="true" stdoutLogFile="D:\DeskSlot\logs\stdout"
  ```
  De app pool moet wijzigrechten op `logs` hebben (stap 6). Na de volgende aanvraag verschijnt `stdout_<datum>_<proces>.log`. Het log wordt met vertraging geschreven (gebufferd) en groeit zonder grens. **Zet het daarom na het onderzoek weer uit** (`stdoutLogEnabled="false"`) en ruim de bestanden op. Een update overschrijft `web.config` en zet het log ook weer uit. Databaseopdrachten komen er niet meer in: EF Core logt alleen waarschuwingen en fouten.
- **HTTP-fout 500.30 en in het logboek gebeurtenis 1035 met "De app kan niet schrijven in de map …"**: de app-poolidentiteit mag niet schrijven in `data`, `backup` of `keys`. De app controleert dat bij elke start, vóór hij de database opent, en start dan niet. Je ziet:
  - in *Logboeken* → *Windows-logboeken* → *Toepassing*, bron **IIS AspNetCore Module V2**, gebeurtenis **1035** (Fout): *"… has exited from Program.Main with exit code = '1'. First 30KB characters of captured stdout and stderr logs:"*, gevolgd door de Nederlandse melding met de map, het account (bijvoorbeeld `IIS APPPOOL\DeskSlot`) en de `icacls`-opdracht die het oplost. Dit komt in het logboek ook als het stdout-log uit staat;
  - op hetzelfde moment gebeurtenis **1007** (*"failed to load coreclr … CLR worker thread exited prematurely"*): dat is het standaardbericht van IIS bij elke startfout; de oorzaak staat in 1035.

  Voer de `icacls`-opdracht uit de melding uit (als administrator; gebruik `/grant:r` in plaats van `/grant` als er al een alleen-lezen-regel voor de app pool staat), controleer met `icacls D:\DeskSlot\app\data` en herstart de app pool (`Restart-WebAppPool -Name DeskSlot`). *Waarom deze controle:* zonder de controle zou de app wel starten en pagina's tonen, maar mislukte pas de eerste schrijfactie (inloggen) met alleen "Er ging iets mis" op het scherm en `SQLite Error 8: 'attempt to write a readonly database'` in het log. Zo vastgesteld in de eerste proef; de nieuwe melding is getest in de tweede.
- **"De sleutels in … zijn niet te gebruiken"** (ook gebeurtenis 1035): de app kan in `keys` schrijven, maar de sleutels werken niet, bijvoorbeeld omdat DPAPI op deze server niet beschikbaar is. Controleer de rechten op `data\keys`. Dit is niet in de proef voorgekomen.
- **Na een verhuizing of herstel op een andere server moet iedereen opnieuw inloggen**: dat is normaal. De sleutels zijn met DPAPI aan de oude server gebonden; de app maakt zelf een nieuwe sleutel. Versleutelde geheimen (het SSO-clientgeheim op de tab SSO) moeten dan opnieuw worden ingevoerd. De app start gewoon en het log meldt welke sleutels of geheimen onleesbaar zijn.
- Draait er een tweede kopie van de app (bijvoorbeeld een handmatig gestarte `DeskSlot.Web.exe`) op dezelfde database? Stop die; er mag maar één instantie draaien (TO 4).

**Inloggen blijft geldig na een herstart.** De sleutels voor de login-cookie staan in `data\keys`. Een herstart of recycle van de app pool (standaard elke 29 uur) en een update van de programmabestanden laten beheerders ingelogd (getest in de proef). Bij de eerste start van deze versie op een bestaande installatie moet iedereen één keer opnieuw inloggen.

**Een proef op een eigen pc.** `tools\Deploy\tests\Test-LocalIis.ps1` doet de proef op een eigen pc en ruimt alles weer op. Op een server horen het certificaat van de interne CA en de echte hostnaam erin, niet het testcertificaat.

#### 8.6c Uitrol-checklist (vast onderdeel van elke uitrol)

Loop deze lijst bij elke eerste uitrol en bij elke grote update na. Wat niet in een testomgeving te testen is, staat er ook in.

1. **`-Verify`**: "Resultaat: geslaagd (20 van 20)." (8.6a; een LET OP bij *Directory browsing* oplossen met `Uninstall-WindowsFeature Web-Dir-Browsing`), en de recycle-proef met de hand.
2. **IP-beperking** van het beheernetwerk ingesteld (8.6a stap 7; de tab *Instellingen* toont geen waarschuwing) en een inlogpoging van buiten die range wordt geweigerd (8.4, regel 8).
3. **ZTNA-firewall of proxy en client-IP (niet in een testomgeving te testen; zie 8.4 regel 9):** beheerders en baliemedewerkers werken via vaste beheerwerkplekken of beheerservers die rechtstreeks bij de server komen, en alleen die adressen staan in de IP-beperking, nooit het adres van de firewall. Controleer vanaf een beheerserver dat de rechten werken, en vanaf een werkplek achter de firewall dat een SSO-gebruiker met een rol geen rechten krijgt en lokaal inloggen wordt geweigerd. Daarnaast: kijk op de tab *Instellingen* bij *Je bent nu verbonden vanaf* welk adres de app ziet, vanaf een beheerwerkplek en via de ZTNA-gateway (8.4, regel 9). Ziet de app voor iedereen hetzelfde adres, dan werkt de IP-beperking niet per werkplek en delen alle gebruikers één teller voor de limieten; dat vraagt een aanpassing in de app (vertrouwde proxy-adressen, TO 5.5). Nooit `X-Forwarded-For` zomaar vertrouwen.
4. **Eén vaste hostnaam**: de app is alleen via die naam bereikbaar; de redirect URI en het terugkeeradres bij de SSO-aanbieder gebruiken dezelfde naam (een alias of het IP-adres werkt niet).
5. **Afmelden bij de aanbieder**: bij ADFS staat het terugkeeradres na afmelden (`https://<hostnaam>/`) bij de Redirect URI's van de servertoepassing (INSTRUCTIES-ADFS 3b); controleer met *Verbinding testen* op de tab SSO (stap g en h) en één keer afmelden.
6. **Het id_token** blijft binnen 4096 tekens: zoek in het log naar "Het id_token van een aanmelding is groter dan de grens voor de sessiecookie"; staat die melding er, dan stuurt ADFS na afmelden mogelijk niet terug naar de app.
7. **PDF-rapport**: de map `licenses` met `LICENSE-LiberationSans.txt` staat in de programmamap (`-Verify`: Licenties); het herzieningspunt van PDFsharp/MigraDoc (vast op 6.2.4, MIT) is bij de eerste uitrol en daarna jaarlijks beoordeeld, ook op beveiligingsmeldingen (THIRD-PARTY.md, 1.1).
8. **Eén proces**: `-Verify` OK bij *App pool* (geen overlappende recycle, `maxProcesses` 1) en *Eén proces*.
9. **Back-up** (8.9): op de tab *Instellingen*, blok *Back-up*, staat een geslaagde back-up (na de eerste start binnen enkele minuten) en die staat in de lijst; de serverback-up neemt `data` met `backup` en `keys` mee, met dezelfde strenge rechten, en loopt ná het tijdstip van de app (ONDERHOUD-EN-BEVEILIGING 5); en een **herstelproef** volgens 8.9 is gedaan (op een testserver); op een testserver ook de **proef met een map zonder rechten** (8.9: `(WD,AD)` en `(RD)`, daarna teruggezet met `/remove:d` en gecontroleerd met `icacls`).
10. **Vaste vervolgtests (a en b zijn met een domein-serviceaccount getest, een gMSA nog niet):**
    - a. een **serviceaccount of gMSA** als identiteit van de app pool (`-AppPoolIdentity`, zie 8.6a, *Identiteit van de app pool wijzigen*), en daarna `-Verify` (de rechten staan dan op dat account);
    - b. **Kerberos naar Exchange**: op de tab *Agenda en e-mail* *Verbinding testen* (alle stappen *Gelukt*; met de standaardidentiteit geeft de agenda van de balie `NoMailboxAccess`) en één afspraak die in de balie-agenda verschijnt;
    - c. **SSO en afmelden met de echte hostnaam** (getest vanaf een IIS-server: redirect URI en terugkeeradres bij ADFS, *Verbinding testen*, aanmelden en afmelden, met een Application Group uit INSTRUCTIES-ADFS sectie 10); bij elke nieuwe hostnaam opnieuw: bij ADFS de redirect URI `https://<hostnaam>/signin-oidc` en het terugkeeradres `https://<hostnaam>/` van de servertoepassing (INSTRUCTIES-ADFS 3 en 3b); dan *Verbinding testen* op de tab SSO, aanmelden met SSO en afmelden;
    - d. **de PDF onder IIS**: op het tabblad *Afspraken* een PDF maken en openen (lettertype, liggend A4);
    - e. **gedrag over uren**: na een nacht (of na de standaardrecycle van 29 uur) zonder bezoekers is de site direct bereikbaar, staat er één werkproces en blijven de sessies geldig (`-Verify`).
11. **Onderhoudsroutine** afgesproken met het serverteam (ONDERHOUD-EN-BEVEILIGING 7): wie de Windows-updates, de Hosting Bundle en de app-updates doet, hoe vaak, in welke volgorde, niet tijdens een actie, en daarna altijd `-Verify` en de recycle-proef.
12. **Noodprocedure voor de actiedag** met de balie doorgenomen (FO 8.6): aan het einde van elke werkdag de PDF "Afspraken per dag" van de volgende dag afdrukken; bij uitval werkt de balie met die lijst, en nieuwe afspraken worden met de hand bijgehouden en later in het systeem gezet.
13. **Proefboeking** op de echte server door een paar mensen tegelijk (dezelfde dienst en hetzelfde tijdstip): het aantal boekingen blijft binnen de plekken. De belastingtest in `dotnet test` toetst alleen de logica en SQLite, niet IIS, het netwerk of de ZTNA-firewall; deze proef blijft dus nodig. Het plafond per IP-adres is 20.000 verzoeken per minuut: in de belastingtest genoeg voor 2000 gebruikers binnen één minuut vanaf één adres, zonder 429. Of dat plafond voor alle gebruikers samen geldt, hangt af van hoe de ZTNA-firewall het client-IP doorgeeft (punt 3).
14. **Bewaartermijn** (FO 12.3, TO 11.3): op de tab *Instellingen*, blok *Bewaartermijn*, eerst de termijnen controleren (standaard 12 maanden, de auditlog ook) en **Voorbeeld** bekijken: klopt het aantal per soort met wat je verwacht? Pas daarna **Nu uitvoeren** of *Automatisch opruimen* aanzetten (standaard staat het uit). Zet het aan vóór de eerste echte gegevens ouder zijn dan de termijn, en kijk de dag erna of de laatste run *geslaagd* is. Bedenk dat de back-ups de gegevens nog 14 of 30 dagen bevatten, en de serverback-up van de organisatie mogelijk langer (8.9).
15. **Gegevensoverzicht voor de FG**: stel eerst de bewaartermijnen in (punt 14), open dan het tabblad *Gegevensoverzicht*, kies **Afdrukken** (of *Opslaan als PDF*) en geef het, met `docs/GEGEVENSOVERZICHT.md`, aan de functionaris gegevensbescherming. Het blok *Door de organisatie in te vullen* (rechtsgrond, verwerkingsverantwoordelijke en verwerker, verwerkingsregister, DPIA, de termijnen van de serverback-up, de IIS-logbestanden en de postbussen) vult de organisatie zelf in; de app beweert daar niets over. Doe dit opnieuw na een wijziging van de termijnen.
16. **Bewaking aangesloten** (8.6d): het bewakingssysteem van de organisatie vraagt `https://<hostnaam>/health` op en alarmeert bij iets anders dan 200 met `ok`, en het leest het logboek *Toepassing*, bron *DeskSlot*, met een alarm op 1001, 1002, 1003 en 1004. `-Verify` geeft OK bij *Gezondheid* en *Gebeurtenisbron*.
17. **Tekst van de afspraak** (8.11): op de pagina *Instellingen*, tabblad *Algemeen*, staat het **Webadres van de app** op dezelfde hostnaam als de redirect-URI bij de SSO-aanbieder (punt 4), zonder waarschuwing over een andere naam, en op de tab *Agenda en e-mail* is de standaardtekst bekeken met **Voorbeeld van de afspraak**. Bekijk één echte uitnodiging in Outlook (desktop), in OWA en op de telefoon, ook in een donkere weergave, en klik de link (na SSO opent *Je afspraken*). Niet getest: een uitnodiging naar een andere organisatie via SMTP (hoe hun mailprogramma de opmaak toont).
18. **Beveiligingskoppen en CSP** (8.4, regel 4 tot en met 6): de koppen, de afgedwongen CSP en het ontbreken van `Server:` en `X-Powered-By:` controleert `-Verify` zelf (*Beveiligingskoppen*). Met de hand blijft alleen: een `POST` zonder de eigen kopregel geeft 403 (`-Verify` doet bewust alleen leesverzoeken).
19. **Lokale beheersessies**: na de update moet elke beheerder één keer opnieuw inloggen (sessies van vóór de beveiligingsstempel worden beëindigd). Een wachtwoordwijziging in één venster beëindigt een sessie van hetzelfde account in een ander venster.
20. **Herinneringen** (8.11): Send As voor het serviceaccount op de balie-postbus is gegeven en gecontroleerd (8.7, punt 7, met `Get-ADPermission`); **Testmail versturen** komt aan, met de opmaak in Outlook, OWA en op de telefoon (ook donker); de tekst en het voorvoegsel van het onderwerp zijn bekeken (en de regels in de mailgateway kennen het voorvoegsel); pas daarna **Herinneringen versturen** aan. Controleer de dag erna de status (vandaag verstuurd, geen mislukte) en het Windows-logboek (geen 1005).
21. **Versleuteling van de datamap**: het volume met de datamap is versleuteld met BitLocker of een gelijkwaardige versleuteling (`Get-BitLockerVolume -MountPoint <schijf>:` geeft `ProtectionStatus` `On`). De app versleutelt de database niet zelf (gegevensoverzicht, *Door de organisatie in te vullen*).
22. **Versleutelde serverback-up**: de back-up van de server is versleuteld en staat op een plek die even goed beveiligd is als de server, met `data` en `keys` samen (8.9).
23. **Rechten van de datamap**: periodiek nagekeken, bijvoorbeeld na elke updateronde, met `-Verify` (*Rechten datamap* OK) of `icacls <datamap>`; vastgelegd in de onderhoudsroutine (punt 11).
24. **Hersteltest met `keys`**: een kopie van `data` met `keys` is op een testserver teruggezet en daar is ingelogd, met de SSO-instellingen nog leesbaar (8.9, *Herstelproef*).

#### 8.6d Bewaking: /health en het Windows-logboek

**`/health`.** Een bewakingssysteem vraagt `https://<hostnaam>/health` op, zonder account. Het antwoord is alleen `ok` (HTTP 200) of `fout` (HTTP 503: de database is niet te lezen of te schrijven, of de datamap is niet beschrijfbaar). Een mislukte back-up of een agendakoppeling die niet werkt maakt `/health` niet rood; die staan in het logboek. De app onthoudt de uitkomst 10 seconden, en het eindpunt heeft een eigen limiet van 60 verzoeken per minuut per IP-adres: vraag het hooguit elke paar seconden op. Een voorbeeld vanaf een server of beheerpc (vervang de voorbeeldnaam door de echte hostnaam):

```
curl.exe -s -w " %{http_code}" https://deskslot.voorbeeld.nl/health
```

Verwacht: `ok 200`. In PowerShell: `(Invoke-WebRequest -UseBasicParsing https://deskslot.voorbeeld.nl/health).Content` geeft `ok` (bij 503 geeft PowerShell een fout).

**Windows-logboek.** De app schrijft vaste meldingen in het logboek *Toepassing* onder de bron *DeskSlot*. De bron maakt het uitrolscript als administrator, bij installeren en bij `-Update` (met bevestiging; bestaat hij al, dan gebeurt er niets). Zonder bron werkt de app gewoon; dan staan de meldingen alleen in het gewone log. Lezen: *Logboeken* (`eventvwr.msc`) → *Windows-logboeken* → *Toepassing* → *Huidig logboek filteren* → *Gebeurtenisbronnen*: *DeskSlot*. Of in PowerShell:

```
Get-WinEvent -FilterHashtable @{ LogName = 'Application'; ProviderName = 'DeskSlot' } -MaxEvents 20 | Format-List TimeCreated, Id, LevelDisplayName, Message
```

De nummers (wat je doet bij 1001 tot en met 1004: ONDERHOUD-EN-BEVEILIGING 9):

| Nummer | Soort | Wanneer |
|---|---|---|
| 1001 | Fout | De automatische back-up is mislukt, ook na de drie herhaalpogingen (niet bij elke poging; **Nu back-up maken** telt niet). |
| 1002 | Fout | De automatische opschoontaak voor de bewaartermijn is mislukt (**Nu uitvoeren** telt niet). |
| 1003 | Fout | De database is niet te lezen of te schrijven, of de datamap is niet beschrijfbaar (dezelfde controle als `/health`). |
| 1004 | Waarschuwing | De agendakoppeling staat aan en er wachten al minstens 4 uur afspraken op Exchange zonder dat er sindsdien iets is gelukt (met het aantal wachtende en mislukte afspraken en hoe lang al). |
| 1005 | Waarschuwing | Herinneringen per e-mail worden niet verstuurd: het serviceaccount mag niet versturen als de balie-postbus (Send As ontbreekt). De melding noemt hoeveel herinneringen wachten; ze gaan niet verloren. Geef Send As (8.7, punt 7); na het volgende geslaagde versturen volgt 1900. |
| 1006 | Fout | Het dagrapport per e-mail van een datum is niet verstuurd: na de herhaalpogingen, of meteen bij een blijvende fout zoals een ontbrekend Send As-recht. De melding noemt de datum en de soort fout; de reden staat op de tab *Agenda en e-mail*, blok *Dagrapport per e-mail*. Controleer Send As (8.7, punt 7) en de verbinding, en stuur het rapport zo nodig met **Nu mailen** op het tabblad *Afspraken*. |
| 1007 | Waarschuwing | Een concept van het dagrapport (of van **Nu mailen**) kon na een mislukte verzending niet worden verwijderd uit de map *Concepten* van de balie-postbus. De melding noemt de datum en de soort fout, nooit een adres; in de auditlog staat "concept niet verwijderd". De app verwijdert zo'n concept zelf bij een volgende verzending van het dagrapport, als het ouder is dan tien minuten. Komt de melding vaker, kijk dan in *Concepten* van de balie-postbus en controleer de verbinding en de rechten (8.7). |
| 1100 | Informatie | De app is gestart (versie en korte commit). |
| 1900 | Informatie | Herstel: het probleem van een eerdere melding (het nummer staat erin) is voorbij. |

Een probleem wordt gemeld bij het begin en daarna elke 4 uur zolang het duurt; als het over is volgt 1900 met het nummer erin. Dat wordt in het geheugen bijgehouden: na een herstart van de app wordt een probleem dat nog bestaat opnieuw gemeld. De meldingen bevatten geen namen, e-mailadressen of afspraken, alleen de soort fout, aantallen en duur.

### 8.7 Voorwaarden voor de Exchange-koppeling

De instellingen, de verbindingstest, het aanmaken van afspraken met uitnodiging, het verzetten en annuleren daarvan en het opzoeken van het actuele e-mailadres staan op de tab **Agenda en e-mail** en zijn getest met Exchange on-premises. Dit moet klaarstaan (TO 7 en 7.2). Zet nergens een wachtwoord of geheim van het serviceaccount in een bestand, script of document.

1. **Gedeelde balie-postbus** voor de agenda, de uitnodigingen, de herinneringen en het dagrapport. Collega's van de servicedesk krijgen toegang tot de postbus voor de reacties.
2. **Serviceaccount zonder eigen postbus**, als identiteit van de app pool (8.6, stap 5 en 6). Het krijgt **volledige toegang (Full Access) tot alleen de balie-postbus** (delegatie), bijvoorbeeld met `Add-MailboxPermission -Identity <balie-postbus> -User <serviceaccount> -AccessRights FullAccess -AutoMapping $false`. **Geen Send As voor uitnodigingen**, wel voor de herinneringen (zie punt 7). **Geen impersonation** (geen rol ApplicationImpersonation) en geen andere beheerdersrollen; de postbus bevat alleen agenda-inhoud. Geen domeinbeheer. Het account heeft het recht *Aanmelden als batchtaak* nodig.
3. **EWS-URL** als vaste instelling (op de tab Agenda en e-mail in het beheerportaal), bijvoorbeeld `https://mail.voorbeeld.nl/EWS/Exchange.asmx`. Autodiscover is een optie, niet de standaard.
4. **Root-certificaat van de interne CA** op de IIS-server in het certificaatarchief van de **computer** (*Vertrouwde basiscertificeringsinstanties*), handmatig of via groepsbeleid (zie 8.3).
5. **DNS en netwerk:** de IIS-server en de ontwikkel-pc gebruiken de **domeincontroller als DNS** en bereiken **poort 443** naar Exchange. Regels in het `hosts`-bestand zijn alleen tijdelijk, voor een testomgeving, en gaan weg zodra de DNS klopt.

6. **SPN controleren:** de naam in de EWS-URL moet een SPN `HTTP/<naam>` hebben bij het account waaronder Exchange (of de load balancer) Kerberos afhandelt. Controleer op een computer in het domein: `setspn -Q HTTP/mail.voorbeeld.nl` (met de echte naam). Zonder SPN mislukt stap e van de verbindingstest, en met "Alleen Kerberos" aan doet de app dan geen enkele aanroep.
7. **Send As: nodig voor de herinneringen, "Opnieuw uitnodigen", de e-mail bij annuleren door de balie en het dagrapport per e-mail, niet voor de uitnodigingen**. Zonder Send As mislukt de e-mail bij annuleren door de balie alleen voor die afspraak (de annulering zelf gaat door; op de pagina Afspraken met **Opnieuw proberen**). Zonder Send As mislukt bij het dagrapport alleen dat rapport (status in het blok *Dagrapport per e-mail* en melding 1006, 8.6d); de herinneringen blijven dan wachten (melding 1005). Zonder Send As faalt alleen het dagrapport, met de melding van `ErrorSendAsDenied`.
    - **Meldingen bij een mislukte verzending** (voor het geplande dagrapport, **Nu mailen** en **Testmail versturen**): bij `ErrorSendAsDenied` de zin over Send As hieronder; bij `ErrorIrresolvableConflict` "Exchange weigerde het concept van de e-mail (ErrorIrresolvableConflict). Controleer of het serviceaccount Send As heeft op de balie-postbus …", omdat Exchange die fout geeft in de minuten nadat Send As is gegeven of ingetrokken; bij een time-out "Exchange reageerde niet op tijd; probeer het opnieuw." (zonder Send As-hint: dat kan ook de eerste aanroep na een herstart zijn). De auditregel noemt de code en dezelfde zin, nooit een adres.
    - **Geen concept dat blijft staan**: mislukt het dagrapport of **Nu mailen** nadat het concept is gemaakt (de bijlage, het versturen, een time-out, de app die stopt), dan verwijdert de app het concept meteen. Lukt dat niet, dan melding 1007 (8.6d) en de auditregel "concept niet verwijderd"; bij de volgende verzending verwijdert de app concepten van het dagrapport die ouder zijn dan tien minuten. Hij herkent ze aan een verborgen eigenschap die alleen de app op zijn eigen concepten zet; andere concepten in de balie-postbus raakt hij nooit.
   - **Uitnodigingen:** geen Send As nodig. Exchange verstuurt de uitnodigingen voor afspraken in de agenda van de balie-postbus namens de balie, met alleen FullAccess (getest zonder directe Send As-regel voor het serviceaccount, alleen `NT AUTHORITY\SELF`; het account alleen lid van Domain Users; de server herstart). Send As geven verandert niets aan de uitnodigingen.
   - **Herinneringen (losse e-mail vanuit de balie-postbus):** nodig; met Send As voor het serviceaccount op de balie-postbus werken ze. Zonder Send As geeft Exchange `ErrorSendAsDenied`; de app toont dan op de tab *Agenda en e-mail*, blok *Herinneringen*: "Het serviceaccount mag niet versturen als de balie-postbus. Vraag de Exchange-beheerder om Send As voor het serviceaccount op de balie-postbus; zie TECHNISCHE-NASLAG 8.7.", zet melding 1005 in het Windows-logboek en laat de herinneringen wachten (ONDERHOUD-EN-BEVEILIGING 9). Die situatie zonder Send As is voor de herinneringen niet getest. Hetzelfde geldt voor de mail **Opnieuw uitnodigen** na *Niet verschenen*: zonder Send As wordt die uitnodiging *Mislukt* met dezelfde reden in de rij op de tab *Afspraken* (de andere mails gaan gewoon door; geen melding 1005), en de balie probeert het opnieuw met **Opnieuw proberen** zodra Send As er is.
   - **Send As geven** (Exchange Server SE, on-premises, in de Exchange Management Shell; vorm uit de Microsoft-documentatie *Manage permissions for recipients*). `-Identity` is de **naam** (Name) of de **DistinguishedName** van de balie-postbus, niet het e-mailadres; zoek die op met `Get-Recipient`:

     ```
     Get-Recipient -Identity balie@voorbeeld.nl | Format-List Name,DistinguishedName
     Add-ADPermission -Identity "<naam van de balie-postbus>" -User DOMEIN\<serviceaccount> -AccessRights ExtendedRight -ExtendedRights "Send As"
     ```

   - **Controleren** (het serviceaccount moet in de lijst staan, met `Deny` op `False`):

     ```
     Get-ADPermission -Identity "<naam van de balie-postbus>" | where {$_.ExtendedRights -like 'Send*'} | Format-Table -Auto User,Deny,ExtendedRights
     ```

     Daarna in het beheer: blok *Herinneringen*, **Testmail versturen** naar een eigen adres in de toegestane ontvangstdomeinen. Het kan even duren voordat Exchange het nieuwe recht ziet (de cache van de postbus): **een wijziging van Send As (geven of intrekken) kan tot ongeveer 15 minuten duren voordat Exchange haar toepast**. Lukt de testmail niet meteen, probeer het na een kwartier opnieuw; in die minuten kan Exchange ook `ErrorIrresolvableConflict` geven. In een testomgeving kan een herstart van de app pool helpen. **Herstart de Information Store (de service *Microsoft Exchange Information Store*) nooit op een productieserver om dit te versnellen:** dat haalt alle postbussen van die server even offline; wacht gewoon het kwartier af.
   - **Intrekken** (als het toch niet nodig blijkt): `Remove-ADPermission -Identity "<naam van de balie-postbus>" -User DOMEIN\<serviceaccount> -ExtendedRights "Send As"`.
   - **Terugval als Send As niet mag:** Send on Behalf (`Set-Mailbox -Identity <balie-postbus> -GrantSendOnBehalfTo @{Add="<serviceaccount>"}`): de mail toont dan "<serviceaccount> namens <balie>". De app is daar nog niet op getest; dat wordt een aparte stap.
   - **Geen kopie in Verzonden items:** de app maakt de herinnering eerst als concept in de map *Concepten* van de balie-postbus en verstuurt dat concept zonder kopie te bewaren. Een verzonden herinnering staat dus niet in de balie-postbus; terugvinden kan met de berichtentracering van Exchange (`Get-MessageTrackingLog`). Ziet een baliemedewerker kort een concept in *Concepten*, dan is dat een herinnering die net wordt verstuurd, of een die wacht (bijvoorbeeld zonder Send As); niet aan komen, de app ruimt het zelf op.
8. **Verbinding testen:** vul in het beheer op de tab **Agenda en e-mail** de EWS-URL, het adres van de balie-postbus en de toegestane ontvangstdomeinen in, sla op, en klik één keer op **Verbinding testen** (zolang de test loopt, staat de knop uit en staat er "Bezig met testen…"). Stap a tot en met g moeten **Gelukt** zijn. Stap h (adres opzoeken in de adreslijst) hoort ook **Gelukt** te zijn; lukt het opzoeken niet, dan geeft stap h alleen **Let op** en werkt de koppeling met het laatst bekende adres (punt 10). De test verstuurt niets. Send As controleert hij niet; voor uitnodigingen is dat ook niet nodig, voor de herinneringen test je het met **Testmail versturen** (punt 7).
9. **Op de ontwikkel-pc (geen lid van het domein):** start de app als het serviceaccount met `runas /netonly`. Alleen de netwerkaanmelding wordt dan het serviceaccount; de app gebruikt verder je eigen map en database. Geef de gebruikersnaam in **UPN-vorm** (`naam@domein`); met `DOMEIN\naam` valt Windows terug op NTLM. Windows vraagt het wachtwoord zelf; zet het nooit in een script of bestand. In een gewone PowerShell, op één regel:

   ```
   runas /netonly /user:serviceaccount@voorbeeld.nl "cmd /k cd /d C:\Dev\DeskSlot\src\DeskSlot.Web && dotnet run"
   ```

   Zet in een testomgeving op de tab **Agenda en e-mail** het **E-maildomein voor testgebruikers** op het domein van de testpostbussen, en zet dat domein ook bij de toegestane ontvangstdomeinen. Een testgebruiker `user1` (`/api/dev/login?sam=user1`) krijgt dan dat adres, en de uitnodiging komt in de postbus van `user1`. Dit veld bestaat alleen in Development.

   Er opent een nieuw venster waarin de app start. Stop de app daar met Ctrl+C. Op de server is dit niet nodig: daar is het serviceaccount de identiteit van de app pool (8.6).
10. **Actueel e-mailadres (TO 7.4 en 7.3):** vlak voordat de app een afspraak aanmaakt, zoekt hij het adres van de gebruiker op in de adreslijst van Exchange (`ResolveNames`, alleen op e-mailadres). Daarvoor is geen extra recht nodig: het serviceaccount mag zonder eigen postbus dat met alleen FullAccess op de balie-postbus. Wat een beheerder moet weten:
    - **Wanneer:** alleen bij een nieuwe afspraak, en als een verzetting een afspraak opnieuw moet maken omdat de balie hem uit de agenda heeft gehaald. **Niet** bij verzetten van een bestaande afspraak en niet bij annuleren: die gaan naar het adres waarmee de afspraak is gemaakt.
    - **Volgorde:** eerst opzoeken; vindt Exchange niets bruikbaars, dan het laatst bekende adres; daarna altijd de toets op de **toegestane ontvangstdomeinen**. Een adres van een andere organisatie (ook een mail-contact) krijgt alleen een uitnodiging als het domein in die lijst staat; anders komt de afspraak zonder uitnodiging in de balie-agenda, met een opmerking.
    - **Gewijzigd adres:** heeft een gebruiker een nieuw primair adres, dan gaat een nieuwe uitnodiging naar dat adres. Een bestaande afspraak houdt het oude adres; laat het oude adres daarom als extra adres op de postbus staan. Is het oude adres helemaal uit Exchange verdwenen, dan komt een bijwerking of afzegging niet aan (beperking, niet opgelost).
    - **Afspraak verwijderd:** verwijdert de gebruiker de afspraak alleen uit de eigen agenda, dan blijft hij in de balie-agenda en merkt de app niets; een verzetting werkt gewoon. Haalt de balie de afspraak weg (annuleren of verwijderen in Outlook), dan maakt de app hem bij de volgende verzetting opnieuw aan, met een opmerking op de tab.
    - **Opmerkingen:** meldingen over het opzoeken (niet eenduidig gevonden, niet op te zoeken) staan op de tab **Agenda en e-mail** onder **Opmerkingen**.

**Zo is het getest:** een gedeelde balie-postbus, een baliemedewerker en drie testgebruikers (`user1` tot en met `user3`), allemaal met een postbus, en voor het opzoeken van het adres een mail-contact met een extern adres en een tijdelijk gewijzigd primair adres van `user1`. Wachtwoorden horen niet in dit document.

### 8.8 Aanmelden met SSO (OpenID Connect) inrichten

Aanmelden met SSO werkt met elke aanbieder die OpenID Connect met discovery ondersteunt (ADFS, Entra ID, Keycloak, ...; getest is alleen ADFS); er is geen code per aanbieder (TO 5.3 tot en met 5.6). Een gebruiker krijgt na het aanmelden een eigen gebruiker en een gewone sessie (afspraken maken); de rollen Baliemedewerker en Beheerder kent de beheerder toe op het tabblad **Gebruikers**. Je stelt alles in op het tabblad **SSO** in het beheer, ook op een server (buiten Development): direct van kracht, zonder herstart, met auditregel. Het clientgeheim wordt versleuteld bewaard en nooit teruggetoond. Lokaal inloggen blijft altijd werken.

**1. Bij de aanbieder (generiek):**
1. Maak een vertrouwelijke client (een webtoepassing met clientgeheim) die de **authorization code flow** mag gebruiken.
2. Terugkeeradres (redirect URI): `https://<adres-van-de-app>/signin-oidc`; op de ontwikkel-pc `https://localhost:5443/signin-oidc`. De tab SSO toont het juiste adres.
   **Terugkeeradres na afmelden** (post_logout_redirect_uri): de startpagina, `https://<adres-van-de-app>/` (met de slash); op de ontwikkel-pc `https://localhost:5443/`. Ook dit adres toont de tab SSO, met een kopieerknop. Registreer het bij de aanbieder, anders komt een gebruiker na **Afmelden** niet terug in de app. Ondersteunt de aanbieder geen afmelden (geen `end_session_endpoint` in het discovery-document), dan is dit adres niet nodig en meldt Afmelden alleen af in de app.
3. Scopes: minimaal `openid`. De app vraagt standaard `openid profile email`; vraagt de aanbieder een eigen scope om alle claims mee te geven, zet die op de tab SSO bij Scopes.
4. Zorg dat de claims die je wilt gebruiken in het **id_token** komen: de app vraagt de userinfo niet op.
5. PKCE: de app gebruikt PKCE (S256). Weigert de aanbieder dat, zet dan PKCE uit op de tab SSO.
6. Noteer het **adres van de aanbieder** (de uitgever, issuer; de app leest `<adres>/.well-known/openid-configuration`), de **client-ID** en het **clientgeheim**. Laat het geheim via een veilig kanaal doorgeven; het komt nooit in een bestand in de repository, een document, een chat of een commitmelding.
7. Het certificaat van de aanbieder moet op de server (en de ontwikkel-pc) vertrouwd zijn: bij een interne CA het root-certificaat in het archief van de computer, zoals bij Exchange in 8.7.

**Voorbeeld ADFS: de registratie in PowerShell** (op de ADFS-server, als ADFS-beheerder; alle namen zijn voorbeelden of plaatshouders). Zo werkt het met ADFS (de echte namen staan hier bewust niet). De handleiding met de beheerconsole staat in [INSTRUCTIES-ADFS.md](INSTRUCTIES-ADFS.md) (concept); de volledige PowerShell-route, met één blok variabelen, controleren, bijwerken en verwijderen, in INSTRUCTIES-ADFS, sectie 10 (getest). Het script `tools\Adfs\Configure-AdfsDeskSlot.ps1` (in het uitrolpakket) doet die stappen voor de ADFS-beheerder, of schrijft ze als leesbaar script (INSTRUCTIES-ADFS 10.0). Autoriteit voor de app: `https://adfs.voorbeeld.nl/adfs`.

Eerst drie namen (vrij te kiezen; de client-ID mag ook een GUID zijn):

```
$groep = "deskslot-voorbeeld"; $client = "deskslot-voorbeeld-client"; $app = "https://deskslot.voorbeeld.nl"
```

1. De Application Group:

```
New-AdfsApplicationGroup -Name "DeskSlot" -ApplicationGroupIdentifier $groep
```

2. De servertoepassing (de client) met een gegenereerd geheim. Het terugkeeradres van de ontwikkel-pc en (later) dat van de server:

```
Add-AdfsServerApplication -Name "DeskSlot webapplicatie" -ApplicationGroupIdentifier $groep -Identifier $client -RedirectUri "https://localhost:5443/signin-oidc", "$app/signin-oidc" -GenerateClientSecret
```

   Bij een **nieuwe** registratie kun je het terugkeeradres na afmelden (zie hieronder, stap 6) meteen meegeven: `-RedirectUri "https://localhost:5443/signin-oidc", "$app/signin-oidc", "https://localhost:5443/", "$app/"`.

   > **Het geheim staat eenmalig in de uitvoer van dit commando** (`ClientSecret`); ADFS toont het daarna nooit meer. Geef het direct via een veilig kanaal door (wachtwoordkluis, beveiligd bericht). Zet het **nooit** in een bestand, script, document, ticket, chat, commitmelding of de repository, en draai dit commando niet met `Start-Transcript` aan. Is het later opnieuw nodig, maak dan een **nieuw** geheim met een ADFS-commando: `Set-AdfsServerApplication -TargetName "<naam van de server application>" -ResetClientSecret` (zie ook INSTRUCTIES-ADFS, stap 9). Het oude geheim zoek je niet terug.

3. De claimregels, **gesplitst**: één kernregel (upn, e-mail, naam en samaccountname), aparte regels voor de optionele attributen (company, department, givenName, objectGUID en eventueel de ConsistencyGuid), en twee regels die de Windows-accountnaam en de primaire SID doorgeven. De eigen claimtypen (`http://schemas.voorbeeld.nl/claims/…`) zijn voorbeeldnamen; maak ze eerst aan als *Claim Description* (INSTRUCTIES-ADFS, stap 2) en gebruik een eigen namespace van de organisatie. Plak dit als één blok (de afsluitende `'@` moet aan het begin van de regel staan):

```
$rules = @'
@RuleName = "Kern: upn, e-mail, naam en samaccountname"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/upn", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name", "http://schemas.voorbeeld.nl/claims/samaccountname"), query = ";userPrincipalName,mail,displayName,sAMAccountName;{0}", param = c.Value);

@RuleName = "Organisatie (company)"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("http://schemas.voorbeeld.nl/claims/company"), query = ";company;{0}", param = c.Value);

@RuleName = "Afdeling (department)"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("http://schemas.voorbeeld.nl/claims/department"), query = ";department;{0}", param = c.Value);

@RuleName = "Voornaam (givenName)"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("http://schemas.voorbeeld.nl/claims/givenname"), query = ";givenName;{0}", param = c.Value);

@RuleName = "objectGUID"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("http://schemas.voorbeeld.nl/claims/objectguid"), query = ";objectGUID;{0}", param = c.Value);

@RuleName = "ConsistencyGuid (optioneel)"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("http://schemas.voorbeeld.nl/claims/consistencyguid"), query = ";mS-DS-ConsistencyGuid;{0}", param = c.Value);

@RuleName = "Windows-accountnaam doorgeven"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(claim = c);

@RuleName = "Primaire SID doorgeven"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/primarysid", Issuer == "AD AUTHORITY"]
 => issue(claim = c);
'@
```

   **Waarom gesplitst:** een attribuut dat bij een account leeg is (zoals de ConsistencyGuid, die bij veel accounts leeg is) mag de andere claims nooit tegenhouden. Met één regel per optioneel attribuut ontbreekt dan alleen die ene claim, en blijven sleutel, e-mail en naam altijd komen; elke regel is ook los te controleren en uit te zetten.

4. De Web API, met **dezelfde identifier als de client** (dan is `aud` in het id_token de client-ID, die de app controleert), en de regels:

```
Add-AdfsWebApiApplication -Name "DeskSlot API" -ApplicationGroupIdentifier $groep -Identifier $client -AccessControlPolicyName "Permit everyone" -IssuanceTransformRules $rules
```

5. De toestemming, met de scopes. `allatclaims` zorgt dat de claims uit de regels in het id_token komen:

```
Grant-AdfsApplicationPermission -ClientRoleIdentifier $client -ServerRoleIdentifier $client -ScopeNames "openid", "profile", "email", "allatclaims"
```

Zet daarna op de tab **SSO** bij **Scopes**: `openid profile email allatclaims`.

6. **Afmelden bij ADFS** (uit de Microsoft-documentatie, **getest**): voeg het terugkeeradres na afmelden toe aan de Redirect URI's van de servertoepassing. `Set-AdfsServerApplication -RedirectUri` vervangt de hele lijst, dus neem de bestaande adressen mee (achtergrond en de stappen in de console: INSTRUCTIES-ADFS, stap 3b):

```
$naam = "DeskSlot webapplicatie"; $lijst = @((Get-AdfsServerApplication -Name $naam).RedirectUri) + "https://localhost:5443/", "$app/"; Set-AdfsServerApplication -TargetName $naam -RedirectUri $lijst; (Get-AdfsServerApplication -Name $naam).RedirectUri
```

   De uitvoer toont de nieuwe lijst; daar moeten de twee `…/signin-oidc`-adressen en de twee startpagina's (met slash) in staan.

**Wat ADFS in een testomgeving in het id_token zette** (namen zoals `/dev/claims` ze toonde): `email` (uit `mail`), `unique_name` (uit `displayName`; ADFS stuurt **geen** `name`), `upn`, `sid` en `primarysid` (dezelfde waarde), `winaccountname` (`DOMEIN\gebruiker`), `sub` en de eigen claims onder hun volledige type-URI (`http://schemas.voorbeeld.nl/claims/samaccountname`, `…/company`, `…/department`, `…/objectguid`). De ConsistencyGuid was leeg en kwam dus niet mee. **`sub` is bij ADFS pairwise:** per applicatie een andere waarde (44 tekens); gebruik hem niet als sleutel. **objectGUID** komt binnen als base64 van de 16 ruwe bytes (gecontroleerd: gelijk aan `[Convert]::ToBase64String((Get-ADUser <gebruiker>).ObjectGUID.ToByteArray())`); de app behandelt de waarde als ondoorzichtige tekst. Code-flow met geheim, PKCE en de gewone terugkeer werden geaccepteerd; `Oidc:UsePkce` hoeft niet uit.

**Toewijzing bij dit voorbeeld** (met objectGUID als sleutel), op de tab SSO bij **Claims**: sleutel `http://schemas.voorbeeld.nl/claims/objectguid`, e-mail `email`, naam `unique_name`, organisatie `http://schemas.voorbeeld.nl/claims/company`, afdeling `http://schemas.voorbeeld.nl/claims/department`, gebruikersnaam `http://schemas.voorbeeld.nl/claims/samaccountname`, en (optioneel) voornaam `http://schemas.voorbeeld.nl/claims/givenname`. De voornaam is alleen voor de invulplaats `{aanhef}` in de e-mails ("Beste Jan,"); zonder voornaam gebruikt `{aanhef}` het deel na de komma van de naam, of de hele naam. *Naam* moet de leesbare weergavenaam zijn (`displayName`): die ziet de balie in het dagoverzicht, de PDF en de rapporten.

Verwacht: na een nieuwe aanmelding staat in het paneel van de gebruiker (pagina **Gebruikers**) de **Voornaam (voor de aanhef)**, en op `/dev/claims` (alleen Development) de rij *Voornaam (aanhef)* met de claim en de waarde. Komt er geen voornaam, kijk dan of de regel *Voornaam (givenName)* bij de Web API staat (`Configure-AdfsDeskSlot.ps1 -Controleren`) en of het AD-attribuut `givenName` gevuld is.

> **Minimale gegevens:** `department`, `upn`, de Windows-accountnaam en de SID's zijn in de test meegegeven om te onderzoeken welke claim de sleutel wordt. Bij het echte aansluiten geeft ADFS alleen door wat de app gebruikt: de app bewaart zo weinig mogelijk persoonsgegevens.

**Voorbeeld Entra ID** (voorbeeldnamen; **niet getest**):
1. In het Entra-beheercentrum: **App registrations** → **New registration**. Naam bijvoorbeeld `DeskSlot`; *Supported account types*: alleen deze organisatie (één tenant); *Redirect URI*: platform **Web**, `https://<adres-van-de-app>/signin-oidc`.
2. **Certificates & secrets** → **New client secret**. De waarde staat eenmalig op het scherm; geef hem via een veilig kanaal door.
3. **Token configuration** → **Add optional claim** → *ID*: kies in elk geval `email` (en eventueel `upn`). Andere gegevens (zoals de organisatie) zijn geen standaardclaim; die komen via een claimtoewijzing of een extensie-attribuut, of je laat Organisatie leeg.
4. Op de tab SSO: adres van de aanbieder `https://login.microsoftonline.com/<tenant-id>/v2.0` (nooit `common` of `organizations`), de **Application (client) ID** als client-ID, scopes `openid profile email`.
5. Claims: sleutel `oid` (de object-ID, vast binnen de tenant; ook bij Entra ID is `sub` per applicatie anders), e-mail `email`, naam `name`. Kies de sleutel bewust vóór de eerste aanmelding: een latere wijziging maakt van iedereen een nieuwe gebruiker (de tab vraagt dan om bevestiging).
6. **Afmelden** (uit de Microsoft-documentatie, **niet getest**): **Authentication** → platform **Web** → bij **Redirect URIs** ook `https://<adres-van-de-app>/` toevoegen (de startpagina, met de slash; dat is het terugkeeradres na afmelden dat de tab SSO toont) → **Save**. Entra ID stuurt de browser na het afmelden alleen terug naar een geregistreerde redirect URI. De **Front-channel logout URL** is voor deze app niet nodig. Entra ID heeft het id_token bij afmelden niet nodig; zonder kan het wel vragen welk account moet afmelden.

**2. Op de tab SSO in het beheer** (alleen beheerders; `https://<adres-van-de-app>/admin/`, tab **SSO**):

| Veld | Betekenis | Standaard |
|---|---|---|
| SSO aan | Aan- of uitzetten. Aanzetten kan pas na een geslaagde **Verbinding testen** met hetzelfde adres van de aanbieder | uit |
| Adres van de aanbieder | De uitgever (issuer), met https | (leeg) |
| Client-ID | Zoals bij de aanbieder geregistreerd | (leeg) |
| Clientgeheim | Alleen invullen, nooit zichtbaar. **Leeg laten = ongewijzigd**. Bij een opgeslagen geheim toont het veld "•••••••••• (opgeslagen)" en een groene regel; met **Geheim wissen** haal je het weg (SSO gaat dan uit) | (geen) |
| Scopes | Gescheiden door spaties; `openid` komt er altijd bij | `openid profile email` |
| PKCE | Alleen uit als de aanbieder het weigert | aan |
| Claims | Sleutel, e-mail, naam, en optioneel organisatie, afdeling en gebruikersnaam (alleen weergave) | `sub`, `email`, `name` |
| E-mailadres verplicht | Zonder e-mailadres wordt niemand aangemeld | aan |
| Sessieduur (uur) | Hoe lang een sessie na het aanmelden hooguit duurt (1 tot 24) | 8 |
| Sessieduur voor rechten (uur) | Hoe lang een rol Baliemedewerker of Beheerder geldt (nooit langer dan de sessieduur) | 8 |
| Inactiviteit voor rechten (minuten) | Na zoveel minuten zonder gebruik vervalt een rol, zoals een lokale beheersessie (5 tot 240) | 30 |
| Aanmelden op de gebruikerspagina | **Keuzescherm** of **Automatisch** (direct naar de aanbieder; na afmelden toch het keuzescherm) | Keuzescherm |
| Ook afmelden bij de aanbieder | Afmelden beëindigt ook de sessie bij de aanbieder, zodat opnieuw aanmelden om het wachtwoord vraagt (met aanmelden zonder wachtwoord (geïntegreerde Windows-aanmelding) niet: dan meldt de browser direct weer aan; INSTRUCTIES-ADFS 8a). Werkt alleen als de aanbieder afmelden ondersteunt (stap g van Verbinding testen) en het terugkeeradres na afmelden bij de aanbieder staat | aan |

Werkwijze:
1. Vul adres, client-ID en het clientgeheim in, en de claims.
2. Klik **Verbinding testen**. De app haalt alleen het openbare discovery-document op en meldt per stap: adres, bereikbaar, certificaat vertrouwd, discovery-document, uitgever klopt, code-flow beschikbaar, afmelden bij de aanbieder (g) en het terugkeeradres na afmelden (h). Er wordt niemand aangemeld. Stap g "Let op" (geen afmelden) blokkeert het aanzetten niet; stap h kan niet zien of de aanbieder het adres kent, dat blijkt bij het eerste afmelden.
3. Vink **SSO aan** aan en klik **Opslaan**. Het geldt direct.
4. Verandert de sleutelclaim of het adres van de aanbieder terwijl er al gebruikers gekoppeld zijn, dan vraagt de tab eerst om bevestiging: iedereen wordt bij de volgende aanmelding een nieuwe gebruiker.
5. **Na een herstart** van de app (of een recycle van de app pool): De inactiviteit van rechten wordt in het geheugen bijgehouden: na een herstart van de app (of een recycle van de app pool) moet een SSO-beheerder of -baliemedewerker opnieuw aanmelden om de rechten terug te krijgen. De gewone gebruikerssessie blijft.
6. Meldt de tab "het clientgeheim moet opnieuw worden ingevoerd" (bijvoorbeeld na het verlies van de sleutels in de map `keys`), voer het dan opnieuw in. Tot die tijd staat SSO uit; lokaal inloggen werkt gewoon.

**3. Op de ontwikkel-pc: van user-secrets naar de tab SSO.** Zolang de tab SSO nog nooit is opgeslagen, gebruikt de app de `Oidc:*`-instellingen uit de configuratie (dotnet user-secrets) als **beginwaarden**; het clientgeheim uit de configuratie alleen in Development. De tab toont die waarden met de melding "Het beheerportaal is nog leeg". Na de eerste keer **Opslaan** telt alleen nog het portaal (het geheim uit user-secrets wordt dan versleuteld overgenomen als je geen nieuw invult); de app meldt in het log dat de configuratie wordt genegeerd. Daarna kun je de user-secrets weghalen, in `src\DeskSlot.Web`:

```
dotnet user-secrets clear
```

**4. Starten en kijken.**
1. Eenmalig op de ontwikkel-pc: `dotnet dev-certs https --trust` (zie 7).
2. In `src\DeskSlot.Web`: `dotnet run`. In het venster staat welke stand SSO heeft, bijvoorbeeld `Aanmelden met SSO (OpenID Connect) staat aan.`
3. Open **https://localhost:5443/** (op een server het eigen adres). Zonder sessie zie je het keuzescherm; na **Aanmelden met SSO** kom je op de gebruikerspagina met "Ingelogd als …" en de knop **Afmelden**.
4. In Development toont **https://localhost:5443/dev/claims** de ontvangen claims (niet op een server).

**Als het niet lukt:**

| Wat je ziet | Waarschijnlijke oorzaak |
|---|---|
| "Aanmelden met SSO staat uit" | SSO staat uit of is niet volledig ingesteld op de tab SSO; de tab zegt waarom |
| "Alleen via https" | Je gebruikte `http://`; SSO werkt alleen via https |
| Verbinding testen: "niet gevonden in DNS" of "geen verbinding" | De naam van de aanbieder is niet op te zoeken, of poort 443 is dicht |
| Verbinding testen: "Certificaat vertrouwd" mislukt | Het root-certificaat van de aanbieder staat niet in het archief van de computer |
| Verbinding testen: "Uitgever klopt" mislukt | Het adres van de aanbieder is niet precies de uitgever uit het discovery-document (de melding noemt de juiste) |
| De aanbieder meldt een fout over het terugkeeradres | Het adres bij de aanbieder is niet precies het terugkeeradres dat de tab SSO toont |
| Na **Afmelden** blijft de browser bij de aanbieder in plaats van terug te gaan naar de app | Het terugkeeradres na afmelden (tab SSO) staat niet precies zo bij de aanbieder (ADFS: stap 6 hierboven; Entra ID: stap 6) |
| Na **Afmelden**: "De aanbieder ondersteunt geen afmelden" of "Afmelden bij de aanbieder is niet gelukt" | Geen `end_session_endpoint` in het discovery-document (stap g), of de aanbieder was niet binnen 5 seconden bereikbaar; de app is wel afgemeld |
| "Aanmelden met SSO is mislukt" (met een tijdstip) | De technische melding staat als waarschuwing in het logboek van de server, met hetzelfde tijdstip ("Aanmelden met SSO is mislukt om …"). Gaat die over PKCE of `code_challenge`, dan weigert de aanbieder PKCE: zet PKCE uit op de tab SSO. "Correlation failed" betekent meestal dat de cookies van de site tussendoor zijn gewist of dat de aanmelding te lang duurde: opnieuw aanmelden |
| "Aanmelden is niet gelukt" | Geen sleutelclaim, of geen e-mailadres terwijl dat verplicht is; de auditlog noemt de claim |
| Een claim staat op "niet gevonden" (`/dev/claims`) | De aanbieder stuurt hem niet in het id_token, of de naam op de tab SSO wijkt af |
| Een beheerder verliest de rechten | Meer dan de ingestelde minuten zonder gebruik, de sessieduur voor rechten is voorbij, niet vanaf een toegestaan IP-adres, of de app is herstart (de inactiviteit staat in het geheugen). Opnieuw aanmelden met SSO |
| Verbinding testen: stap f "Let op" voor PKCE | De aanbieder vermeldt PKCE niet in het discovery-document. Veel aanbieders, waaronder ADFS, ondersteunen het toch (bij ADFS getest). Laat PKCE aan; zet het alleen uit als aanmelden daardoor mislukt. Het aanzetten van SSO wordt hierdoor niet geblokkeerd |

### 8.9 Back-up en herstel

> **Getest:** back-up, opruimen, herstelproef met WAL, herhaalpoging, baliemedewerker, en een map `backup` die de app niet kan lezen (proef hieronder). Werking en keuzes: TO 11.4.

**Wat de app zelf doet.** De app maakt elke dag een gecontroleerde kopie van de database in de map `backup` naast de database (`backup\app-daily-yyyyMMdd-HHmmss.db`, standaard om 01:30 in de tijdzone van de app) en ruimt daarna oude kopieën op: dagelijkse back-ups na 14 dagen, kopieën vóór een migratie of update na 30 dagen. Instellen en controleren op de tab *Instellingen*, blok *Back-up* (alleen beheerders): aan/uit, tijdstip, bewaartermijnen, de laatste back-up met de uitkomst, de volgende geplande en de nieuwste 10 in de map, en **Nu back-up maken**. Stond de app uit op het geplande moment, dan maakt hij er ongeveer 2 minuten na de start alsnog één. Mislukt een geplande back-up, dan probeert de app het tot drie keer opnieuw, met een uur ertussen (het blok toont wanneer); pas als ook dat niet lukt, komt er een regel "back-up mislukt" in de auditlog. Een back-up is niet via het beheer te downloaden. Rechten hoef je niet te zetten: het uitrolscript geeft de app pool al het recht wijzigen op `data` (en dus op `backup`).

**Wat de app niet doet:** de map `keys` kopiëren en de kopieën van de server af halen. Daarvoor is de **serverback-up van de organisatie**:

- **Inhoud:** de hele datamap, dus `data` met `backup` en `keys` erin (standaard `D:\DeskSlot\app\data`; bij een aparte datamap die map), met dezelfde strenge rechten. Bewaar `keys` nooit los van de database (ONDERHOUD-EN-BEVEILIGING 5).
- **Tijdstip:** plan de serverback-up **na** het tijdstip van de app (bijvoorbeeld de app om 01:30, de serverback-up vanaf 03:00). Het live bestand `app.db` kan in een bestandsback-up halverwege een schrijfactie zijn gekopieerd; de kopieën in `backup` zijn altijd consistent. Herstel daarom bij voorkeur vanuit een kopie in `backup`.
- **Bewaartermijn:** bepaalt de organisatie. Zolang de serverback-up bestaat, staan daarin ook reserveringen die de opschoontaak in de app al heeft geanonimiseerd of verwijderd (bewaartermijn standaard 12 maanden, FO 12.3, TO 11.3) en back-ups die de app al heeft opgeruimd. Leg de termijn vast in het gegevensoverzicht voor de AVG-toets; advies: niet langer dan nodig voor herstel.

**Herstellen** (PowerShell als administrator op de server; de paden zijn die van het voorbeeld in 8.6a). Let op: alles wat sinds de gekozen kopie in de app is gebeurd (afspraken, wijzigingen, auditregels), is daarna weg uit de app; het staat alleen nog in de map die je in stap 3 opzij zet.

1. **App pool stoppen** en controleren dat het werkproces weg is:
   ```
   & "$env:windir\System32\inetsrv\appcmd.exe" stop apppool /apppool.name:DeskSlot
   & "$env:windir\System32\inetsrv\appcmd.exe" list wp
   ```
   De tweede opdracht mag geen regel met `applicationPool:DeskSlot` meer tonen (wacht anders een paar seconden en probeer opnieuw).
2. **De kopie kiezen:** `Get-ChildItem D:\DeskSlot\app\data\backup | Sort-Object Name` (of de lijst op de tab, als die nog bereikbaar was). Meestal de nieuwste `app-daily-…`.
3. **De huidige database opzij zetten**, met `app.db-wal` en `app.db-shm` samen. Die twee mogen niet naast de teruggezette database blijven staan, anders kan SQLite ze op de kopie toepassen en die beschadigen:
   ```
   $data = 'D:\DeskSlot\app\data'
   $opzij = Join-Path $data ('voor-herstel-' + (Get-Date -Format 'yyyyMMdd-HHmmss'))
   New-Item -ItemType Directory -Path $opzij | Out-Null
   foreach ($f in 'app.db', 'app.db-wal', 'app.db-shm') { if (Test-Path -LiteralPath "$data\$f") { Move-Item -LiteralPath "$data\$f" -Destination $opzij } }
   Get-ChildItem -LiteralPath $data -Filter 'app.db*'
   ```
   De laatste opdracht moet niets tonen.
4. **De kopie terugzetten** als `app.db` (vul de naam uit stap 2 in):
   ```
   $kopie = 'app-daily-yyyyMMdd-HHmmss.db'
   Copy-Item -LiteralPath "$data\backup\$kopie" -Destination "$data\app.db"
   foreach ($s in '-wal', '-shm') { if (Test-Path -LiteralPath "$data\backup\$kopie$s") { Copy-Item -LiteralPath "$data\backup\$kopie$s" -Destination "$data\app.db$s" } }
   ```
   De tweede regel doet alleen iets bij een kopie vóór een update (`app-before-update-…`): die heeft soms een `-wal` en `-shm`, en die horen erbij. De kopie zelf blijft in `backup` staan. De nieuwe `app.db` krijgt de rechten van de map `data`.
5. **Programmaversie:** is de kopie van vóór een update (`app-before-update-…`), zet dan ook de vorige programmaversie terug (de terugweg van `-Update`, 8.6a). Bij een kopie van vóór een migratie of een dagelijkse back-up mag de huidige versie blijven: die voert bij de start de migraties opnieuw uit, met eerst een nieuwe kopie vóór de migratie.
6. **De map `keys` blijft staan** zoals hij is; zet hem nooit terug uit een andere server. Herstel je op een **andere server**, of ontbreekt `keys`, dan maakt de app een nieuwe sleutel en start gewoon, maar: iedereen moet opnieuw aanmelden (beheerders en gebruikers); lokale beheerders houden hun wachtwoord (dat staat gehasht in de database); het **SSO-clientgeheim** is onleesbaar, dus staat SSO uit met een melding op de tab *SSO*. Voer het geheim daar opnieuw in (uit de wachtwoordkluis, of maak bij ADFS een nieuw met `Configure-AdfsDeskSlot.ps1 -NieuwGeheim`, INSTRUCTIES-ADFS 10.0) en zet SSO weer aan na **Verbinding testen**.
7. **Starten en controleren:**
   ```
   & "$env:windir\System32\inetsrv\appcmd.exe" start apppool /apppool.name:DeskSlot
   powershell -ExecutionPolicy Bypass -File .\Install-DeskSlot.ps1 -Verify -SiteName DeskSlot
   ```
   (de tweede in de map met het uitrolscript). Meld je aan op `/admin/`, kijk of de afspraken en instellingen van de gekozen datum er zijn, en kijk op de tab *Instellingen* bij *Back-up*. De regel *Laatste back-up* komt uit de teruggezette database en kan dus ouder zijn dan de kopie zelf; de lijst toont gewoon de bestanden in de map. Kent de teruggezette database geen geslaagde back-up van de laatste 24 uur (of is sindsdien een gepland moment voorbij), dan maakt de app er na ongeveer 2 minuten een (de inhaalslag); anders volgt de volgende op het geplande tijdstip. Beide zijn goed.

   **WAL-modus:** een dagelijkse back-up en een kopie vóór een migratie staan niet in de WAL-modus van SQLite. De app zet de database bij de start zelf terug op WAL. Controle: terwijl de app draait, staan naast `app.db` ook `app.db-wal` en `app.db-shm`:
   ```
   Get-ChildItem -LiteralPath $data -Filter 'app.db*'
   ```
   Zie je alleen `app.db`, open dan de tab *Instellingen* (zodat de app de database leest) en kijk opnieuw. Ontbreken ze dan nog, zoek in het logboek *Toepassing* (bron **.NET Runtime**, de meldingen van de app zelf) naar "De database kon niet in de WAL-modus worden gezet"; de app werkt ook zonder, maar trager bij veel gelijktijdig gebruik.
8. **Opruimen:** als alles werkt, verwijder de map uit stap 3; die bevat alle persoonsgegevens. **Let op: dit verwijdert de database van vóór het herstel definitief.** `Remove-Item -LiteralPath $opzij -Recurse` (in hetzelfde venster; anders het volledige pad).

**Opnieuw aanmelden na een herstel.** Na een herstel moeten beheerders en baliemedewerkers in de regel opnieuw aanmelden, en soms ook gebruikers. Dat is geen fout:

- **Beheerders en baliemedewerkers met SSO:** de app houdt in het geheugen bij wanneer een sessie met rechten voor het laatst is gebruikt. Bij het stoppen van de app pool in stap 1 is dat weg; een sessie die langer dan de inactiviteitsgrens (standaard 30 minuten) geleden is begonnen, verliest dan haar rechten. Opnieuw aanmelden met **Aanmelden met SSO** geeft ze terug. De gewone gebruikerspagina blijft gewoon werken.
- **Lokale beheerders:** een lokale sessie vervalt na 30 minuten zonder gebruik (een herstel duurt vaak langer), en meteen als het account in de teruggezette database anders is (bijvoorbeeld een ander wachtwoord of een andere rol; de beveiligingsstempel).
- **Gebruikers:** een gebruiker die zich pas ná de gekozen back-up voor het eerst heeft aangemeld, bestaat in de teruggezette database niet; die sessie vervalt en de gebruiker meldt zich gewoon opnieuw aan (er komt dan een nieuwe gebruiker). Wie al in de back-up stond, blijft aangemeld zolang de browser open is.
- De sleutels in `keys` worden niet teruggezet (stap 6), dus de cookies blijven leesbaar; staat `keys` er niet meer, dan moet iedereen opnieuw aanmelden.

**Mails na een herstel:** de teruggezette database weet niet welke mails na het moment van de back-up zijn verstuurd. Herinneringen voor afspraken die nog minstens een uur in de toekomst liggen, de uitnodigingen en herinneringen van een lopende campagne, en het dagrapport bij een herstel op dezelfde dag na het tijdstip, gaan daarom nog een keer uit; heel soms ook een mail van *Opnieuw uitnodigen* of van annuleren door de balie die op het moment van de back-up wachtte. Het dagrapport of de herinneringen uitzetten of een campagne pauzeren vóór het herstel helpt niet: die instellingen staan in de database (`Settings`, `Campaigns`) en komen met het herstel terug. Uitzetten na het starten is ook niet betrouwbaar: de verzendtaken doen hun eerste ronde ongeveer een minuut na de start. Herstel daarom, als het kan, vóór het tijdstip van de herinneringen en vóór het verzendvenster van een lopende campagne. Een herstel op een latere dag geeft geen tweede dagrapport.

**Een verwijderde dienst** komt alleen terug met een herstel: de app heeft dan ook de afspraken, regels en uitzonderingen van die dienst weer, maar alles wat sinds de back-up is gebeurd, is weg (zie hierboven). Exporteer de afspraken daarom vóór het verwijderen als je ze wilt bewaren (tab *Overzicht en export*).

**Herstelproef:** doe deze procedure één keer op een testserver, met de nieuwste `app-daily-…`, vóór je erop rekent (uitrol-checklist 8.6c, punt 9).

**Proef: een map zonder rechten** (alleen op een testserver, niet terwijl gebruikers werken). Zo zie je wat de app doet als de map `backup` niet schrijfbaar of niet leesbaar is. PowerShell als administrator; de paden en de naam van de app pool zijn die van het voorbeeld in 8.6a.
```
$backup  = 'D:\DeskSlot\app\data\backup'
$account = 'IIS AppPool\DeskSlot'
```
1. **Geen bestanden maken** (`WD` = bestanden maken, `AD` = mappen maken):
   ```
   icacls $backup /deny "${account}:(WD,AD)"
   ```
   Klik op de tab *Instellingen* op **Nu back-up maken**. Verwacht: "De back-up is mislukt. De app kan geen bestanden maken in de map … (account IIS APPPOOL\DeskSlot). Geef dat account het recht wijzigen op die map …", zonder Engelse tekst en zonder de naam van een testbestand; de lijst met back-ups staat er nog. In de auditlog één regel "back-up mislukt" (hooguit één per dag). Zet het recht terug:
   ```
   icacls $backup /remove:d $account
   ```
2. **De map niet lezen** (`RD` = de inhoud van de map opvragen):
   ```
   icacls $backup /deny "${account}:(RD)"
   ```
   Vernieuw de pagina (F5) en open de tab *Instellingen*. Verwacht: het blok laadt, met onder *Back-ups in de map* de melding "De app kan de map … niet lezen …"; instellingen, laatste uitkomst en volgende back-up staan er gewoon. **Nu back-up maken** lukt, met "De map kon daarna niet worden gelezen, dus er is niets opgeruimd." Zet het recht terug:
   ```
   icacls $backup /remove:d $account
   ```
3. Vernieuw de pagina: de lijst is terug, zonder melding. Controleer met `icacls $backup` dat er geen regel met `(DENY)` meer staat.

Gebruik voor "geen schrijfrecht" niet `(W)`: dat bevat ook de algemene rechten om de map te openen (`SYNCHRONIZE` en `READ_CONTROL`), zodat de app de map dan ook niet kan lezen (beide meldingen tegelijk). De app kan daar ook tegen, maar de proef is dan minder duidelijk.

**De melding op het scherm:** een mislukte back-up toont altijd een Nederlandse zin met de map, het account en de oplossing. De technische melding van Windows staat in het logboek *Toepassing* (bron **.NET Runtime**). Bij "Er ging iets onverwachts mis op de server" staat de oorzaak daar ook.


### 8.10 De export van de tab Overzicht en export in Excel

Op de tab *Overzicht en export* (alleen beheerders) kies je de periode, diensten, statussen en eventueel een zoekterm, en klik je **Exporteren naar Excel** (aanbevolen) of **Exporteren naar CSV**. Het bestand heet `deskslot-afspraken-<van>-<tot>.xlsx` of `.csv` (bij alle afspraken `deskslot-afspraken-alle.…`) en bevat precies de afspraken van die selectie, met de kolommen Datum, Tijd, Dienst, Gebruikersnaam, Naam, E-mailadres, Organisatie, Status en *Keer niet verschenen* (het aantal afspraken van die persoon met de status Niet verschenen; alleen ter informatie). Beide bestanden hebben dezelfde kolommen en inhoud.

**Het Excel-bestand (.xlsx)** opent met een dubbelklik, zonder importstap: de datum en de tijd zijn echte datums en tijden (je kunt erop sorteren en filteren), *Keer niet verschenen* is een getal, de rest is tekst; de kopregel is vet, staat vast en heeft een filter; de kolommen zijn even breed als de inhoud, tussen 8 en 60 tekens. Een waarde die met `=`, `+`, `-` of `@` begint, is in het Excel-bestand gewone tekst, zonder zichtbare apostrof in de cel (in de formulebalk toont Excel er een, de eigen aanduiding voor "tekst"); ook na het bewerken van de cel wordt het geen formule. Met de CSV hieronder heb je de apostrof wel in de cel. Datum en tijd staan in de lokale tijd van de organisatie (de tijdzone op de tab *Instellingen*), niet in UTC. **Het bestand bevat persoonsgegevens** (ONDERHOUD-EN-BEVEILIGING 10).

**De gebruikersnaam en het e-mailadres.** De gebruikersnaam is de naam die de aanbieder bij het aanmelden meestuurt (bij deze organisatie de vier letters van de aanmeldnaam, sAMAccountName); die staat er alleen als de claim voor de gebruikersnaam is ingesteld op de tab *SSO* (bij ADFS bijvoorbeeld de Windows-accountnaam zonder domein, 8.8) en de gebruiker zich na het instellen heeft aangemeld. Het e-mailadres is het laatst bekende (van de laatste aanmelding of uit de adreslijst), anders dat van de boeking. Ontbreekt iets, dan is de cel leeg.

**De CSV openen in Excel.** Excel opent een CSV die je dubbelklikt meestal goed: het bestand is UTF-8 met BOM, en de puntkomma is het scheidingsteken in een Nederlandse instelling. Bij een andere taalinstelling van Windows of Excel (bijvoorbeeld Engels, met een komma als scheidingsteken) is *Gegevens* → *Uit tekst/CSV* de veiligste weg:
1. Open een lege werkmap. Kies *Gegevens* → *Uit tekst/CSV* en kies het bestand.
2. Controleer: *Bestandsoorsprong* **65001: Unicode (UTF-8)** en *Scheidingsteken* **Puntkomma**. Klik **Gegevens transformeren**.
3. Klik op de kolomkop *Gebruikersnaam*, kies *Gegevenstype* → **Tekst** (en *Huidige vervangen*). Doe hetzelfde voor *Datum* als je de datum als tekst wilt houden.
4. Klik **Sluiten en laden**.

**De apostrof.** Een waarde die met `=`, `+`, `-` of `@` begint (bijvoorbeeld een naam of organisatie als `=1+1 Proef`), staat in het bestand met een apostrof ervoor, zodat Excel er nooit een formule van maakt. Die apostrof blijft in Excel zichtbaar; dat is bedoeld (bescherming tegen formules). De kolom *Gebruikersnaam* heeft er in de praktijk geen last van: een code begint met een letter.

**Vergelijken met een lijst uit TOPdesk.** Zet de TOPdesk-export in een tweede blad, bijvoorbeeld `TOPdesk`, met in kolom A *Inlognaam netwerk* (de gebruikersnaam), in kolom B wat je wilt ophalen (bijvoorbeeld *Soort*) en in kolom C het e-mailadres. Voorbeeld met alleen voorbeeldgegevens:

| A (Inlognaam netwerk) | B (Soort) | C (E-mailadres) |
|---|---|---|
| ABCD | Laptop | a.bcd@example.nl |
| EFGH | Telefoon | e.fgh@example.nl |

In het blad met de export (gebruikersnaam in kolom D, e-mailadres in kolom F) zet je in een nieuwe kolom, in rij 2:

```
=ALS(D2="";"";X.ZOEKEN(D2;TOPdesk!A:A;TOPdesk!B:B;""))
```

De `ALS` is nodig omdat Excel anders een 0 toont bij een rij zonder gebruikersnaam (een lege code vindt dan een lege cel). Met een oudere Excel zonder X.ZOEKEN:

```
=ALS(D2="";"";ALS.FOUT(VERT.ZOEKEN(D2;TOPdesk!A:B;2;ONWAAR);""))
```

Op het e-mailadres: `=ALS(F2="";"";X.ZOEKEN(F2;TOPdesk!C:C;TOPdesk!B:B;""))`. Dit zijn de Nederlandse namen met puntkomma's; in een Engelstalige Excel is het `=IF(D2="","",XLOOKUP(D2,TOPdesk!A:A,TOPdesk!B:B,""))`, met komma's en `IF`, `XLOOKUP`, `IFERROR`, `VLOOKUP` en `FALSE`. Hoofdletters maken voor X.ZOEKEN en VERT.ZOEKEN niet uit.

### 8.11 De tekst van de afspraak schrijven

De uitnodiging die een gebruiker in Outlook krijgt, is opgemaakte tekst uit een **sjabloon**. Je schrijft het met dezelfde editor als de startpagina.

**Waar.** De **standaardtekst** voor alle diensten staat op de tab *Agenda en e-mail*, blok *Standaardtekst van de afspraak*. Per dienst kun je in het dienstscherm een **eigen tekst** zetten (blok *Tekst van de afspraak*). Volgorde: de tekst van de dienst, anders de standaardtekst, anders de tekst van de app. Met **Tekst van de app invullen** zie (en wijzig) je die laatste:

> Beste {naam}, je hebt een afspraak voor {dienst} op {datum} om {tijd}.
>
> {instructies}
>
> Wil je de afspraak wijzigen of annuleren? Gebruik deze link: {link}

**Invulplaatsen.** `{naam}` (de naam van de gebruiker), `{dienst}` (naam met ondertitel), `{datum}` (de datum voluit met de weekdag), `{tijd}` (bijvoorbeeld "09:00"), `{instructies}` (de instructies van de dienst, met hun opmaak) en `{link}` (de link "Je afspraken bekijken" naar de app). Typ ze precies zo, met kleine letters en accolades. Een invulplaats met een tikfout (bijvoorbeeld `{Naam}` of `{voornaam}`) blijft gewoon als tekst staan; controleer daarom altijd het **voorbeeld**.

**Tips.**
- Zet `{instructies}` in een eigen alinea: dan komen de instructies er met hun opmaak (opsomming, vet) netjes in, en valt de alinea weg als een dienst geen instructies heeft.
- Zet `{link}` in de zin die erover gaat, in een eigen alinea. Is het webadres van de app leeg, dan valt die hele alinea weg, zodat er geen kapotte link in de uitnodiging staat.
- Houd het kort en zakelijk. Geen afbeeldingen (die kunnen niet), geen tabellen of eigen kleuren (die neemt de editor niet over); de app zet de organisatienaam als kop en de kleuren van de app eromheen.
- Links naar andere sites mogen alleen met `https://` of `mailto:`; andere links worden gewone tekst.
- Gebruik geen persoonsgegevens in de tekst zelf (zoals de naam van een baliemedewerker): de tekst staat in elke uitnodiging en in de agenda's.
- Een wijziging geldt voor **nieuwe afspraken** en bij de **volgende verzetting**. Afspraken die al in de agenda staan, houden hun tekst tot ze worden verzet; er wordt niets massaal bijgewerkt. Bij verzetten overschrijft de app de hele tekst, ook een aanpassing die iemand in Outlook deed.

**Webadres van de app.** Op de pagina *Instellingen*, tabblad *Algemeen*, het adres achter `{link}` in de afspraak en alle e-mails: alleen het begin, met `https://` en de volledige hostnaam, bijvoorbeeld `https://deskslot.example.nl/` (geen IP-adres, geen pad zoals `/admin/`). Gebruik **hetzelfde adres als de redirect-URI bij de SSO-aanbieder** (bij ADFS `https://<hostnaam>/signin-oidc`, zonder `signin-oidc`; één vaste hostnaam, 8.6c punt 4). De link bevat geen code of token: de gebruiker meldt zich aan met SSO en ziet dan *Je afspraken*.

**Voorbeeld.** **Voorbeeld van de afspraak** toont precies wat de app maakt, met verzonnen gegevens (Jan Voorbeeld, een werkdag over een week om 10:00). De voorbeeldweergave mag 20 keer per minuut per beheerder. Of Outlook, OWA en de telefoon het net zo tonen, ook in een donkere weergave, zie je alleen met een echte uitnodiging (8.6c, punt 17).

**Auditlog.** Een wijziging van een tekst komt in de auditlog met alleen welke tekst is gewijzigd ("standaardtekst van de afspraak gewijzigd", of "tekst van een dienst gewijzigd: instructies, tekst van de afspraak"), nooit de tekst zelf; het webadres met oud en nieuw (als "instellingen gewijzigd").

**Zonder webadres** zegt het voorbeeld (van de afspraak en van de herinnering) boven de tekst: "Het webadres van de app is niet ingesteld: de zin met de link wordt weggelaten."

#### De herinnering

Op dezelfde tab staat het blok **Herinneringen**. Een gebruiker krijgt een aantal dagen vóór de afspraak een e-mail vanuit de balie-postbus, met hetzelfde kader als de uitnodiging. Hoeveel dagen vooraf stel je per dienst in (dienstscherm, *Herinneringsmail (dagen vooraf, 0 = geen)*; standaard 1). Valt die dag in een weekend of op een gesloten dag, dan gaat de herinnering op de laatste open dag ervoor. Is het moment al voorbij als iemand boekt of verzet, dan komt er geen herinnering. Stond de app of de koppeling stil, dan wordt een gemiste herinnering ingehaald tot een uur vóór de afspraak.

- **Aanzetten:** de herinneringen staan standaard **uit**. Ze werken alleen als ook de koppeling aan staat, en ze vragen Send As (8.7, punt 7). Test eerst met **Testmail versturen**: kies een dienst, vul een eigen adres in (binnen de toegestane ontvangstdomeinen) en klik. Dat werkt ook met de koppeling en de herinneringen uit. Zet daarna **Herinneringen versturen** aan en klik **Herinneringen opslaan**.
- **Tijdstip:** standaard 09:00 (tijdzone van de app).
- **Maximaal aantal mails per minuut** (sinds de campagnes op het tabblad Verbinding, en voor alle mails van de app samen): standaard 30 (1 tot en met 60), zodat Exchange rustig blijft; wat niet past, gaat in de volgende minuut.
- **Voorvoegsel van het onderwerp:** standaard leeg, omdat de mails naar gebruikers gaan die de naam van de app niet kennen. Zet een naam die zij kennen, bijvoorbeeld `[Servicedesk] ` (met een spatie aan het eind); het onderwerp wordt dan bijvoorbeeld "[Servicedesk] Herinnering: Laptop vervangen op <datum>". Een opgeslagen voorvoegsel blijft bij een update staan. Het voorvoegsel is een handvat: een regel in Outlook of de mailgateway kan erop filteren (bijvoorbeeld om herinneringen niet als spam te zien). Leeg mag; hooguit 40 tekens. Een heel lange dienstnaam wordt in het onderwerp afgekapt.
- **Tekst van de herinnering:** dezelfde editor en dezelfde invulplaatsen als de afspraak. Leeg = de tekst van de app (**Tekst van de app invullen** laat hem zien):

  > Beste {naam}, dit is een herinnering aan je afspraak voor {dienst} op {datum} om {tijd}.
  >
  > {instructies}
  >
  > Wil je de afspraak wijzigen of annuleren? Gebruik deze link: {link}

  Er is één tekst voor alle diensten (geen tekst per dienst). Bekijk hem met **Voorbeeld van de herinnering** (met het onderwerp erboven).
- **Status:** hoeveel herinneringen vandaag zijn verstuurd, hoeveel wachten, de mislukte (met dag, tijd, dienst en reden, en **Opnieuw proberen**), de laatste ronde en de eerstvolgende geplande herinnering. Namen en adressen staan er niet in.
- **Auditlog:** één regel per ronde met alleen aantallen ("herinneringen verstuurd": verstuurd, mislukt, overgeslagen), een wijziging van de instellingen met oud en nieuw (de tekst alleen als "gewijzigd"), en "testmail herinnering verstuurd" of "mislukt" met de dienst, zonder adres.


#### Het dagrapport per e-mail

Op dezelfde tab staat het blok **Dagrapport per e-mail**. Elke werkdag op het ingestelde tijdstip gaat de PDF *Afspraken per dag* als bijlage naar een of meer interne adressen, vanuit de balie-postbus.

- **Aanzetten:** standaard **uit**. Vul de ontvangers in (één per regel, hooguit 10, alleen binnen de toegestane ontvangstdomeinen van de tab; liefst een functionele postbus), het tijdstip (standaard 16:00) en voor welke dag (standaard de volgende werkdag). De agendakoppeling hoeft niet aan te staan; de EWS-URL, de balie-postbus en het *Webadres van de app* moeten zijn ingevuld, en het serviceaccount heeft Send As nodig (8.7, punt 7).
- **Onderwerp en tekst:** invulplaatsen {dag} (de weekdag), {datum} (de datum voluit), {aantal} (het aantal afspraken van die dag) en in de tekst {link} (het beheer). **Voorbeeld van het dagrapport** toont de mail voor de dag van het volgende rapport (met de keuze *Rapport voor* en het tijdstip van het scherm), met het echte aantal afspraken van die dag en de naam van de bijlage; is die dag gesloten of leeg, dan zegt het voorbeeld dat het geplande rapport dan niet uitgaat.
- **Wanneer er niets uitgaat:** op een gesloten dag en op een dag zonder afspraken (vaste regel). Was de app op het tijdstip niet actief, dan gaat het rapport later die dag alsnog, nooit de dag erna. Per datum gaat het rapport hooguit één keer uit.
- **Mislukt:** drie nieuwe pogingen (na 1, 5 en 15 minuten), dan de reden in het blok, een auditregel en melding 1006 in het Windows-logboek (8.6d). De reden is een gewone zin (8.7, punt 7); er blijft geen concept in de balie-postbus staan.
- **Nu mailen:** op het tabblad *Afspraken* stuurt **Nu mailen** de PDF van de gekozen dag naar één adres (binnen de toegestane domeinen), ook voor een gesloten dag of een dag zonder afspraken.

#### Het logo in de PDF's

Op de tab **Instellingen** staat het blok **Logo in de PDF's**. Kies een logo van de organisatie (PNG of JPEG, hooguit 512 KB, liefst breder dan hoog en met een witte of doorzichtige achtergrond) en klik **Logo opslaan**. Het staat dan rechtsboven op elke pagina van alle PDF-rapporten; niet in de e-mails. Een SVG-logo eerst omzetten naar PNG (SVG wordt niet ondersteund). Het logo staat in de database en dus in de back-ups; vervangen en verwijderen kan in hetzelfde blok, met een auditregel.

---

## 9. Ontwikkelen op de eigen pc

Tips voor wie aan de code werkt. Hoe de tests zijn opgebouwd, staat in het technisch ontwerp (hoofdstuk 15); de projecten en mappen in hoofdstuk 2.2.

### 9.1 Tests draaien

`dotnet test` in de projectmap draait alle tests; **alle tests moeten slagen**. Je ziet drie regels `Passed!`, één per testproject: `DeskSlot.Tests` (de unit-tests), `DeskSlot.WebTests` (de hele app in het geheugen, met een eigen tijdelijke database en sleutelmap; je ontwikkeldatabase wordt niet aangeraakt) en `DeskSlot.UiTests` (de schermtests). **Stop eerst de app** (Ctrl+C in het venster van `dotnet run`): `DeskSlot.WebTests` verwijst naar het webproject, en zolang de app draait geeft `dotnet test` de fout "file is locked". Alleen de unit-tests kunnen terwijl de app draait: `dotnet test tests/DeskSlot.Tests`. Eén testklasse los: `dotnet test tests/DeskSlot.Tests --filter OfflineTests`.

### 9.2 Na het overschrijven met een nieuwe zip: eerst opschonen

Bestanden uit een zip kunnen een oudere wijzigingsdatum hebben dan wat je eerder bouwde. .NET denkt dan dat er niets veranderd is en gebruikt de oude versie. Draai daarom na elke nieuwe zip, in de projectmap, eerst `dotnet clean` en `dotnet build`, en pas daarna `dotnet run` of `dotnet test`. Zie je gedrag dat niet bij de code past, doe dit dan eerst, en controleer of er geen oude `dotnet run` op poort 5080 draait (`netstat -ano | findstr :5080`).

### 9.3 Een database uit een oudere ontwikkelversie

Een database die gemaakt is vóór de migraties, weigert de app: "Deze database komt uit een oudere ontwikkelversie. Stop de app, hernoem … en start opnieuw." Er wordt dan niets gewijzigd. Stop de app en hernoem **alle drie** de bestanden samen, voor zover ze bestaan: `app.db`, `app.db-wal` en `app.db-shm`. Blijft een oud `-wal`-bestand achter, dan kan SQLite dat op de nieuwe database toepassen en die beschadigen. In PowerShell, in `src\DeskSlot.Web`:

```
Get-ChildItem data\app.db*
Rename-Item data\app.db app-oud.db
if (Test-Path data\app.db-wal) { Rename-Item data\app.db-wal app-oud.db-wal }
if (Test-Path data\app.db-shm) { Rename-Item data\app.db-shm app-oud.db-shm }
```

Start daarna opnieuw en maak weer een beheerder aan met `--create-admin`.

### 9.4 Proberen zonder SSO

In Development is er een testgebruiker, zonder SSO:

- Doorloop de gebruikerspagina: tegels, dag, tijd, samenvatting, boeken; wijzig of annuleer daarna in het blok *Je afspraken*.
- **Een andere testgebruiker:** `http://localhost:5080/api/dev/login?sam=user1`. De testnaam mag letters, cijfers, punt, liggend streepje en koppelteken bevatten, 1 tot 20 tekens, en wordt in hoofdletters bewaard (`USER1`). Boek met vijf verschillende namen hetzelfde tijdslot (bij 5 plekken): de zesde krijgt "Deze tijd is zojuist door iemand anders gekozen."
- **Toegangsregels testen:** geef de testgebruiker een organisatie en afdeling, `http://localhost:5080/api/dev/login?sam=user1&organization=Organisatie%20A&department=AB%2FCD` (`%20` is een spatie, `%2F` een `/`). Een lege waarde (`department=`) betekent "ontbreekt".
- Buiten Development werkt dit niet; daar melden gebruikers zich alleen met SSO aan.

### 9.5 Testen met https op localhost, en de API met curl.exe

- **HSTS op `localhost`:** zie de opmerking *Let op bij testen met https op `localhost`* in 8.6b. In het kort: een browser die ooit een HSTS-kop voor `localhost` kreeg, stuurt ook `http://localhost:5080` naar https; wis dat in Edge via `edge://net-internals/#hsts`.
- **De API met `curl.exe`:** elk wijzigend verzoek (POST, PUT, DELETE, PATCH, ook inloggen) moet de kopregel `X-DeskSlot-Request: 1` hebben, anders geeft de app 403. Zet dus `-H "X-DeskSlot-Request: 1"` erbij. Alleen `POST /api/csp-report` heeft hem niet nodig. De schermen zetten de kopregel zelf.

### 9.6 Een migratie toevoegen

Verander je iets in het datamodel (`Models.cs` of `AppDbContext.cs`), maak dan een migratie. In de projectmap:

```
dotnet tool restore
dotnet ef migrations add <KorteEngelseNaam> --project src/DeskSlot.Data --startup-project src/DeskSlot.Web
dotnet test
```

- `dotnet tool restore` haalt eenmalig het hulpprogramma `dotnet-ef` (vaste versie, in `dotnet-tools.json`).
- `migrations add` maakt drie bestanden in `src/DeskSlot.Data/Migrations` (de migratie, een `.Designer.cs` en het bijgewerkte `AppDbContextModelSnapshot.cs`). Leg ze alle drie vast in Git.
- `dotnet test` faalt bij een modelwijziging zonder migratie (test `The_model_has_no_changes_without_a_migration`).
- De SQL vooraf bekijken: `dotnet ef migrations script --project src/DeskSlot.Data --startup-project src/DeskSlot.Web`.
- Een migratie die nog niet in Git staat weer weghalen: `dotnet ef migrations remove --project src/DeskSlot.Data --startup-project src/DeskSlot.Web`.
- Een nieuwe tabel of kolom moet ook in het gegevensoverzicht (`DeskSlot.Core/DataInventory.cs`); `DataInventoryTests` faalt anders. Maak daarna de documenten opnieuw (9.7).

### 9.7 PDF's maken

Elk document in `docs/` met een PDF-versie (het functioneel en technisch ontwerp, de instructies voor ADFS, het gegevensoverzicht, de reviewgids, de netwerkbenodigheden en de handleidingen installatie, inrichting en overdracht, functioneel beheer en balie) maak je na een wijziging opnieuw, in de projectmap:

```
dotnet run --project tools/MakePdf
```

Je moet per document `Gemaakt: docs\...pdf` zien. Dezelfde opdracht maakt eerst `docs/GEGEVENSOVERZICHT.md` opnieuw uit `DeskSlot.Core/DataInventory.cs` (wijzig dat bestand nooit met de hand). Het hulpprogramma zet Markdown om naar HTML (Markdig) en drukt dat af met Microsoft Edge via Playwright: A4, met de bestandsnaam en "Pagina X van Y" in de voettekst en de kleuren uit `tokens.css`. Het gebruikt de Edge die al op Windows staat en haalt niets van internet. Alleen voor ontwikkeling: het staat niet in `DeskSlot.slnx` en komt niet in het pakket. Eén document: `dotnet run --project tools/MakePdf -- docs/TO-DeskSlot.md`. Met `-- --preview <map>` bewaart het ook een afbeelding van de eerste pagina.
