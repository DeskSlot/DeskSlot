# Onderhoud en beveiliging

DeskSlot gebruikt onderdelen van anderen (zie [THIRD-PARTY.md](../THIRD-PARTY.md)). In zulke onderdelen worden af en toe beveiligingslekken gevonden, en er komen nieuwe versies. Dit document beschrijft hoe je dat bijhoudt. Doe de controles in elk geval:

- **vóór elke actie** (voordat de app weer in gebruik gaat);
- **vóór elke uitrol** naar de server;
- **eens per maand** zolang de app in gebruik is (Microsoft brengt .NET-updates meestal op de tweede dinsdag van de maand uit).

Wie de beveiliging van de app zelf wil nalopen (de ingangen, waar rechten worden afgedwongen, de bekende beperkingen en waar je het eerst kijkt), leest `docs/REVIEWGIDS.md`.

---

## 1. De controles

Alle commando's in PowerShell, in de projectmap `C:\Dev\DeskSlot`. Ze veranderen niets aan het project; ze lezen alleen. Er is internet nodig (ze vragen nuget.org).

### 1.1 Zijn er bekende beveiligingslekken?

```
dotnet list DeskSlot.slnx package --vulnerable --include-transitive
```

Dit zoekt in de database met bekende kwetsbaarheden van nuget.org, voor alle pakketten, ook de indirecte (`--include-transitive`).

- **Goed:** per project `has no vulnerable packages given the current sources`.
- **Niet goed:** een tabel met het pakket, de versie en de ernst (*Low*, *Moderate*, *High*, *Critical*). Werk dat pakket bij als aparte stap (eigen branch, tests, THIRD-PARTY.md bijwerken). Bij *High* of *Critical* in een onderdeel dat in de app zit (THIRD-PARTY.md, sectie 1): niet uitrollen voordat het is opgelost.

### 1.2 Zijn er nieuwere versies?

```
dotnet list DeskSlot.slnx package --outdated
dotnet list DeskSlot.slnx package --outdated --include-transitive
```

De eerste toont de pakketten die het project zelf aanvraagt, de tweede ook de indirecte. Een nieuwere versie is **geen fout**; het is een signaal. Vuistregels:

- **Patch-versie** (het laatste getal, bijv. 10.0.12 → 10.0.13): bevat meestal reparaties. Bijwerken is meestal veilig; tests draaien.
- **Minor-versie** (middelste getal): nieuwe mogelijkheden, zou niets moeten breken. Tests draaien en de app even proberen.
- **Major-versie** (eerste getal, bijv. 2.x → 4.x): kan dingen breken. Alleen als aparte, geplande stap.
- **Uitzondering: PDFsharp en PDFsharp-MigraDoc blijven op 6.2.4.** Een nieuwere versie (6.5.0, 7.x) staat onder AGPL of een betaalde licentie; `--outdated` en Dependabot melden hem wel, maar overnemen mag alleen na een nieuw licentiebesluit (THIRD-PARTY.md, 1.1; de test `Pdfsharp_stays_at_the_last_mit_version` faalt anders).

### 1.3 Welke versies worden nu echt gebruikt?

```
dotnet list DeskSlot.slnx package --include-transitive
```

Vergelijk met THIRD-PARTY.md. Alle versies zijn **exact vastgelegd**: in de projectbestanden staan geen jokertekens, en per project legt `packages.lock.json` (in Git) alle versies vast, ook de indirecte. Een `dotnet restore` kan dus niet stilletjes een andere versie kiezen. Controleer met `dotnet restore DeskSlot.slnx --locked-mode`: faalt dat, dan past een projectbestand niet meer bij zijn lockbestand.

**Een pakket bewust bijwerken** (eigen branch): pas de versie aan in het projectbestand (voor EF Core: `EfCoreVersion` in `Directory.Build.props`), draai `dotnet restore DeskSlot.slnx --force-evaluate` (maakt de lockbestanden opnieuw), dan `dotnet test`, en leg de projectbestanden, de lockbestanden en een bijgewerkte THIRD-PARTY.md samen vast. Voor `tools/MakePdf` hetzelfde met `dotnet restore tools/MakePdf --force-evaluate`.

**Na elke update van EF Core of SQLite (ook SQLitePCLRaw): deze test moet draaien en slagen.**

```
dotnet test tests\DeskSlot.Tests --filter ActiveReservationIndexTests
```

Waarom: `AppDbContext.IsActivePerServiceViolation` herkent "deze gebruiker heeft al een actieve reservering voor deze dienst" aan de **tekst** van de foutmelding van SQLite (de kolomnamen van de unieke index). Verandert die tekst in een nieuwe versie, dan krijgt een gebruiker die dubbel boekt een algemene fout in plaats van een nette melding. De test merkt dat op. Faalt hij, dan eerst `IsActivePerServiceViolation` aanpassen en de update pas daarna vastleggen. `dotnet test` zonder filter draait de test ook mee; het filter is er om het zeker te weten.

### 1.4 Quill (de editor) controleren

Quill staat als los bestand in `wwwroot/lib/quill` en wordt **niet** door de .NET-controles of door Dependabot gezien. Controleer het met de hand:

1. Kijk op [github.com/slab/quill/releases](https://github.com/slab/quill/releases) of er een nieuwere versie is dan 2.0.3.
2. Kijk op [github.com/slab/quill/security](https://github.com/slab/quill/security) of er beveiligingsmeldingen zijn. Doe dat bij elke pakketronde, ook als GitHub niets meldt: een melding over Quill die in GitHub is afgewezen (bijvoorbeeld als *Vulnerable code is not actually used*), komt niet vanzelf terug als er een gepatchte versie uitkomt. Quill lijkt niet meer onderhouden te worden (de laatste versie, 2.0.3, is ongeveer een jaar oud); kijk daarom ook of de editor in de nieuwste Edge nog goed werkt.
3. Controleer of het bestand niet ongemerkt is veranderd. De SHA-256 in THIRD-PARTY.md hoort bij het bestand **zoals het in Git staat**. Staat Git op deze computer op `core.autocrlf=true` (gangbaar op Windows), dan zet Git bij het uitpakken de regeleinden om en geeft `Get-FileHash` op de werkkopie een andere uitkomst, terwijl er niets veranderd is. Controleer daarom de versie in Git, in de projectmap:
   ```
   git cat-file blob HEAD:src/DeskSlot.Web/wwwroot/lib/quill/quill.js > $env:TEMP\quill-check.js; Get-FileHash $env:TEMP\quill-check.js
   ```
   De uitkomst moet de SHA-256 uit THIRD-PARTY.md zijn (getest in PowerShell 7.6; gebruik niet de oude Windows PowerShell 5.1, waarin `>` de inhoud van het bestand verandert). `git status` laat daarnaast zien of de werkkopie afwijkt van Git (dan staat `quill.js` in de lijst).

Bijwerken van Quill is een aparte stap: nieuwe versie downloaden, vingerafdruk controleren, de editor in het beheer testen, THIRD-PARTY.md bijwerken. Draai daarna ook `OfflineTests` en `InlineStyleTests`: beide hebben vastgelegde uitzonderingen voor teksten in `quill.js` (adressen; één `<table style=…>`). Verandert Quill die, dan faalt de test en moet de nieuwe plek eerst worden beoordeeld.

### 1.5 .NET zelf

```
dotnet --version
dotnet --list-runtimes
```

Vergelijk de versies met de nieuwste op [dotnet.microsoft.com/download/dotnet/10.0](https://dotnet.microsoft.com/download/dotnet/10.0). Op de server is vooral de **ASP.NET Core Hosting Bundle** belangrijk: die moet bij een beveiligingsupdate opnieuw geïnstalleerd worden (daarna IIS herstarten). Windows Update kan .NET-updates ook meenemen als dat in jullie beheer zo is ingesteld.

### 1.6 Gegevens naar Microsoft (telemetrie)

De .NET-SDK stuurt standaard gebruiksgegevens naar Microsoft (dat staat in de licentievoorwaarden). Wil je dat niet, zet dan eenmalig de omgevingsvariabele `DOTNET_CLI_TELEMETRY_OPTOUT` op `1` (PowerShell als administrator):

```
[Environment]::SetEnvironmentVariable("DOTNET_CLI_TELEMETRY_OPTOUT", "1", "Machine")
```

Open daarna een nieuw PowerShell-venster. Dit geldt alleen voor de SDK-tools (`dotnet build`, `dotnet test`), niet voor de draaiende app.

### 1.7 Geen internet nodig

De app moet op een server zonder internet werken. Controleer bij **elke** stap of er in de schermen geen externe verwijzing is bijgekomen:

```
dotnet test tests\DeskSlot.Tests --filter OfflineTests
```

Moet slagen (`Passed!`). Faalt de test, dan staat in de melding welk bestand en welk adres.

Om zelf te zien wat er staat (één regel, in de projectmap):

```
Get-ChildItem src\DeskSlot.Web\wwwroot -Recurse -File | Select-String -AllMatches -Pattern 'https?://[^\s"''`)<>]+|//[a-z0-9-]+(\.[a-z0-9-]+)+|@import|fonts\.(googleapis|gstatic)|\b(cdn|unpkg|jsdelivr|cdnjs)\.' | ForEach-Object { "{0}:{1}: {2}" -f (Resolve-Path -Relative $_.Path), $_.LineNumber, (($_.Matches | ForEach-Object Value) -join ', ') }
```

**Verwacht:** alleen één regel voor `lib\quill\quill.js` met `//www.youtube.com`, `//player.vimeo.com` en tweemaal `https://quilljs.com`. Die worden niet gebruikt (zie THIRD-PARTY.md, sectie 5). Elke andere treffer moet eerst worden uitgezocht.

Bij een **nieuwe bibliotheek**: zoek ook in de bibliotheek zelf naar netwerkcode (`fetch(`, `XMLHttpRequest`, `WebSocket`, `sendBeacon`, `import(`) en leg in THIRD-PARTY.md (sectie 5) vast of hij zelf verbinding naar buiten maakt.

### 1.8 Dependabot en de volledige lijst onderdelen

**Wat staat er aan:** op de repository bij GitHub de *dependency graph*, *Dependabot alerts* met een e-mail per melding, en *malware alerts*. **Uit:** *security updates*, *grouped updates*, *version updates* (geen `dependabot.yml`) en *automatic dependency submission*.

**Wat Dependabot zelf ziet:** alleen de `.csproj`-bestanden. Dat zijn de rechtstreekse pakketten (ongeveer 26), met EF Core **zonder versie** (die staat in `Directory.Build.props`, `EfCoreVersion`) en **zonder** de indirecte pakketten uit de lockbestanden (bijvoorbeeld SQLite of IdentityModel) en zonder `quill.js`. Over die onderdelen meldt Dependabot dan niets.

**Wat het script doet:** `tools\Dependencies\Submit-DependencySnapshot.ps1` stuurt GitHub de volledige lijst uit alle `packages.lock.json`-bestanden in Git (rechtstreeks en indirect, beide doelen) plus Quill, via de *dependency submission API*. Dependabot meldt daarna ook over die onderdelen. Elke nieuwe lijst vervangt de vorige (een vaste naam van de lijst). Er gaan alleen namen en versies van pakketten, de paden van de lockbestanden en de commit van `main` naar GitHub.

**Voorwaarden:** `gh` geïnstalleerd en aangemeld (`gh auth login`, zelf; het script vraagt nooit om een token), een schone werkmap, en je staat op `main`, gelijk aan `origin/main` (de lijst hoort bij een commit die op GitHub staat).

**Wanneer:** na **elke merge naar `main` die een `packages.lock.json` verandert**, zoals een pakketronde. Eerst met `-WhatIf` (verstuurt niets; schrijft het verzoek naar een bestand in je tijdelijke map en toont een samenvatting), dan zonder:

```
git switch main
git pull
powershell -ExecutionPolicy Bypass -File tools\Dependencies\Submit-DependencySnapshot.ps1 -WhatIf
powershell -ExecutionPolicy Bypass -File tools\Dependencies\Submit-DependencySnapshot.ps1
```

- **Verwacht:** bij `-WhatIf` alle controles GESLAAGD, de samenvatting (lockbestanden, manifesten, rechtstreeks en indirect, EF Core met dezelfde versie als `EfCoreVersion`, Quill) en "Er is niets verstuurd". Zonder `-WhatIf`: "GitHub heeft de lijst ontvangen" met de uitkomst.
- **Daarna** (na een paar minuten) op GitHub, **Insights** › **Dependency graph**: meer dan 26 pakketten, EF Core met een versie, de indirecte pakketten erbij, en Quill onder npm.
- **Gaat het mis?** Een MISLUKT bij de controles zegt wat er moet gebeuren (aanmelden, eerst vastleggen, naar `main`, eerst `git pull` of `git push`). "GitHub weigerde de lijst" noemt de reden van GitHub.

**De echte controle blijft 1.1** (`dotnet list ... --vulnerable --include-transitive`): Dependabot is een extra vangnet dat je mailt als er later iets bekend wordt. De .NET-runtime op de server valt buiten Dependabot (zie 7).

---

## 2. Uitkomst van de laatste controle

De laatste volledige controle (1.1, 1.2, 1.3, 1.5 en 1.7, voor `DeskSlot.slnx`, `tools/MakePdf` en `tools/Screenshots`, met nuget.org):

- **Lekken (1.1):** geen bekende lekken, ook niet in de indirecte pakketten. `Microsoft.Bcl.Cryptography` (meegebracht door IdentityModel, dat 10.0.2 vraagt) is rechtstreeks op 10.0.16 gezet, omdat 10.0.2 een bekend lek heeft (CVE-2026-128145).
- **.NET (1.5):** SDK 10.0.405 met runtime 10.0.16; de SDK is bijgewerkt voor een beveiligingsupdate van NuGet (package source mapping kon worden omzeild). Een pakket dat met die runtime is gebouwd, vraagt op de server de Hosting Bundle 10.0.16 of nieuwer (`runtime.tested` in het manifest); installeer die vóór `-Update`, anders stopt het script vóór er iets verandert.
- **Gebruikte versies (1.3):** gelijk aan THIRD-PARTY.md; alle versies liggen vast in de lockbestanden. Licenties gecontroleerd in de nuspec bij nuget.org.
- **Bewust niet bijgewerkt:** PDFsharp en MigraDoc (6.2.4 is de laatste versie onder MIT; latere versies zijn AGPL of betaald), DocumentFormat.OpenXml (3.5.1, geen patch binnen 3.5), SQLitePCLRaw (2.1.14, de versie die EF Core kiest; niet los bijgewerkt), Playwright (een nieuwere versie vraagt een nieuwe browser en kan de afbeeldingen in `docs/images` veranderen), en alle nieuwe hoofdversies (zoals .NET 11 en EF Core 11, HtmlSanitizer 10 en 11, SQLitePCLRaw 3, Test.Sdk 18 en xunit.runner 3 en 4).
- **Quill (1.4):** de vingerafdrukken van `quill.js` en `LICENSE` zijn gelijk aan THIRD-PARTY.md.
- **Geen internet nodig (1.7):** alleen de bekende, ongebruikte teksten in `quill.js`.
---

## 3. Dependabot-meldingen aanzetten in GitHub

**Wat is het?** Dependabot is een hulpje van GitHub dat de pakketten in je repository vergelijkt met een database van bekende beveiligingslekken. Vindt het iets, dan krijg je een **e-mail** en staat er een melding in de repository. Het verandert zelf niets aan je code.

**Belangrijk om te weten:**
- Dependabot kijkt bij .NET zelf alleen naar de pakketten die in de `.csproj`-bestanden staan, **niet** naar de indirecte pakketten. Het losse bestand `quill.js` ziet het ook niet. Het script uit 1.8 stuurt GitHub daarom de volledige lijst. Dependabot is een **extra** vangnet; de controles uit sectie 1 blijven nodig.
- Je moet beheerder (eigenaar) van de repository zijn. Bij je eigen privé-repository ben je dat.
- Kosten: volgens de GitHub-documentatie kun je Dependabot-meldingen ook voor privé-repositories aanzetten. Of dat voor jouw account gratis is, staat niet op de gecontroleerde pagina's. Vraagt GitHub bij de stappen hieronder om een betaald abonnement, stop dan en overleg.

**Stap voor stap** (zo heten de knoppen in oktober 2026; GitHub verandert soms namen):

1. Ga in de browser naar **https://github.com** en log in.
2. Klik rechtsboven op je profielfoto en kies **Your repositories**. Klik op **deskslot**.
3. Je ziet nu de hoofdpagina van de repository. Klik bovenaan, in de rij met tabbladen (Code, Issues, Pull requests, ...), helemaal rechts op **Settings** (tandwieltje). Zie je het niet? Klik dan op de drie puntjes (**...**) in die rij en kies **Settings**.
4. In de linkerkolom staat een kopje **Security and quality**. Klik daaronder op **Advanced Security**.
5. Zoek de regel **Dependency graph**. Staat daar een knop **Enable**, klik erop. (Dit laat GitHub een lijst van je pakketten bijhouden; Dependabot heeft dat nodig.) Staat er **Disable**, dan staat het al aan; niets doen.
6. Zoek de regel **Dependabot alerts** en klik op **Enable**. Staat er **Disable**, dan staat het al aan.
7. **Niet nodig** voor nu: *Dependabot security updates* en *Dependabot version updates*. Die maken automatisch voorstellen (pull requests) om pakketten bij te werken. Dat is handig, maar levert werk op dat je nog niet kent; aanzetten kan later.
8. Controleer of je de e-mails krijgt: klik rechtsboven op je profielfoto → **Settings** → in de linkerkolom **Notifications**. Zoek het onderdeel over **Dependabot alerts** en zorg dat **Email** aangevinkt staat.

**Waar zie je meldingen?** Op de hoofdpagina van de repository, tabblad **Security** (of **Security and quality**), onderdeel **Dependabot**. Daar staat per melding welk pakket, welke versie, hoe ernstig, en naar welke versie je moet bijwerken.

**Wat doe je bij een melding?**
1. Niet schrikken: lees welk pakket het is en of het in de app zit of alleen in de tests (THIRD-PARTY.md, sectie 1 of 2).
2. Draai de controle uit 1.1 om het lokaal te bevestigen.
3. Werk het pakket bij in een aparte branch, met tests en een bijgewerkte THIRD-PARTY.md.
4. Een melding die niet van toepassing is (bijv. een functie die we niet gebruiken), kun je in GitHub sluiten met **Dismiss alert** en een korte reden.

Bronnen: GitHub-documentatie [Configuring Dependabot alerts](https://docs.github.com/en/code-security/dependabot/dependabot-alerts/configuring-dependabot-alerts), [Configuring the dependency graph](https://docs.github.com/en/code-security/supply-chain-security/understanding-your-software-supply-chain/configuring-the-dependency-graph) en [Supported package ecosystems](https://docs.github.com/en/code-security/supply-chain-security/understanding-your-software-supply-chain/dependency-graph-supported-package-ecosystems).

---

## 4. Database: migraties, updates, de dagelijkse back-up en het opruimen van kopieën

**Wat er gebeurt bij een update.** De database wordt bijgewerkt met EF Core-migraties. Bij de eerste start na een update (van de app in IIS of van een commando zoals `--reset-ip-restriction`) kijkt de app of er openstaande migraties zijn:

- **Geen openstaande migraties:** er gebeurt niets met de database en er wordt geen kopie gemaakt.
- **Wel openstaande migraties:** de app maakt **eerst** een volledige kopie met SQLite `VACUUM INTO` (die neemt ook mee wat nog in het WAL-bestand staat; alleen `app.db` kopiëren is onvolledig). Pas daarna voert hij de migraties uit. Lukt de kopie niet (bijvoorbeeld geen schrijfrechten of schijf vol), dan wijzigt de app niets en start hij niet, met een Nederlandse melding.
- **Een database zonder migratiegeschiedenis** (uit een oudere ontwikkelversie) weigert de app, zonder iets te wijzigen.

**Waar staan de kopieën?** In de map `backup` naast de database, met datum en tijd in de naam, bijvoorbeeld `backup\app-before-migration-20261010-143005.db`. Elke kopie is een gewone, volledige SQLite-database die je met DB Browser for SQLite kunt openen.

**Dagelijkse back-up.** De app maakt elke dag zelf een gecontroleerde kopie, `backup\app-daily-yyyyMMdd-HHmmss.db` (standaard om 01:30; aan, tijdstip en bewaartermijnen op de tab *Instellingen*, blok *Back-up*). Stond de app uit op dat moment, dan maakt hij er kort na de start alsnog één. Mislukt een geplande back-up, dan probeert de app het tot drie keer opnieuw, met een uur ertussen; pas daarna komt er een regel "back-up mislukt" in de auditlog. Werking en keuzes: TO 11.4.

**Opruimen gaat automatisch.** Oude kopieën bevatten alle persoonsgegevens uit de database, ook gegevens die in de database zelf al na de bewaartermijn van 1 jaar zijn verwijderd (FO 12.4). Direct na elke geslaagde dagelijkse back-up verwijdert de app daarom: dagelijkse back-ups (`app-daily-…`) na **14 dagen**, kopieën vóór een migratie (`app-before-migration-…`) en vóór een update (`app-before-update-…`, met de bijbehorende `-wal` en `-shm`) na **30 dagen**. De leeftijd volgt uit de datum in de naam. Alleen bestanden met precies die namen worden verwijderd; een eigen kopie met een andere naam blijft altijd staan (ruim die zelf op), en de nieuwste dagelijkse back-up blijft altijd staan. Elke run geeft één auditregel met het aantal verwijderde kopieën.

**Controleren:** kijk na een update en vóór elke actie op de tab *Instellingen* of de laatste back-up geslaagd is. Er staat een waarschuwing als er al meer dan 36 uur geen geslaagde back-up is of als de back-up uit staat. De serverback-up van de organisatie en het herstel: TECHNISCHE-NASLAG 8.9.

**Terug naar een kopie** (als een update misgaat, of na verlies of beschadiging): volg TECHNISCHE-NASLAG 8.9. Kort: app pool stoppen, de huidige `app.db` met `app.db-wal` en `app.db-shm` samen opzij zetten (dan staan die niet meer naast de teruggezette database), de kopie als `app.db` terugzetten, bij een kopie van vóór een update ook de vorige programmaversie, en starten. De map `keys` blijft staan.

**Updates en de programmamap.** Staat de database in de programmamap (standaard `<app-map>\data`), kopieer een update dan óver de bestaande map heen en laat de mappen `data` en `backup` staan (zie TECHNISCHE-NASLAG.md, 8.1a). Het uitrolscript doet dat met `-Update` (TECHNISCHE-NASLAG 8.6a) en maakt vooraf zelf een kopie, `backup\app-before-update-yyyyMMdd-HHmmss.db`; die ruimt de dagelijkse back-up na 30 dagen op (zie boven).

---

## 5. De sleutels in de map `keys`

**Wat is het?** In de map `keys` naast de database (standaard `<app-map>\data\keys`) staan de sleutels waarmee de app de sessiecookies (beheer en SSO) en versleutelde geheimen (nu het SSO-clientgeheim) beveiligt. De app maakt de map en de sleutels zelf aan en vervangt een sleutel na verloop van tijd zelf door een nieuwe; oude sleutels blijven staan om oude gegevens te kunnen lezen.

**Beveiliging: alleen via de mapbeveiliging.** De sleutelbestanden zijn versleuteld met DPAPI op machineniveau. Dat beschermt tegen een kopie op een **andere** server, maar niet tegen een account op **dezelfde** server: wie de bestanden kan lezen, kan ze ontsleutelen. Alleen de app-poolidentiteit, Administrators en SYSTEM mogen daarom bij de datamap (TECHNISCHE-NASLAG.md, 8.6, stap 6). Controleer dat na elke wijziging aan de server met `icacls <datamap>` en `icacls <datamap>\keys`.

**Regels:**
- **Nooit leegmaken of weggooien.** Zonder de sleutels moet iedereen opnieuw inloggen en zijn versleutelde geheimen onleesbaar; die moeten dan opnieuw in het beheerportaal worden ingevoerd. De app start wel gewoon (en maakt een nieuwe sleutel), maar het herstel kost werk.
- **Hoort bij de back-up, naast `data`.** Neem `keys` altijd samen met de database op in de back-up, met dezelfde strenge rechten. Bewaar de sleutels nooit apart van de database (niet op een share, niet in een mail, niet op een USB-stick), want samen geven ze de geheimen prijs op die server.
- **Nooit in Git.** De regel `data/` in `.gitignore` sluit ook `data/keys` uit. Controleer vóór elke commit met `git status` dat er geen `key-*.xml` bij staat.
- **Updates:** laat bij een update de map `data` met `keys` erin staan (8.1a). Wie de programmamap volledig vervangt, gebruikt een eigen datamap buiten de programmamap.
- **Herstel op een andere server** werkt voor de database, maar niet voor de sleutels (DPAPI hoort bij de oude server): na het herstel loggen gebruikers opnieuw in en voer je het SSO-clientgeheim opnieuw in (tab SSO). Het log meldt welke geheimen onleesbaar zijn.

---

## 6. Het uitrolpakket en het uitrolscript

- **Bij elke uitrol:** maak het pakket met `tools\Deploy\Publish-DeskSlot.ps1` (TECHNISCHE-NASLAG 8.1). Dat draait zelf `dotnet test` en de offline-controle (1.7), maar niet de controle op lekken: doe 1.1 vooraf. Geef de controlesom van de zip apart door en vergelijk hem op de server (`Get-FileHash`).
- **Na elke wijziging aan de server** (Windows-updates, een nieuwe Hosting Bundle, een ander certificaat, rechten aangepast): draai `Install-DeskSlot.ps1 -Verify` (TECHNISCHE-NASLAG 8.6a). Alles hoort OK te zijn ("Resultaat: geslaagd (20 van 20)."; los je een LET OP op); een afwijking in de rechten of de app pool herstelt een nieuwe run van het script zonder schakelaar.
- **Hosting Bundle:** het manifest noemt de runtime waarmee getest is (`runtime.tested`); het script weigert een oudere. Werk de Hosting Bundle bij met dezelfde maandelijkse ronde als .NET (1.5).
- **Certificaat:** `-Verify` waarschuwt 30 dagen vóór het verlopen. Een nieuw certificaat: in de computeropslag zetten en het script opnieuw draaien met `-CertificateThumbprint`.
- **De scripts zelf** gebruiken alleen onderdelen van Windows (Windows PowerShell 5.1, de beheer-DLL van IIS, `icacls`, `robocopy`, `curl.exe`); er is niets van derden bijgekomen (THIRD-PARTY.md, 3). Een wijziging aan de scripts komt met een nieuw pakket mee; hun controlesommen staan in het `.sha256`-bestand.

## 7. Onderhoudsroutine voor de server

Vast te leggen bij de eerste uitrol (uitrol-checklist, TECHNISCHE-NASLAG 8.6c punt 11). De namen en tijden vult de organisatie zelf in; hieronder staat het voorstel.

**Wie:**
- **Windows-updates en de .NET Hosting Bundle:** de beheerder van de Windows-server (het serverteam), volgens het patchbeleid van de organisatie.
- **App-updates** (`Install-DeskSlot.ps1 -Update`): de functioneel beheerder van DeskSlot, met een pakket dat op de ontwikkel-pc is gemaakt en getest (TECHNISCHE-NASLAG 8.1). Bij voorkeur alleen een geteste release (8).
- **Controle achteraf:** wie de wijziging deed, met een beheerder van DeskSlot voor de proef in de browser.

**Hoe vaak:**
- **Windows-updates:** maandelijks (de tweede dinsdag van de maand), en buiten de normale ronde alleen bij een dringende beveiligingsupdate.
- **Hosting Bundle (.NET-runtime):** in dezelfde maandelijkse ronde als er een nieuwe versie van .NET 10 is (1.5), en altijd als een nieuw app-pakket een nieuwere runtime vraagt (het uitrolscript weigert anders, 6).
- **App-updates:** wanneer er een geteste versie is; **niet tijdens een actie**, behalve een dringende beveiligingsfix.
- **Tijdens een actie** (de weken waarin collega's boeken): alleen dringende beveiligingsupdates, buiten de openingstijden van de balie, en vooraf gemeld.

**Volgorde** (één onderhoudsmoment, buiten de openingstijden van de balie):
1. **Vooraf:** op de tab *Instellingen*, blok *Back-up*, staat een geslaagde back-up van vandaag (anders eerst **Nu back-up maken**); de serverback-up van de afgelopen nacht is in orde. Is er een actie, druk dan de PDF "Afspraken per dag" van de komende dag af (FO 6.9.1).
2. **Windows-updates**, met de herstart die erbij hoort.
3. **Hosting Bundle** als die nodig is (daarna IIS herstarten: `iisreset`, of de server herstart in stap 2 al).
4. **App-update** met `-Update` (TECHNISCHE-NASLAG 8.6a), als die er is. Altijd na de runtime, omdat een nieuw pakket een nieuwere runtime kan vragen.
5. **Daarna testen** (na elke wijziging, ook als alleen stap 2 is gedaan):
   - `Install-DeskSlot.ps1 -Verify`: "Resultaat: geslaagd (20 van 20)." (een LET OP laat het resultaat geslaagd, maar los hem op);
   - de **recycle-proef**: aangemeld op `/admin/`, de app pool recyclen, pagina verversen; je moet nog aangemeld zijn (TECHNISCHE-NASLAG 8.6a);
   - kort in de browser: de gebruikerspagina laadt; op de tab *Instellingen* geen nieuwe waarschuwing; op de tab *Agenda en e-mail* geen pauze of nieuwe mislukte afspraken; bij een app-update ook **Verbinding testen** op de tab *SSO* en *Agenda en e-mail*.
6. **Vastleggen** wat er is gedaan (datum, versies, uitkomst van `-Verify`), volgens de werkwijze van de organisatie. De versie van de app (met de korte commit) en van de .NET-runtime staan op de tab *Instellingen*, in het blok *Versie*.

**.NET-updates.** De Hosting Bundle (de .NET- en ASP.NET Core-runtime met de module voor IIS) komt **niet vanzelf** op een server binnen:
- Volgens Microsoft levert Microsoft Update de updates van .NET, ook van de runtimes in de Hosting Bundle. Voor een **server** gaat dat via **WSUS** (of de Microsoft Update-catalogus), en alleen als de WSUS-beheerder het product voor .NET (per versie een eigen product, onder *Developer Tools, Runtimes, and Redistributables*) heeft aangezet voor synchronisatie en de updates goedkeurt. De precieze naam van het product voor .NET 10 staat in de WSUS-console; die is hier nog niet nagekeken.
- Zonder WSUS krijgt een server de updates via *Automatic Updates* alleen met een opt-in in het register (`HKLM\SOFTWARE\Microsoft\.NET`, waarde `AllowAUOnServerOS` = 1, REG_DWORD; ook per versie onder `...\.NET\10.0`). Of dat ook geldt voor een server die rechtstreeks met Microsoft Update praat, staat niet duidelijk in de documentatie: **nog niet getest**.
- Dus: spreek met het serverteam af hoe de Hosting Bundle wordt bijgewerkt (WSUS met het product aangezet, of met de hand met het offline installatiebestand), en kijk **na elke updateronde** welke 10.0.x er staat, en draai daarna `-Verify`:
  ```
  & "$env:ProgramFiles\dotnet\dotnet.exe" --list-runtimes
  ```
  Verwacht: `Microsoft.AspNetCore.App 10.0.x` en `Microsoft.NETCore.App 10.0.x`, met dezelfde of een nieuwere x dan de versie waarmee het pakket is getest. Het uitrolscript meldt een nieuwere versie als goed en weigert een oudere.
- Bronnen (Microsoft): *Install .NET on Windows*, sectie *Microsoft Update* (learn.microsoft.com, dotnet/core/install/windows) en het blogbericht *.NET Core updates coming to Microsoft Update* (devblogs.microsoft.com, december 2020).

**Beveiligingsupdates van .NET volgen.** De .NET-runtime op de server valt buiten Dependabot (die kijkt naar de pakketten in de repository, niet naar wat er op de server staat). Volg daarom op GitHub de repository `dotnet/announcements` (**Watch** › **Custom** › **Issues**): daar meldt Microsoft elke beveiligingsupdate van .NET.
- **Volgorde bij een .NET-update:** eerst de Hosting Bundle op de server, dan de SDK op de ontwikkel-pc, dan een pakketronde. De runtime waarmee het pakket op de ontwikkel-pc is getest (`runtime.tested`), is de ondergrens op de server; staat de server achter, dan weigert `-Update`.
- **Patch Tuesday** (de tweede dinsdag van de maand) dwingt op zich geen pakketronde af. Alleen een melding bij `--vulnerable` (1.1) of een beveiligingsupdate van .NET in `dotnet/announcements` doet dat.

**Als het misgaat:** na een mislukte app-update de terugweg van `-Update` (TECHNISCHE-NASLAG 8.6a); bij een kapotte database het herstel uit een kopie (8.9).

---

## 8. Versies en releases op GitHub

- **Het versienummer** staat alleen in `Directory.Build.props` (`<Version>`, MAJOR.MINOR.PATCH; tot de app in gebruik is `0.x.y`). Het komt in het pakket (`deskslot-<versie>-<commit>.zip`, `manifest.json`), in de gebouwde bestanden en op de tab *Instellingen*. Ophogen alleen voor een release, door de beheerder van de repository.
- **Een release** (TECHNISCHE-NASLAG 8.1b) alleen van een versie in `main` die op een testserver is getest, en alleen door de beheerder van de repository, met `tools\Release\New-Release.ps1`. Het script controleert vooraf (gh aangemeld, werkmap schoon, `main` gelijk aan `origin/main`, de tag nieuw en hoger, de notities), bouwt het pakket met alle tests, controleert de zip (geen database, sleutels, geheimen of testbestanden) en maakt pas na het letterlijk intypen van de versie de tag en de release. Doe vooraf de controle op lekken (1.1); het script doet die niet.
- **Bewaarregel:** de laatste 5 releases en altijd de versie in productie. Opruimen met `New-Release.ps1 -Opruimen -InProductie <versie>` (eerst met `-WhatIf`); alleen na `VERWIJDEREN` intypen, alleen de releases met hun bestanden, nooit een tag.
- **Geen GitHub Actions** en geen automatische uitrol; geen geheimen of tokens bij GitHub of in de repository. `gh` (GitHub CLI) staat alleen op de ontwikkel-VM (THIRD-PARTY.md, 3); de gebruiker meldt zich zelf aan met `gh auth login`.
- **Privé:** de repository is privé, dus de releases ook. Downloaden op de ontwikkel-VM met `gh release download <tag>`; de server heeft geen internet en krijgt het pakket via het interne kanaal.
- **Opslag:** een gratis account volstaat (per release elk bestand hooguit 2 GiB en hooguit 1000 bestanden; een totaallimiet is niet gedocumenteerd). Bij de eerste release in het eigen account bevestigen.

---

## 9. Meldingen in het Windows-logboek (1001 tot en met 1007)

De app schrijft vaste meldingen in het logboek *Toepassing*, bron *DeskSlot* (TECHNISCHE-NASLAG 8.6d). Wat de beheerder doet:

- **1001 Back-up mislukt na de herhaalpogingen:** open de tab *Instellingen*, blok *Back-up*: de reden staat bij de laatste poging, en de volledige oorzaak in het gewone log. Vaak: de map `backup` is niet beschrijfbaar (rechten), de schijf is vol, of de database is beschadigd. Los de oorzaak op en klik **Nu back-up maken**; na een geslaagde back-up volgt 1900. Controleer ook of de serverback-up van `data` nog loopt.
- **1002 Opschoontaak mislukt:** tab *Instellingen*, blok *Bewaartermijn*: de laatste run staat er met de uitkomst; de oorzaak staat in het gewone log. Wat al was opgeruimd, blijft opgeruimd. Los de oorzaak op en klik **Voorbeeld** en **Nu uitvoeren**, of wacht op de volgende nacht; na een geslaagde run volgt 1900.
- **1003 Database of datamap niet beschikbaar:** dringend, want boeken lukt dan waarschijnlijk niet (`/health` geeft `fout`). Controleer de schijf en de rechten van de datamap (`-Verify`, de controles *Rechten*), of een ander programma (een virusscanner, een back-upprogramma) het databasebestand vasthoudt, en of de schijf vol is. Na herstel volgt binnen een minuut 1900.
- **1004 Agendakoppeling werkt al langer dan 4 uur niet:** tab *Agenda en e-mail*: de status (pauze en reden), **Verbinding testen**, en de lijst met mislukte afspraken (**Opnieuw proberen**). Vaak: Exchange of het netwerk is weg, het wachtwoord of de rechten van het serviceaccount zijn veranderd, of het Kerberos-ticket lukt niet. Nieuwe afspraken blijven gewoon in de app staan en gaan alsnog naar Exchange zodra de koppeling werkt; dan volgt 1900.
- **1005 Herinneringen wachten: Send As ontbreekt**: het serviceaccount mag niet versturen als de balie-postbus. Er gaat geen enkele herinnering weg; ze blijven wachten (er gaat niets verloren, behalve een herinnering waarvan de afspraak intussen binnen een uur begint). Vraag de Exchange-beheerder om Send As voor het serviceaccount op de balie-postbus (TECHNISCHE-NASLAG 8.7, punt 7) en klik daarna op de tab *Agenda en e-mail*, blok *Herinneringen*, op **Testmail versturen**. Lukt die, dan gaan de wachtende herinneringen in de volgende ronde weg en volgt 1900; anders probeert de app het elke 15 minuten zelf. De melding komt opnieuw na 4 uur zolang het duurt.
- **1006 Dagrapport per e-mail niet verstuurd**: het dagrapport van de genoemde datum is niet uitgegaan, na drie nieuwe pogingen of meteen bij een blijvende fout (bijvoorbeeld zonder Send As). Alleen dat rapport; de andere e-mails gaan door. Lees de reden op de tab Agenda en e-mail, blok Dagrapport per e-mail; los de oorzaak op (Send As, verbinding, TECHNISCHE-NASLAG 8.7) en stuur het rapport met **Nu mailen** op het tabblad Afspraken. Na het volgende geslaagde dagrapport volgt 1900. De reden in het blok en in de auditlog is een gewone zin: bij `ErrorIrresolvableConflict` controleer Send As (die fout komt in de minuten nadat Send As is gegeven of ingetrokken), bij een time-out gewoon opnieuw proberen.
- **1007 Concept van het dagrapport niet verwijderd**: na een mislukte verzending van het dagrapport of **Nu mailen** kon de app het concept niet uit *Concepten* van de balie-postbus halen. Eenmalig per geval, zonder herstelmelding. De volgende verzending ruimt het op als het ouder is dan tien minuten; komt de melding vaker, kijk dan in *Concepten* en controleer de verbinding en de rechten (TECHNISCHE-NASLAG 8.7).
- **Mislukte herinneringen** (geen eigen melding): staan op de tab *Agenda en e-mail*, blok *Herinneringen*, onder *Mislukte herinneringen*, met dag, tijd, dienst en een Nederlandse reden (geen naam of adres). Een tijdelijke fout probeert de app zelf opnieuw (na 1, 5 en 15 minuten, daarna elk uur, tot 24 uur); daarna klik je, als de oorzaak is opgelost, op **Opnieuw proberen**. Een herinnering voor een afspraak die binnen een uur begint, gaat niet meer weg (overgeslagen). Ligt de hele koppeling stil (geen verbinding), dan wachten ook de herinneringen; dat valt onder 1004.

Zo zien de teksten met een aantal eruit (enkelvoud en meervoud): 1004 "De agendakoppeling werkt al 5 uur niet: 1 afspraak wacht op Exchange en 0 afspraken zijn mislukt.", 1005 "… (Send As ontbreekt). 3 herinneringen wachten. …" en 1900 "Hersteld: het probleem van melding 1003 is voorbij (na 1 minuut)." of "(na 12 minuten)."

1100 (gestart) en 1900 (hersteld) zijn informatie: niets te doen. Komt 1100 vaker voor dan verwacht (zonder update of recycle), kijk dan of de app pool herstart door fouten (`-Verify`, *Opstartfouten*).


---

## 10. Exports met persoonsgegevens (tab Overzicht en export)

Een export van de tab *Overzicht en export* (CSV of Excel) bevat persoonsgegevens: naam, e-mailadres, organisatie en vierlettercode per afspraak, en het aantal keer niet verschenen per persoon. De app bewaart er niets van; het bestand staat daarna alleen op de computer van de beheerder, en de beheerder is er verantwoordelijk voor. Afspraken:

- **Alleen maken als het nodig is**, met de kleinste selectie die volstaat (een periode, de diensten, de statussen).
- **Bewaren** alleen op een plek die de organisatie daarvoor aanwijst (een persoonlijke map of een afgeschermde teamschijf), niet op een gedeelde schijf voor iedereen, niet in een mailbijlage naar buiten en niet op een privéapparaat.
- **Weggooien** zodra de vergelijking of het overzicht klaar is (bij voorkeur dezelfde dag), ook uit de map *Downloads* en de prullenbak; een afgeleid Excel-bestand met dezelfde gegevens ook.
- **Nooit langer bewaren** dan de bewaartermijn van de afspraken zelf (tab *Instellingen*, blok *Bewaartermijn*).
- Elke export staat in de auditlog (wie, wanneer, welke periode, hoeveel rijen), zonder namen en zonder zoekterm. Kijk daar bij twijfel of onverwachte exports zijn gemaakt.
