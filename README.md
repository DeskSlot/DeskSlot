# DeskSlot

**Stand:** 8 december 2026

> **In English.** DeskSlot is a booking system for an IT service desk: during large replacement campaigns (for example hundreds of laptops and phones), users book a time slot at the desk themselves, and the appointment lands in the desk's Exchange calendar. It has a management portal for services, capacity, attendance, reports and invitation campaigns, and runs on Windows Server with IIS and SQLite, without internet access. The documentation and the screens are in Dutch for now. Tested: single sign-on with ADFS (OpenID Connect) and Exchange on-premises via EWS, on Windows Server 2025. Not tested: Entra ID. Not built: Exchange Online (Microsoft Graph). There has been no independent security review or penetration test yet.

> **Beheerder?** Begin met de [Handleiding installatie](docs/HANDLEIDING-INSTALLATIE.md), de [Netwerkbenodigheden](docs/NETWERKBENODIGHEDEN.md) en de [Handleiding inrichting en overdracht](docs/HANDLEIDING-INRICHTING-EN-OVERDRACHT.md). Deze README en `docs/TECHNISCHE-NASLAG.md` zijn voor ontwikkelaars en de technische naslag.

Wat het doet: gebruikers kiezen op een startpagina met tegels een dienst, een dag en een tijd, en krijgen een uitnodiging in hun agenda; de balie ziet de afspraken van de dag, legt de aanwezigheid vast en drukt een PDF af; beheerders richten diensten, plekken, openingstijden en toegang in, koppelen SSO, Exchange en TOPdesk, en sturen uitnodigingscampagnes. Wat de app doet, staat in het functioneel ontwerp; hoe het gebouwd is, in het technisch ontwerp. Wat nog niet gebouwd is, staat onderaan en in FO 16.

**Begin hier:** [docs/TECHNISCHE-NASLAG.md](docs/TECHNISCHE-NASLAG.md)

## Documentatie

- [docs/FO-DeskSlot.md](docs/FO-DeskSlot.md) en [docs/TO-DeskSlot.md](docs/TO-DeskSlot.md): functioneel en technisch ontwerp (met PDF-versie).
- [docs/TECHNISCHE-NASLAG.md](docs/TECHNISCHE-NASLAG.md): tools installeren, eerste keer draaien, en wat er nodig is op een server zonder internet.
- [docs/INSTRUCTIES-ADFS.md](docs/INSTRUCTIES-ADFS.md): ADFS inrichten (voor de ADFS-beheerder). Getest met ADFS op Windows Server Core; niet nagelopen bij een andere organisatie.
- [THIRD-PARTY.md](THIRD-PARTY.md): alle gebruikte onderdelen van derden, met versie, licentie en of ze zelf verbinding naar buiten maken.
- [docs/ONDERHOUD-EN-BEVEILIGING.md](docs/ONDERHOUD-EN-BEVEILIGING.md): controles op kwetsbaarheden en nieuwe versies, de offline-controle, en Dependabot.
- **Tests:** `dotnet test` in de projectmap draait alle tests; **alle tests moeten slagen**. Je ziet drie regels `Passed!`, één per testproject: `DeskSlot.Tests` (de unit-tests), `DeskSlot.WebTests` (tests die de hele app in het geheugen starten, met een eigen tijdelijke database en sleutelmap; jouw ontwikkeldatabase wordt niet aangeraakt) en `DeskSlot.UiTests` (de schermtest; die doet niets zonder `DESKSLOT_URL`, maar telt wel als geslaagd). **Stop eerst de app** (Ctrl+C in het venster van `dotnet run`): `DeskSlot.WebTests` verwijst naar het webproject, en zolang de app draait geeft `dotnet test` de fout "file is locked". Daaronder valt `OfflineTests`: die faalt als er in `wwwroot` een externe verwijzing staat (de app mag in productie geen internet nodig hebben). Los draaien: `dotnet test tests/DeskSlot.Tests --filter OfflineTests`. Ook `InlineStyleTests` hoort erbij: die faalt als er in `wwwroot` een inline stijl (`style="…"`) staat; zet opmaak als klasse in `css/site.css` (nodig voor de CSP). Ook `DocumentationTests` hoort erbij: die faalt als een Markdown-bestand een stuurteken bevat (bijvoorbeeld een BEL-teken waar in een pad `\a` stond).
- [docs/GEGEVENSOVERZICHT.md](docs/GEGEVENSOVERZICHT.md): het gegevensoverzicht voor de FG met de standaardwaarden; **gegenereerd** uit de code met `dotnet run --project tools/MakePdf` (niet met de hand wijzigen).

## Het oplossingsbestand

Het oplossingsbestand `DeskSlot.slnx` staat in Git. Het is ooit aangemaakt met de .NET SDK zelf (een handgemaakt `.sln` werd door nieuwere .NET-versies geweigerd). Daardoor werken `dotnet test` en `dotnet build` in de projectmap. Ontbreekt het bestand toch, maak het dan opnieuw in de projectmap:

```
dotnet new sln -n DeskSlot
dotnet sln add src/DeskSlot.Core src/DeskSlot.Data src/DeskSlot.Web tests/DeskSlot.Tests tests/DeskSlot.UiTests tests/DeskSlot.WebTests
```

`tools/MakePdf` hoort er bewust niet in (alleen voor ontwikkeling). Zonder oplossingsbestand kan het ook per project: `dotnet test tests/DeskSlot.Tests`.

## Na het overschrijven met een nieuwe zip: eerst opschonen

Bestanden uit een zip kunnen een oudere wijzigingsdatum hebben dan de programma's die je eerder bouwde. .NET denkt dan dat er niets veranderd is en gebruikt de oude versie. Draai daarom na elke nieuwe zip, in de projectmap:

```
dotnet clean
dotnet build
```

Pas daarna `dotnet run` of `dotnet test`. Zie je gedrag dat niet bij de code past, doe dit dan eerst.

## Starten

```
dotnet test
dotnet run --project src/DeskSlot.Web
```
Open http://localhost:5080. De app luistert ook op https://localhost:5443 (nodig voor SSO; vertrouw eenmalig het ontwikkelcertificaat met `dotnet dev-certs https --trust`). Bij de start toont de app welk databasebestand hij gebruikt (bij `dotnet run`: `src\DeskSlot.Web\data\app.db`). Bestaat het nog niet, dan maakt de app het aan met de migraties en vult het met zes voorbeelddiensten (laptop, telefoon, monitor, tablet) die nog niet actief zijn: zet er een op **Actief** op de pagina **Diensten** van het beheer voordat je een afspraak probeert.

**Een database uit een oudere ontwikkelversie** (gemaakt vóór de migraties) weigert de app: "Deze database komt uit een oudere ontwikkelversie. Stop de app, hernoem … en start opnieuw." Er wordt dan niets gewijzigd. Stop de app en hernoem **alle drie** de bestanden samen, voor zover ze bestaan: `app.db`, `app.db-wal` en `app.db-shm` (bijv. naar `app-oud.db`, `app-oud.db-wal` en `app-oud.db-shm`). Blijft een oud `-wal`-bestand achter, dan kan SQLite dat op de nieuwe database toepassen en die beschadigen. In PowerShell, in `src\DeskSlot.Web`:

```
Get-ChildItem data\app.db*
Rename-Item data\app.db app-oud.db
if (Test-Path data\app.db-wal) { Rename-Item data\app.db-wal app-oud.db-wal }
if (Test-Path data\app.db-shm) { Rename-Item data\app.db-shm app-oud.db-shm }
```

Start daarna opnieuw en maak eerst weer een beheerder aan met `--create-admin`.

## Beheerportaal

1. Maak eenmalig een beheerder aan (het wachtwoord wordt gevraagd en is onzichtbaar; minimaal 14 tekens):
   ```
   cd src/DeskSlot.Web
   dotnet run -- --create-admin jouwnaam
   ```
2. Start de app (`dotnet run`) en open **http://localhost:5080/admin/** (met de slash aan het eind). Log in; je moet het wachtwoord direct wijzigen. Een beheersessie eindigt na 30 minuten zonder gebruik, en hoe dan ook 8 uur na het inloggen; daarna log je opnieuw in.
3. Tabblad **Afspraken** (voor baliemedewerkers en beheerders; een baliemedewerker ziet alleen de tabbladen Afspraken en Rapporten): kies een dag (standaard vandaag; snelkeuzes Vandaag, Morgen, Volgende werkdag, of de kalender) en eventueel een of meer diensten. Je ziet de afspraken van die dag op tijd, met naam, organisatie, dienst en status, en de markering "nog niet in de agenda" als de afspraak nog niet in de balie-agenda staat. **PDF maken** downloadt het rapport "Afspraken per dag" (liggend A4, per dienst met de status en een leeg vakje om aanwezigheid met de hand af te vinken, en een dagraster); het wordt bij elke klik opnieuw gemaakt, niet op de server bewaard en komt in de auditlog (zonder namen van gebruikers). Hooguit 6 PDF's per minuut per gebruiker en 1000 afspraken per rapport. Het dagoverzicht en de PDF tonen hooguit een jaar terug, met een vaste regel als de gekozen dag daar (bijna) buiten valt; oudere afspraken staan op de tab Overzicht en export.
   - **Aanwezigheid**: per afspraak **Verschenen** en **Niet verschenen**, vanaf het begin van de afspraak (ook voor eerdere dagen); een fout herstel je met de andere knop of **Terugzetten**; een afspraak die *Niet geregistreerd* is, kan alsnog. **Alles verschenen** zet alle begonnen afspraken met *Geboekt* op *Verschenen*, na een bevestiging met het aantal. Na *Niet verschenen* vraagt het scherm **"Opnieuw uitnodigen?"**: de gebruiker krijgt één keer een e-mail vanuit de balie-postbus met een link om een nieuwe afspraak te maken (alleen als de EWS-URL, de balie-postbus en het webadres van de app zijn ingevuld; de tekst stel je in op de tab **Agenda en e-mail**, blok *Opnieuw uitnodigen*). Bovenaan staat een waarschuwing als er afspraken van eerdere dagen nog geen registratie hebben, met een knop per dag. Niet verschijnen heeft geen gevolgen: de gebruiker kan altijd opnieuw boeken.
   - **Nu mailen**: de PDF van de gekozen dag als bijlage naar één intern adres, ook voor een gesloten dag of een dag zonder afspraken.
   - **Annuleren door de balie**: per afspraak **Annuleren** en in de werkbalk **Alle afspraken van deze dag annuleren**, alleen *Geboekt* en nog niet begonnen, met een verplichte reden. De gebruiker krijgt de afzegging in de agenda en een e-mail met de reden en een link (tekst op de tab **Agenda en e-mail**, tabblad Annuleren door de balie). Onder de lijst staat *Geannuleerd door de balie* met de stand van de e-mail.
   - Tabblad **Rapporten** (voor baliemedewerkers en beheerders): vier PDF-rapporten, bij elke klik vers gemaakt en niet bewaard: **Weekoverzicht** (per dag het aantal afspraken per dienst en de bezetting in procenten, met afwijkende plekken en gesloten dagen), **Bezetting en voortgang** (per dienst naar status), **Niet verschenen** (om opnieuw uit te nodigen) en **Conflicten** (geboekte afspraken die niet meer bij de regels passen). De week kies je met **Vorige week**, **Deze week** en **Volgende week**, met de gekozen week uitgeschreven ("Week <nummer>: maandag <dag> t/m vrijdag <dag> <maand> <jaar>"); bij een periode staan *Van* en *Tot en met* met een regel met de gekozen periode.
4. Tabblad **Diensten**: tegels aanmaken, wijzigen, niet actief maken (archiveren), terugzetten, kopiëren en de volgorde bepalen. Een dienst die niet actief is en geen toekomstige afspraken heeft, kun je in het blok *Niet actief* **verwijderen**: met zijn afspraken uit het verleden, na het typen van de naam van de dienst (exporteer de afspraken eerst als je ze wilt bewaren). Het icoon kies je uit een vaste bibliotheek van 21 iconen in één stijl, met een live voorbeeld van de tegel; met **Combinatie** kies je twee verschillende iconen die samen op de tegel staan, met een & ertussen (bijvoorbeeld laptop & telefoon). Diensten worden nooit verwijderd maar niet actief gemaakt; die staan onder het blok **Niet actief (n)**, dat standaard dicht staat. Met **Kopiëren** start je een nieuwe dienst met dezelfde instellingen: hij staat nog niet aan en heeft geen zichtbaarheidsperiode, en er wordt pas iets opgeslagen als je op *Opslaan* klikt. Twee diensten mogen niet dezelfde naam én ondertitel hebben. Een dienst verdwijnt automatisch buiten zijn periode 'zichtbaar van/tot'.
   - **Toegang**: per dienst bepaal je wie hem mag boeken, met **toelatingsregels** en **uitsluitregels** op organisatie en afdeling (is, is niet, is een van, is geen van, begint met, begint niet met). Binnen een regel moeten alle voorwaarden kloppen; één toelatingsregel is genoeg; een uitsluitregel wint altijd. Zonder regels: iedereen. Waarden kies je uit de bekende organisaties en afdelingen (gegroepeerd per hoofdafdeling) of je typt ze zelf. Een samenvatting in gewone zinnen staat onder de regels en in de kolom **Toegang** van de lijst. Met **Test deze gebruiker** zie je voor een bekende gebruiker (of zelf ingevulde waarden) of die toegang heeft, door welke regel, en welk gegeven eventueel ontbreekt. Per dienst kies je of de tegel zonder toegang **verborgen** wordt (standaard) of **getoond met uitleg**. Ontbreekt bij iemand een gegeven dat de uitkomst bepaalt, dan ziet die de tegel uitgeschakeld met "Je gegevens zijn niet compleet". Bestaande afspraken blijven altijd staan; kopiëren neemt de regels mee. Grenzen: 20 regels, 10 voorwaarden per regel, 20 waarden per voorwaarde.
   - **Persoonlijke uitzonderingen**: onder het blok Toegang maak je per persoon een uitzondering: **altijd toelaten** of **altijd weigeren**. Die gaat vóór alle regels, ook als organisatie of afdeling ontbreekt. Kies een bekende gebruiker (zoeken op naam of e-mailadres, vanaf 2 tekens) of typ een e-mailadres; een adres dat nog niet bekend is, wordt gekoppeld zodra die persoon zich met dat adres (uit de aanmelding) aanmeldt. Een opmerking is verplicht, een einddatum optioneel (geldt tot en met die dag). Elke uitzondering wordt meteen opgeslagen; bij een nieuwe dienst eerst de dienst opslaan. Kopiëren neemt de uitzonderingen niet mee. Hooguit 200 per dienst.
   - **Impactmelding**: neemt een wijziging van de regels of een uitzondering iemand met een toekomstige afspraak de toegang af, dan vraagt het portaal eerst: "N toekomstige afspraken horen bij gebruikers die na deze wijziging geen toegang meer hebben." met de lijst en **Niet opslaan** of **Toch opslaan**. De afspraken blijven altijd staan.
   - **Let op:** organisatie en afdeling worden bijgewerkt bij elke aanmelding met SSO. Een gewijzigde afdeling telt pas na de volgende aanmelding (na Afmelden, of als de sessie na standaard 8 uur is verlopen).
5. Tabblad **Regels en capaciteit**: aantal plekken (1 tot 50), marge, de stap voor begintijden (5, 10, 15, 20 of 30 minuten, standaard 15, voor alle diensten), openings- en sluitingstijd, pauzes, gesloten dagen, boekingsvenster, de minimale voorbereidingstijd (tijden die al begonnen zijn of te snel beginnen, worden niet aangeboden), vasthoudtijd, en **afwijkend aantal plekken** per datum of weekdag/dagdeel. Wijzigingen gelden direct, zonder herstart.
6. Lager aantal plekken dan er al afspraken zijn? Dan krijg je vooraf een waarschuwing met de betreffende momenten. Bestaande afspraken blijven staan.
7. Tabblad **Startpagina**: bovenaan het blok **Mededeling**, een balk bovenaan de gebruikerspagina (ook op het aanmeldscherm en de weigerpagina's, zonder aanmelding) in drie niveaus (Info, Waarschuwing, Storing), met een periode en een voorbeeld; platte tekst, hooguit 300 tekens. Daaronder titel, ondertitel en toelichting boven de tegels. De toelichting maak je op met een editor (vet, cursief, onderstrepen, kop, opsomming, genummerde lijst, koppeling, uitgelicht blok). **Voorbeeld bekijken** toont de tekst zoals gebruikers hem zien, nog zonder op te slaan. Na **Opslaan** is hij direct zichtbaar. **Standaardtekst herstellen** zet een neutrale tekst terug. Onder **Vorige versies** staan de huidige tekst en de laatste 10 vorige versies; elke versie kun je bekijken en terugzetten. Zolang er niets is opgeslagen, zien gebruikers de standaardtekst.
8. Tabblad **Instellingen**: alleen voor beheerders, direct van kracht en met auditregel (oude en nieuwe waarde).
   - **Inloggen:** *Toegestane IP-adressen en ranges voor lokaal inloggen en beheer* (één per regel, maximaal 50; `0.0.0.0` of leeg = geen beperking). Geldt voor lokaal inloggen en voor de beheerrechten van SSO-gebruikers (beheerder en baliemedewerker); gewone gebruikers die een afspraak maken worden niet beperkt. Je ziet met welk IP-adres je nu verbonden bent. De controle geldt bij het inloggen én bij elke actie in het beheer. Sluit een nieuwe range je eigen adres uit, dan krijg je eerst een waarschuwing en moet je bewust bevestigen.
   - **Lokale login aan/uit:** de schakelaar staat vast op "aan". De lokale beheerlogin blijft altijd beschikbaar als noodtoegang, ook nu beheerders met SSO kunnen aanmelden; zo kan niemand zich per ongeluk helemaal buitensluiten.
   - **Algemeen:** de organisatienaam (koptekst en paginatitel, maximaal 60 tekens), het **webadres van de app** (de link in de afspraak en alle e-mails, met een waarschuwing als het niet de naam is waarop het beheer is geopend) en de tijdzone (keuze uit een lijst). Bij een andere tijdzone blijven bestaande afspraken op hetzelfde moment staan (ze staan in UTC), maar de tijdsloten verschuiven.
   - **Back-up**: de dagelijkse back-up van de database in de map `backup` (aan/uit, tijdstip, standaard 01:30, en de bewaartermijnen: dagelijkse back-ups 14 dagen, kopieën vóór een migratie of update 30 dagen). Oude kopieën worden na elke geslaagde back-up automatisch opgeruimd, alleen bestanden met precies die namen. Een mislukte geplande back-up probeert de app tot drie keer opnieuw, met een uur ertussen. Na een herstel uit een kopie zet de app de database bij de start terug in de WAL-modus. Het blok toont de laatste back-up, de volgende en de nieuwste 10 in de map, met **Nu back-up maken**; kan de app de map niet lezen of er niet in schrijven, dan zegt het blok dat met de map, het account en de oplossing. Geen download (een kopie bevat alle persoonsgegevens). In Development staat de back-up standaard uit. Herstellen en de serverback-up: TECHNISCHE-NASLAG 8.9. **Na een herstel moeten beheerders en baliemedewerkers (en soms gebruikers) opnieuw aanmelden**; dat is geen fout (de reden staat in 8.9). Zet het dagrapport per e-mail vóór een herstel uit, anders kan het rapport van die dag een tweede keer uitgaan.
   - **Bewaartermijn**: de opschoontaak voor persoonsgegevens. Afspraken waarvan het einde langer dan de termijn (standaard 12 maanden, 3 tot en met 60) geleden is, worden geanonimiseerd; verlopen holds, afgehandelde rijen van de agenda-koppeling, ongebruikte e-mailadressen, oude gebruikers zonder rol en oude auditregels (eigen termijn) worden verwijderd. Eerst **Voorbeeld** (aantallen per soort), dan **Nu uitvoeren** (met bevestiging); pas met **Automatisch opruimen** aan draait de taak elke nacht (standaard 02:30). Standaard uit. Persoonlijke uitzonderingen, lokale accounts en de back-ups blijven ongemoeid. Werking: TO 11.3.
9. Tabblad **Gebruikers**: de gebruikers die zich met SSO hebben aangemeld, met zoeken en filters op organisatie en afdeling. Per gebruiker de rol (Gebruiker, Baliemedewerker of Beheerder; geldt direct, nooit uit de aanmelding, rechten alleen vanaf de toegestane IP-adressen) en blokkeren of deblokkeren (een lopende sessie stopt direct). De gegevens komen van de aanmelding en zijn niet te wijzigen. Daaronder de **toegestane organisaties** (leeg = iedereen). Er blijft altijd minstens één beheerder. Baliemedewerkers en beheerders met een SSO-rol melden zich op `/admin/` aan met **Aanmelden met SSO**. Ook het **scheidingsteken van afdelingen** (standaard `/`) voor *begint met* in de toegangsregels per dienst.
10. Tabblad **SSO**: aanmelden met OpenID Connect instellen (ADFS, Entra ID of een andere aanbieder), met **Verbinding testen**; het clientgeheim wordt versleuteld bewaard en nooit teruggetoond; wijzigingen gelden direct. Met **Ook afmelden bij de aanbieder** (standaard aan) beëindigt Afmelden ook de sessie bij de aanbieder, zodat opnieuw aanmelden om het wachtwoord vraagt (met aanmelden zonder wachtwoord (geïntegreerde Windows-aanmelding) niet: dan meldt de browser direct weer aan; INSTRUCTIES-ADFS 8a); de tab toont de twee adressen die je bij de aanbieder registreert (na aanmelden en na afmelden), met kopieerknoppen (getest met ADFS; Entra ID niet getest). Een rol vervalt na 30 minuten zonder gebruik (instelbaar). De inactiviteit van rechten wordt in het geheugen bijgehouden: na een herstart van de app (of een recycle van de app pool) moet een SSO-beheerder of -baliemedewerker opnieuw aanmelden om de rechten terug te krijgen. De gewone gebruikerssessie blijft. Zie TECHNISCHE-NASLAG 8.8.
11. Tabblad **Auditlog**: logins, geweigerde logins, beëindigde sessies en alle wijzigingen. Alle regels van de bewaartermijn, 50 per pagina, met filters op periode (standaard de laatste 30 dagen), soort, wie en een zoekterm, en **Exporteren naar Excel** of **CSV** (alleen beheerders). Er staat ook een regel bij elke aanmelding met SSO van een baliemedewerker of beheerder ("aangemeld met SSO met rechten", met de rol en of de rechten gelden).
12. Tabblad **Gegevensoverzicht** (alleen beheerders): welke persoonsgegevens de app bewaart, waarvoor, wie ze ziet, hoe lang en hoe ze worden opgeruimd, met de ingestelde bewaartermijnen, de beveiligingsmaatregelen en wat de organisatie zelf moet invullen. Bedoeld voor de FG; met een knop **Afdrukken**.

Een lokaal account wijzigt zijn wachtwoord zelf met de knop **Wachtwoord wijzigen** in de kopbalk, naast **Uitloggen**; de andere sessies van dat account worden dan beëindigd. Na 5 foute pogingen is een account 15 minuten geblokkeerd. Het scherm geeft bij een foute combinatie, een onbekende gebruikersnaam en een geblokkeerd account dezelfde melding, zodat niet te zien is welke namen bestaan; in de auditlog zie je wel wat er gebeurde. Pogingen met onbekende namen of van buiten de IP-ranges worden begrensd vastgelegd (maximaal 20 regels per minuut, daarna een samenvattingsregel).

## Hulpscripts voor beheerders

| Map | Wat |
|---|---|
| `tools\Deploy` | Het uitrolscript voor IIS: pakket maken (`Publish-DeskSlot.ps1`) en op de server installeren, controleren, bijwerken en verwijderen (`Install-DeskSlot.ps1`); TECHNISCHE-NASLAG 8.1 en 8.6. |
| `tools\Adfs` | Het script voor de ADFS-beheerder (`Configure-AdfsDeskSlot.ps1`): de ADFS-configuratie voor deze app aanmaken, of alleen een leesbaar script met dezelfde stappen laten maken (met `-Kort` een kort script met alleen de opdrachten, zonder controles); INSTRUCTIES-ADFS 10.0. Zit in het uitrolpakket. |
| `tools\Release` | Het releasescript (`New-Release.ps1`): een geteste versie als GitHub Release neerzetten en oude releases opruimen, alleen op opdracht van de gebruiker; TECHNISCHE-NASLAG 8.1b. Alleen op de ontwikkel-pc. |
| `tools\MakePdf` | Maakt de PDF-versies van de documenten (alleen ontwikkeling). |

## Commando's

Commando's start je in `src\DeskSlot.Web` met `dotnet run -- <commando>` (op de server: `DeskSlot.Web.exe <commando>` in de map van de app). Zonder commando start de app.

| Commando | Wat het doet |
|---|---|
| `--create-admin <gebruikersnaam>` | Maakt een lokale beheerder aan of zet het wachtwoord opnieuw (een bestaand account met een andere rol wordt beheerder, met auditregel); het wachtwoord wordt gevraagd en moet bij de eerste login gewijzigd worden. |
| `--reset-ip-restriction` | Heft de IP-beperking voor lokaal inloggen op en zet lokale login aan, als je jezelf hebt buitengesloten. |
| `--set-ip-restriction <ranges>` | Stelt de IP-beperking voor lokaal inloggen in (bijv. 192.0.2.0/24; meerdere gescheiden door komma's), met dezelfde controle als de pagina Instellingen en een auditregel; voor de eerste inrichting (uitrolscript). |
| `--show-ip-restriction` | Toont de IP-beperking en of de pagina Instellingen waarschuwt dat er geen beperking is; wijzigt niets (afsluitcode 0 = beperking ingesteld, 2 = geen beperking). |
| `--help, -h` | Toont deze lijst met commando's. |

Een onbekend argument, bijvoorbeeld een typefout zoals `--create-adnin`, start de app **niet**: je krijgt de melding "Onbekend argument" met deze lijst, en het programma stopt met foutcode 1. Deze tabel komt uit `DeskSlot.Core/CommandLine.cs`; een test controleert dat hij gelijk blijft aan wat `--help` toont.

## Jezelf buitengesloten? Het noodcommando

Heb je een IP-range ingesteld die je eigen adres uitsluit, dan kun je het beheer niet meer in. Herstellen gaat zonder browser, op de computer waar de app staat:

```
cd C:\Dev\DeskSlot\src\DeskSlot.Web
dotnet run -- --reset-ip-restriction
```

Dit zet de IP-ranges terug naar `0.0.0.0` (geen beperking), zet lokale login aan, en schrijft een regel in de auditlog met als bron "opdrachtregel". Je ziet in gewone taal wat er veranderde, en welk databasebestand gebruikt is.

- **Draait de app al?** Dan geeft `dotnet run` een bouwfout, omdat de draaiende app de bestanden vasthoudt. Gebruik dan `dotnet run --no-build -- --reset-ip-restriction` (gebruikt de bestaande build). De wijziging geldt in de draaiende app direct; die leest de instellingen bij elk verzoek opnieuw.
- **Welke database?** Elk commando toont het volledige pad van het databasebestand. Bij `dotnet run` is dat altijd `src\DeskSlot.Web\data\app.db`. Op de server (`DeskSlot.Web.exe --reset-ip-restriction`) is het `<map van de app>\data\app.db`, ongeacht de map waarin je het commando start, tenzij in `appsettings.Production.json` een absoluut pad staat. Stond er nog geen database, dan meldt het commando dat het een nieuwe, lege database heeft aangemaakt.
- Voor `--create-admin` geldt hetzelfde: gebruik `--no-build` als de app al draait, en start in de juiste map.

## Wat staat waar

| Instelling | Waar | Hoe wijzigen |
|---|---|---|
| Database-verbinding (`ConnectionStrings:Default`) | `appsettings.json` (standaard `data/app.db`); optioneel een absoluut pad in `appsettings.Production.json` (voorbeeld: `docs/appsettings.Production.example.json`) | Bestand (bootstrap, nodig vóór de app de database kan lezen). Een relatief pad geldt vanaf de projectmap (`dotnet run`) of de programmamap (gepubliceerde app); een absoluut pad wint |
| Omgeving (Development/Production) | Omgevingsvariabele `ASPNETCORE_ENVIRONMENT` (lokaal: `Properties/launchSettings.json`) | Omgeving van de server |
| Logniveau, `AllowedHosts` | `appsettings.json` | Bestand (standaard ASP.NET; geen beheerinstelling) |
| Lokale login, IP-ranges, organisatienaam, webadres van de app, tijdzone | Database (tabel `Settings`, sleutel `portal`; tijdzone in `scheduling`) | Beheer, tab **Instellingen** |
| Openingstijden, pauzes, plekken, marge, stap voor begintijden, venster, vasthoudtijd, gesloten dagen, afwijkingen | Database (`Settings`, sleutel `scheduling`; tabel `CapacityOverrides`) | Beheer, tab **Regels en capaciteit** |
| Diensten | Database (tabel `Services`) | Beheer, tab **Diensten** |
| Toegangsregels per dienst | Database (tabellen `ServiceAccessRules` en `ServiceAccessConditions`; scheidingsteken van afdelingen in `Settings`, sleutel `access`) | Beheer, tab **Diensten** (blok Toegang); scheidingsteken op tab **Gebruikers** |
| Persoonlijke uitzonderingen per dienst | Database (tabel `PersonalAccess`) | Beheer, tab **Diensten** (blok Persoonlijke uitzonderingen) |
| Teksten van de startpagina | Database (`Settings`, sleutel `startPage`) | Beheer, tab **Startpagina** |
| Mededeling op de gebruikerspagina | Database (`Settings`, sleutel `announcement`) | Beheer, tab **Startpagina** |
| Tekst van de uitnodiging na Niet verschenen | Database (`Settings`, sleutel `invitation`); de verzendstatus per afspraak in de tabel `Invitations` | Beheer, tab **Agenda en e-mail** (blok Opnieuw uitnodigen); de vraag zelf op tab **Afspraken** |
| E-mail bij annuleren door de balie (aan/uit, tekst) | Database (`Settings`, sleutel `cancellation`); de reden en de verzendstatus per afspraak in de tabel `DeskCancellations` | Beheer, tab **Agenda en e-mail** (tabblad Annuleren door de balie); het annuleren zelf op tab **Afspraken** |
| Dagrapport per e-mail (aan/uit, ontvangers, tijdstip, dag, onderwerp, tekst) | Database (`Settings`, sleutel `dayReport`); de verzendstatus per datum in de tabel `DayReports` | Beheer, tab **Agenda en e-mail** (blok Dagrapport per e-mail) |
| Logo in de PDF's | Database (`Settings`, sleutel `logo`) | Beheer, tab **Instellingen** (blok Logo in de PDF's) |
| Dagelijkse back-up (aan/uit, tijdstip, bewaartermijnen) en de uitkomst van de laatste | Database (`Settings`, sleutels `backup` en `backupStatus`) | Beheer, tab **Instellingen** (blok Back-up) |
| Opschoontaak voor de bewaartermijn (aan/uit, tijdstip, termijnen) en de uitkomst van de laatste run | Database (`Settings`, sleutels `retention` en `retentionStatus`) | Beheer, tab **Instellingen** (blok Bewaartermijn) |
| Lokale beheerders | Database (tabel `LocalUsers`) | `--create-admin` (later: beheer, A3a) |
| Noodherstel IP-beperking | — | `--reset-ip-restriction` |
| IP-beperking bij de eerste inrichting | — | `--set-ip-restriction <ranges>` (het uitrolscript), daarna de tab **Instellingen** |

**Beginwaarden:** bij de eerste start legt de app de beginwaarden eenmalig in de database vast. Staan `Scheduling` of `LocalLogin` nog in `appsettings.json` (een oudere installatie), dan neemt de app die over; anders gelden neutrale standaardwaarden uit de code: 09:00-16:30 met pauze 12:30-13:00, 5 plekken, marge 5 minuten, venster 1 dag tot 9 weken, vasthoudtijd 10 minuten, de tijdzone van de server, lokale login aan, geen IP-beperking, organisatienaam "Reserveringssysteem". Daarna is de database leidend; wat later nog in `appsettings.json` staat, wordt genegeerd.

**Achter een proxy of load balancer:** de app gebruikt voor de IP-controle het adres van de directe verbinding en vertrouwt bewust géén `X-Forwarded-For`-kopregels (die kan iedereen meesturen). Komt de app achter een proxy of load balancer, dan ziet hij alleen het adres van die proxy. Dan moet de app de kopregel alleen accepteren van de vaste adressen van jullie eigen proxy's (`ForwardedHeaders` met `KnownProxies`). Dat is nu niet gebouwd; zie TO 5.5.

## Wat kun je proberen

- Doorloop: tegels, dag kiezen, tijd kiezen, samenvatting, boeken.
- Wijzig of annuleer je afspraak via het blok "Je afspraken".
- **Toegangsregels testen zonder SSO:** geef de testgebruiker een organisatie en afdeling: `http://localhost:5080/api/dev/login?sam=user1&organization=Organisatie%20A&department=AB%2FCD` (`%20` is een spatie, `%2F` een `/`). Een lege waarde (`department=`) betekent "ontbreekt"; zonder de parameter geldt weer "Voorbeeldorganisatie" en geen afdeling.
- **Meerdere gebruikers testen:** wissel van testgebruiker met `http://localhost:5080/api/dev/login?sam=user1`. De testnaam mag letters, cijfers, punt, liggend streepje en koppelteken bevatten, 1 tot 20 tekens (zoals een aanmeldnaam uit AD), en wordt in hoofdletters bewaard (`USER1`). Boek met vijf verschillende codes hetzelfde tijdslot: de zesde krijgt "Deze tijd is zojuist door iemand anders gekozen."
- Regels en instellingen aanpassen: in het beheerportaal (`/admin/`), tabs **Regels en capaciteit** en **Instellingen**. Er staan geen beheerinstellingen meer in `appsettings.json` (zie "Wat staat waar").

## Ontwerpkeuzes

- **Sloten:** alle diensten beginnen op dezelfde stap, vanaf de openingstijd (*Stap voor begintijden*, standaard 15 minuten): 09:00, 09:15, 09:30, enzovoort, ook na een pauze. Een afspraak duurt 25 minuten (per dienst `SlotMinutes`); daarna houdt de marge (5 minuten) die plek nog bezet. Of een tijd vrij is, hangt af van het aantal afspraken op het drukste moment. De duur stel je per dienst in (beheer, tab **Diensten**), de stap en de marge op de tab **Regels en capaciteit**.
- **Capaciteit:** alle diensten delen dezelfde plekken (één tafel; het aantal is instelbaar, standaard 5). Een bestaande afspraak of hold bezet zijn tijd plus de marge.
- **Dubbele boekingen:** een hold (10 minuten) houdt een plek vast bij het samenvattingsscherm; boeken en vasthouden lopen door één slot (`SemaphoreSlim`) met een database-transactie per actie. Dit gaat uit van één draaiende instantie van de app. Dat dezelfde gebruiker een dienst niet twee keer boekt, controleert de app binnen datzelfde slot (foutcode `AlreadyBooked`); in de database bewaakt een gefilterde unieke index op (gebruiker, dienst) voor geboekte en verschenen afspraken dat ook (geannuleerde en niet-verschenen afspraken tellen niet mee). Wijzigen gebeurt in één transactie: eerst de oude afspraak annuleren, dan de nieuwe opslaan.
- **Tijden** staan in UTC in de database en worden berekend in de tijdzone uit de tab Instellingen (zomer- en wintertijd getest). Een andere tijdzone geldt direct.
- **Database met migraties (EF Core):** het schema staat in migraties in `src/DeskSlot.Data/Migrations`. Bij elke start (ook bij de commando's) voert de app openstaande migraties uit. Bestaat de database al en zijn er openstaande migraties, dan maakt de app eerst een kopie in de map `backup` naast de database (`app-before-migration-<datum>-<tijd>.db`, met SQLite `VACUUM INTO`); lukt die kopie niet, dan start de app niet. Een database zonder migratiegeschiedenis (uit een oudere ontwikkelversie) wordt geweigerd en niet gewijzigd. De app vervangt of hernoemt nooit zelf een database. De kopieën bevatten persoonsgegevens; de dagelijkse back-up ruimt ze na 30 dagen op (instelbaar; ONDERHOUD-EN-BEVEILIGING.md, sectie 4).
- **Sleutels en opstartcontrole:** de sleutels voor de login-cookie en versleutelde geheimen staan in de map `keys` naast de database (in ontwikkeling `src/DeskSlot.Web/data/keys`, buiten Git), op Windows versleuteld met DPAPI. Zo blijf je ingelogd na een herstart. Bij elke start (ook van de commando's) controleert de app eerst dat hij kan schrijven in `data`, `backup` en `keys`; zo niet, dan stopt hij met een Nederlandse melding met de map, het account en de oplossing. Buiten Windows start de app alleen in Development. Een onleesbaar geheim geeft de uitkomst "onleesbaar" en een waarschuwing in het log, geen crash (`SecretProtector`; het gebruik ervan komt bij ADFS). Zie TO 5.8 en ONDERHOUD-EN-BEVEILIGING.md, sectie 5.
- **Beveiligingskoppen:** elk antwoord krijgt vaste beveiligingskoppen (`SecurityHeaders.cs`, alle waarden op één plek; API-antwoorden ook `Cache-Control: no-store`), buiten Development over https ook HSTS (30 dagen). Onder IIS haalt `web.config` de koppen `Server` en `X-Powered-By` weg. Zie TO 13. Let op: Een browser onthoudt HSTS per hostnaam, ongeacht de poort. Heeft een browser ooit een HSTS-kop voor `localhost` gekregen (bijvoorbeeld bij een https-proef zoals de IIS-proef, of van een ander programma), dan stuurt hij daarna ook `http://localhost:5080` naar https, en lijkt de ontwikkelversie onbereikbaar. De app zelf stuurt geen HSTS in Development, en ook buiten Development niet voor `localhost`, `127.0.0.1` en `[::1]` (standaard van ASP.NET). Wissen in Edge: open `edge://net-internals/#hsts`, vul bij *Delete domain security policies* `localhost` in en klik *Delete* (in Chrome: `chrome://net-internals/#hsts`).
- **CSRF-bescherming:** elk wijzigend verzoek naar de API (POST, PUT, DELETE, PATCH, ook inloggen) moet de kopregel `X-DeskSlot-Request: 1` hebben, en als de browser `Origin` of `Sec-Fetch-Site` meestuurt, moet die van deze site zelf komen (`same-origin`). Anders: 403. De schermen zetten de kopregel zelf (in `api()` van `app.js` en `admin.js`). Probeer je iets met `curl.exe -X POST`, zet dan `-H "X-DeskSlot-Request: 1"` erbij. Uitzondering: `POST /api/csp-report`. Zie TO 13.
- **Limieten op verzoeken (rate limiting):** inloggen 10 per minuut per gebruikersnaam en IP-adres, 20 per gebruikersnaam, 60 per IP-adres en 100 samen (één persoon met foute pogingen blokkeert een ander account niet), wachtwoord wijzigen 5, een PDF-rapport 6 per gebruiker (de rapporten van het tabblad Rapporten samen 12), Nu mailen van het dagrapport 3, vasthouden (hold) 30, boeken en annuleren samen 10, kalender en tijden samen 120 per minuut per gebruiker, en alle gebruikers-API's samen 20.000 per minuut per IP-adres. Daarboven: 429 en de melding "Wacht een minuut en probeer het dan opnieuw". Alle waarden staan op één plek: `src/DeskSlot.Web/RateLimits.cs`. **Lokaal ook:** alles komt van 127.0.0.1 en er is geen uitzondering; na 10 foute inlogpogingen met dezelfde gebruikersnaam (een geslaagde telt mee) wacht je met die naam dus een minuut; een andere naam kan meteen. Een herstart van de app zet de tellers op nul. Zie TO 13.
- **CSP (afgedwongen):** de browser krijgt een Content Security Policy die alleen scripts, stijlen, afbeeldingen en verbindingen van de app zelf toestaat, al het andere tegenhoudt en overtredingen meldt aan `POST /api/csp-report`. De app bewaart alleen regel, wat geblokkeerd werd en de paginanaam (geen IP-adres, gebruiker of adressen) en logt elke combinatie hooguit één keer per uur als waarschuwing; je ziet die regels in het venster van `dotnet run` ("CSP-melding (tegengehouden door de browser)"). In de browser: F12, tabblad *Console*. Vet, cursief en onderstreept uit Word en Google Docs komen in de editor over; kleuren, lettertypen en afbeeldingen bewust niet. Het beleid staat in `DeskSlot.Core/ContentSecurity.cs`. Zie TO 13.
- **Beheerschermen:** ook als lichte JavaScript-pagina's op een JSON-API (net als de boekschermen), niet als Razor Pages zoals in het TO stond. Dat houdt het aantal onderdelen klein; de API is beveiligd met de rol Beheerder.
- **Gebruiker:** buiten Development melden gebruikers zich aan met SSO (tabblad SSO; staat SSO uit, dan kan niemand een afspraak maken, en alleen de lokale beheerlogin werkt). `DevUserProvider` is een testgebruiker voor ontwikkelen en werkt alleen in Development.
- **Huisstijl:** kleuren staan alleen in `wwwroot/css/tokens.css`. Een logo is nog niet in te stellen; in de koptekst staat de eerste letter van de organisatienaam.
- **Teksten van de startpagina:** opgeslagen in de tabel `Settings` (sleutel `startPage`), samen met de vorige versies, zodat er geen nieuw databaseschema nodig was. De editor is Quill 2.0.3 (BSD-licentie), lokaal meegeleverd in `wwwroot/lib/quill` (geen CDN); het stijlbestand van Quill wordt niet gebruikt, de editorstijl staat in `site.css` met de kleurtokens. De server schoont de toelichting altijd op (`RichText.cs`, met HtmlSanitizer 9.2.1039, MIT): alleen alinea, vet, cursief, onderstrepen, opsommingen, kop (h2), koppelingen met `https://` of `mailto:` en het uitgelichte blok blijven over. Scripts, stijlen, afbeeldingen, formulieren en andere adressen verdwijnen.

## Een migratie toevoegen (bij een wijziging van het datamodel)

Verander je iets in het datamodel (`Models.cs` of `AppDbContext.cs`), maak dan een migratie. In de projectmap, in PowerShell:

```
dotnet tool restore
dotnet ef migrations add <KorteEngelseNaam> --project src/DeskSlot.Data --startup-project src/DeskSlot.Web
dotnet test
```

- `dotnet tool restore` haalt eenmalig het hulpprogramma `dotnet-ef` (vaste versie, staat in `dotnet-tools.json`).
- `migrations add` maakt drie bestanden in `src/DeskSlot.Data/Migrations` (de migratie, een `.Designer.cs` en het bijgewerkte `AppDbContextModelSnapshot.cs`). Leg ze alle drie vast in Git.
- `dotnet test` faalt als er een modelwijziging is zonder migratie (test `The_model_has_no_changes_without_a_migration`).
- Bekijk de SQL vooraf met `dotnet ef migrations script --project src/DeskSlot.Data --startup-project src/DeskSlot.Web`.
- Een migratie die nog niet in Git staat weer weghalen: `dotnet ef migrations remove --project src/DeskSlot.Data --startup-project src/DeskSlot.Web`.

## Nog niet gebouwd

- Lokaal gebruikersbeheer in het portaal (lokale accounts aanmaken en blokkeren, een lokaal account met de rol Baliemedewerker, TOTP); nu maakt alleen `--create-admin` een lokaal account.
- Verplaatsen door de balie (annuleren door de balie kan wel).
- Blokkades uit de balie-agenda, Exchange Online via Microsoft Graph, een diagnosepagina voor claims en een andere schermtaal.
- De volledige lijst staat in het functioneel ontwerp, hoofdstuk 16.

## PDF's maken

De documenten in `docs/` die een PDF-versie hebben (FO, TO, INSTRUCTIES-ADFS), maak je na een wijziging opnieuw met één commando in de projectmap:

```
dotnet run --project tools/MakePdf
```

Je moet per document `Gemaakt: docs\...pdf` zien. Het hulpprogramma zet Markdown om naar HTML (Markdig) en drukt dat af met Microsoft Edge (via Playwright): A4, met de bestandsnaam en "Pagina X van Y" in de voettekst, en met de kleuren uit `tokens.css`. Het gebruikt de Edge die al op Windows staat en haalt niets van internet. Alleen voor ontwikkeling: het staat niet in het oplossingsbestand en komt niet in `dotnet publish` of op de server. Eén document: `dotnet run --project tools/MakePdf -- docs/TO-DeskSlot.md`.

## Mappen

```
src/DeskSlot.Core    slotlogica en domeinmodel (geen database)
src/DeskSlot.Data    EF Core + SQLite, BookingService
src/DeskSlot.Web     API en schermen (wwwroot)
tests/DeskSlot.Tests unit- en integratietests (xUnit)
tests/DeskSlot.UiTests schermtests met Playwright
tests/DeskSlot.WebTests de hele app in het geheugen (WebApplicationFactory), met een tijdelijke database
docs/                    instructies, FO, TO, demo
tools/MakePdf            PDF-versies van de documenten maken (alleen ontwikkeling)
```

## Licentie

De app valt onder de Apache License 2.0: zie [LICENSE](LICENSE). De naam van de rechthebbende en de onderdelen van derden staan in [NOTICE](NOTICE) en [THIRD-PARTY.md](THIRD-PARTY.md). Hoe je een beveiligingslek meldt, staat in [SECURITY.md](SECURITY.md).

Bijdragen (pull requests) worden voorlopig niet aangenomen; een melding van een lek wel, via [SECURITY.md](SECURITY.md).
