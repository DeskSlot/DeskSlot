# Technisch Ontwerp: DeskSlot

**Stand:** 8 december 2026. **Hoort bij:** het functioneel ontwerp (`docs/FO-DeskSlot.md`). Dit document beschrijft het ontwerp zoals het in de code staat.

**Leeswijzer.** Hoofdstuk 2 en 3 geven de opbouw en de gegevens. Hoofdstuk 4 tot en met 10 beschrijven per onderdeel wat het doet, hoe het werkt, de regels en grenzen, de belangrijkste klassen en eindpunten en wat niet getest is. Hoofdstuk 11 tot en met 15 gaan over de taken op de achtergrond, het beheer, de beveiliging, de installatie en het testen. Hoofdstuk 16 noemt wat nog niet gebouwd is. Bijlage A somt alle eindpunten op.

---

## 1. Doel en uitgangspunten

Dit document beschrijft hoe het systeem uit het FO is gebouwd, wordt geïnstalleerd en is gekoppeld. De uitgangspunten:

- **Eenvoudig te beheren:** één webapplicatie, één databasebestand, op een Windows-server met IIS, met één werkproces.
- **Geen internet nodig:** alles wat browser en server gebruiken, wordt meegeleverd. De app maakt alleen verbinding met de interne SSO-aanbieder, de interne Exchange-server en de TOPdesk-API van de organisatie (ook als die in de cloud staat). `OfflineTests` bewaakt dat `wwwroot` geen externe verwijzing bevat.
- **Herbruikbaar zonder codewijziging:** organisatienaam, tijdzone, regels, teksten, koppelingen en claimnamen staan in het beheerportaal (FO 15.3). Alleen de database-verbinding, de omgeving en de poort staan in configuratie (12.1).
- **Weinig persoonsgegevens:** naam, e-mailadres, organisatie, afdeling, gebruikersnaam en (als de organisatie de claim instelt) de voornaam. Geen telefoonnummers. Een bewaartermijn met een opschoontaak (11.3).
- **Teksten op één plek per onderdeel:** zichtbare teksten staan in klassen `…Texts` (server) en objecten `…_TXT` (scherm), als hele zinnen met invulplaatsen, zodat later een taalbestand kan (16).
- **De code is de bron:** huisstijl in kleurtokens (`tokens.css`), gedrag vastgelegd in tests.
- **Koppelingen achter interfaces:** Exchange, TOPdesk en de adreslijst zijn in de tests vervangen door nagebootste onderdelen; wat alleen zo getest is, staat per onderdeel vermeld.

---

## 2. Architectuur

### 2.1 Stack en hosting

```
Browser ──HTTPS──> IIS (één werkproces) ──> ASP.NET Core ──> SQLite (data\app.db)
                                              ├─ SSO-aanbieder (OpenID Connect)
                                              ├─ Exchange (EWS, Kerberos) -> balie-postbus
                                              ├─ TOPdesk (REST, HTTPS)
                                              └─ achtergrondtaken (hetzelfde proces)
```

| Onderdeel | Keuze |
|---|---|
| Platform | .NET 10 met ASP.NET Core; de exacte versies van alle onderdelen staan in `THIRD-PARTY.md` en de lockbestanden (`packages.lock.json`) |
| Webopzet | Minimal API (`Program.cs` en een bestand per gebied, zoals `CalendarApi.cs`) met lichte JavaScript-schermen in `wwwroot`; geen Razor Pages |
| Hosting | IIS op Windows Server, in-process, met de ASP.NET Core Hosting Bundle; app pool met één werkproces, zonder overlappende recycle, `AlwaysRunning` en `preloadEnabled` (14.1) |
| Database | SQLite via Entity Framework Core met migraties, in WAL-modus (3.1) |
| Aanmelden | Lokale accounts (noodtoegang) en een generieke OpenID Connect-koppeling (5) |
| PDF | PDFsharp en MigraDoc exact 6.2.4 (de laatste MIT-versie) met het ingebedde lettertype Liberation Sans (10.6) |
| Excel | `DocumentFormat.OpenXml` 3.5.1 (10.7) |
| Opgemaakte tekst | Quill 2.0.3, meegeleverd in `wwwroot/lib/quill`; de server schoont op met HtmlSanitizer (7.5) |
| Logging | De standaardlogging van ASP.NET Core; vaste meldingen in het Windows-logboek (14.6) |
| Tests | xUnit, `WebApplicationFactory` en Playwright met Microsoft Edge (15) |

**Eén proces.** De capaciteitscontrole gebruikt een `SemaphoreSlim` in het geheugen (4.5), en een paar tellers en geheugens (limieten, inactiviteit van SSO-rechten, het geheugen van TOPdesk, de meldingen) staan ook in het geheugen. Dat is alleen correct met één draaiend proces. Meer processen vragen een ander ontwerp.

### 2.2 Projecten en mappen

| Map | Inhoud |
|---|---|
| `src/DeskSlot.Core` | Domeinmodel en regels zonder database: slotlogica, capaciteit, validatie, toegangsregels, de opbouw van mails en rapporten, de auditteksten, de regels van back-up, opschonen, TOPdesk en campagnes, en de interfaces van de koppelingen |
| `src/DeskSlot.Data` | EF Core met de migraties, alle opslag en de diensten die de database gebruiken (`BookingService` in delen per onderwerp), de werkers, de EWS-koppeling (`Ews`), de TOPdesk-koppeling (`Topdesk`), de PDF's (`Reports`) en `FastConnect` (`Net`) |
| `src/DeskSlot.Web` | De API, de middleware (beveiliging, sessies, limieten, pagina's), `web.config` en de schermen in `wwwroot` |
| `tests/DeskSlot.Tests` | Unit- en integratietests, met geanonimiseerde voorbeeldantwoorden in `Samples/Ews` en `Samples/Topdesk` |
| `tests/DeskSlot.WebTests` | De hele app in het geheugen met een tijdelijke database |
| `tests/DeskSlot.UiTests` | Schermtests met Edge en een nagebootste server |
| `tools/Deploy` | Publicatie- en uitrolscript (14.2) |
| `tools/Adfs` | Script voor de ADFS-beheerder (5.3) |
| `tools/Release` | Releasescript (14.3) |
| `tools/MakePdf` | De PDF's van de documenten en het gegenereerde gegevensoverzicht (alleen ontwikkeling) |
| `tools/Screenshots` | Schermafbeeldingen, video's en de site met voorbeeldgegevens (alleen ontwikkeling, 15) |
| `site/` | De bron van de site van DeskSlot; de media staan niet in Git |

`tools/MakePdf` en `tools/Screenshots` staan niet in `DeskSlot.slnx`: ze horen niet bij de app of de server.

### 2.3 De verzoekpijplijn

De volgorde in `Program.cs`, van buiten naar binnen:

1. `SecurityHeaders`: de beveiligingskoppen en de CSP op elk antwoord; buiten Development daarna `UseHsts` (13.1).
2. `CsrfProtection`: de controle op elk wijzigend verzoek naar `/api` (13.2).
3. `RequestSizeLimit`: hooguit 2 MB voor elk verzoek (13.3); daarna `LoginRequestLimit`: hooguit 4 KB voor inloggen en wachtwoord wijzigen (5.2).
4. `UserSession`: de SSO-sessie, de rechten van SSO-gebruikers en de doorverwijzing bij *Automatisch* aanmelden (5.4, 5.5); vóór de statische bestanden en de rate limiter.
5. `VersionedPages`: de HTML-pagina's met versies achter de eigen scripts en stijlen (13.1).
6. `UseDefaultFiles` en `UseStaticFiles` (met `SecurityHeaders.PrepareStaticFile`).
7. `RateLimits.SsoLoginLimiter`: de limiet op `/sso/login` en `/signin-oidc` (13.3).
8. `UseAuthentication`, met de OpenID Connect-terugkeer op `/signin-oidc`.
9. `UseRateLimiter` (na het aanmelden, zodat een limiet per beheerder de naam kent) en `UseAuthorization`.
10. De eindpunten: openbaar (`MapPublic`), de groep `/api` (gebruikers, met het plafond per adres en de limiet per gebruiker), `/api/desk` (policy `Desk`) en `/api/admin` (policy `Admin`).

Er is geen eindpunt voor `/admin`; `UseDefaultFiles` en `UseStaticFiles` geven `/admin/` (een eigen eindpunt gaf een redirectlus).

### 2.4 De schermen

**Gebruikerspagina** (`index.html`, `js/app.js`): één pagina met de stappen keuzescherm, tegels, kalender, tijden, samenvatting en bevestiging; de banner van de mededeling (`js/notice.js`) staat boven de kopbalk. Teksten in objecten als `CAL_TXT`, `SLOT_TXT`, `HOLD_TXT`, `TILE_TXT`, `MINE_TXT` en `ERR`.

**Beheer** (`admin/index.html`, `js/admin.js`):

- **Kader:** links een menu in vier groepen (`navHtml`, `menuGroups`: *Dagelijks werk*, *Inrichting*, *Koppelingen*, *Beheer*), vanaf 900 pixels vast in beeld (`position: sticky`), daaronder achter de knop **Menu**. Een baliemedewerker ziet alleen Afspraken en Rapporten. Na het inloggen opent Afspraken. In de kopbalk **Wachtwoord wijzigen** (alleen bij een lokale sessie) en **Uitloggen**.
- **Tabbladen binnen een pagina** (`PAGE_TABS`, `tabsHtml`, `panelHtml`, `showSub`; `role="tab"`, pijltjestoetsen, Home en End): alle tabbladen staan in de pagina en worden alleen verborgen, zodat `act()` alle velden uitleest en invoer blijft staan. Een Opslaan per tabblad (`saveSso(tab)`, `saveCalendar(tab)`): de velden van dat tabblad, voor de rest de laatst geladen waarden, zodat de API een geheel blijft.
- **Werkbalk en detailpaneel:** een werkbalk (`toolbarHtml`, `role="toolbar"`, één tabstop) boven de lijsten van Afspraken, Diensten, Overzicht en export en Gegevensoverzicht; knoppen voor één regel blijven in de regel. Een detailpaneel naast de lijst vanaf 1200 pixels (Diensten: `.svc-split`, lijst ongeveer 600 pixels en het paneel de rest tot 1100; Gebruikers: paneel `clamp(560px, 45%, 760px)`), daaronder in plaats van de lijst. Met het paneel open verbergen kolommen met `col-opt` zich (een compacte lijst).
- **Meldingen:** elke melding na een actie gaat via `msgHtml(err, ok, id, errCls)`: een weigering met `role="alert"` en de focus, een succes met `role="status"`, direct onder de rij van de knop die is gebruikt (`originOf`, `placeMessage`, `ORIGIN_ALIAS`); zonder zichtbare knop bovenaan. Velden die het scherm zelf controleert, krijgen `aria-invalid`.
- **Vragen:** geen `confirm`, `alert` of `prompt` (`BrowserDialogTests`). Elke vraag gaat via `Dialog.ask` in `js/dialog.js` (beheer en gebruikerspagina): een `dialog`-element met `showModal()`, `role="alertdialog"`, de eerste focus op de veilige knop, Tab rond binnen de dialoog, Escape = de veilige knop, en een invoerveld met `expected` (getypte naam) of `check`. In `admin.js` via `askConfirm({ title, text, list, after, ok, danger, save })`; met `save` is **Niet opslaan** de opvallende knop. Titels en knoppen in `DLG_TXT`.
- **Velden:** velden naast elkaar in een `div class="grid"` met `field(label, id, html)`; de onderranden op één lijn (`align-items: end`). Elk tijdveld is `timeField(...)` (twee keuzelijsten in 24 uur), nooit een `input` van het type `time` (`TimeFieldTests`).

**Iconen:** de vaste bibliotheek staat in `IconLibrary.cs` (controle op de server) en `js/icons.js` (de tekeningen, 64×64, lijndikte 3), met dezelfde 26 sleutels; `IconLibraryTests` vergelijkt de lijsten. Een dienst heeft één sleutel of een combinatie `eerste&tweede`; `Icons.svg` tekent beide, `Icons.layout` plaatst bij een combinatie het eerste icoon linksboven, het tweede rechtsonder en een & in de vrije hoek. Een ongeldige waarde toont `general`.

**Kleuren** staan alleen in `wwwroot/css/tokens.css`, licht en donker (`ColourTokenTests`). Elk paar van een tekst- of randkleur en zijn achtergrond dat de app gebruikt, voldoet aan WCAG 2.1 (4,5:1 voor gewone tekst, 3:1 voor grote tekst en voor de randen van bedieningselementen), licht en donker, met de lijst van paren en waar ze gebruikt worden in `TokenContrastTests`. Een veld heeft een donkerdere onderrand (`--ctlbd`), zodat het zonder kleur alleen te herkennen is. Geen inline stijlen (`InlineStyleTests`); de opmaak staat als klassen in `site.css`.

### 2.5 Koppelingen achter interfaces

| Interface (Core) | Doel | In de app | In de tests |
|---|---|---|---|
| `IUserProvider` | De aangemelde gebruiker van de gebruikerspagina (`UserInfo`: sleutel, naam, e-mail, organisatie, bron, gebruikersnaam en kenmerken) | `AppUserProvider`: eerst SSO, dan in Development de testgebruiker | Testgebruikers |
| `ICalendarService` | Afspraken in de agenda van de balie | `EwsCalendarService` (`NotConfiguredCalendarService` bestaat als terugval, maar is niet geregistreerd) | `FakeCalendarService`, `FakeExchange` |
| `IMailService` | Losse e-mail | `EwsMailService` | Nagebootste mailservice, `FakeExchange` |
| `IAddressDirectory` | Het actuele e-mailadres opzoeken | `EwsAddressDirectory` | Nagebootste adreslijst |
| `IAssetDirectory` | Middelen van een gebruiker in TOPdesk | `TopdeskClient` (in Development zonder echte TOPdesk `DevTopdesk`) | Voorbeeldantwoorden |
| `IAssetPopulation` | Alle personen en middelen voor een campagne | `TopdeskClient` | `DevTopdesk.Population` |
| `IUserAttributeSource` | Kenmerken voor de toegangsregels | `ProfileAttributeSource` | |
| `IAppUrlProvider` | Het webadres van de app | `PortalSettings` | `StaticAppUrl` |
| `IMailFrameProvider` | Organisatienaam en kleuren van de mails | `MailFrameProvider` | |
| `IOperationalEventLog` | Het Windows-logboek | `WindowsEventLog` | `FakeEventLog` |

Core bevat geen EWS- of TOPdesk-types. `ExternalId` en `ExternalVersion` zijn ondoorzichtige tekst, zodat een andere agendakoppeling (Microsoft Graph voor Exchange Online) later dezelfde interface kan gebruiken (16).

**Netwerkcode** staat op weinig plekken, en `DependencyGuardTests` legt ze vast: `EwsClient` (alle EWS-verkeer), `CalendarConnectionTest` en `NetworkProbes` (de stappen van de agendatest), `OidcConnectionTest` (de SSO-test), `TopdeskClient` (alle TOPdesk-verkeer) en `FastConnect`. **`FastConnect`** (`DeskSlot.Data/Net`) verbindt met de adressen van een host om beurten, IPv6 en IPv4, met 250 ms voorsprong per poging en hooguit 5 seconden per poging (een vereenvoudigde RFC 8305). Reden: .NET 10 probeert de adressen van een host na elkaar; op een machine met een IPv6-adres zonder werkende route wacht elke IPv6-poging ongeveer 21 seconden. TOPdesk en de TLS-stap van de verbindingstests gebruiken het; EWS en SSO nog niet (16).

### 2.6 Tijd, tijdzone en notaties

- De database bewaart tijdstippen in UTC (kolommen met `Utc` in de naam); `DateOnly` en `TimeOnly` als tekst (`yyyy-MM-dd`, `HH:mm:ss`).
- Berekeningen en weergave gebruiken de tijdzone van de app (pagina Instellingen; bij de eerste start die van de server, `TimeZoneHelper.ServerZoneId`). Een tijd die door de zomertijd niet bestaat, schuift naar na de sprong; een dubbele telt één keer (`BackupSchedule.MomentUtc`, ook gebruikt door de herinneringen, de opschoontaak en het dagrapport).
- Tijden staan overal in 24 uur (`HH:mm`). Datums en tijden op de schermen van het beheer gaan via `LocalTime.Format` (`jjjj-mm-dd uu:mm`, zonder "UTC"); in rapporten en mails via `ReportTexts` (de dag en de datum voluit, gevolgd door "om" en de tijd, `ReportTexts.DateAndTime`). Technische logregels en `/dev/claims` noemen UTC.
- De klok komt uit `TimeProvider`, zodat de tests een vaste of nagebootste klok kunnen gebruiken.
- Enkelvoud en meervoud gaan via één hulpfunctie per kant (`Plural.Pick` op de server, `plural()` in de scripts), altijd met twee hele zinnen.

---

## 3. Datamodel

### 3.1 Database en migraties

- **Pad** (`DatabaseLocation`): in Development `src/DeskSlot.Web/data/app.db`; daarbuiten `<programmamap>\data\app.db`, ongeacht de werkmap; een absoluut pad in `ConnectionStrings:Default` (bijvoorbeeld in `appsettings.Production.json`) wint. De app en de commando's tonen bij het starten altijd het volledige pad. Een ontbrekende instelling is nooit een reden om niet te starten.
- **Migraties** (`src/DeskSlot.Data/Migrations`): `DatabaseMigrator` voert openstaande migraties bij elke start uit, ook bij de commando's. Bestaat de database al en zijn er openstaande migraties, dan eerst een kopie met `VACUUM INTO` naar `backup\app-before-migration-yyyyMMdd-HHmmss.db`; lukt die niet, dan start de app niet. Een database met tabellen maar zonder `__EFMigrationsHistory` (uit een ontwikkelversie van vóór de migraties) wordt geweigerd en niet gewijzigd. De test `The_model_has_no_changes_without_a_migration` faalt als het model verandert zonder migratie.
- **WAL:** bij elke start zet `DatabaseMigrator.EnsureWalMode` een bestaande database die niet in WAL staat (na het terugzetten van een kopie) terug op WAL, met een eigen verbinding zonder pool en vóór de migraties; mislukt dat, dan start de app met een waarschuwing.
- **Providerneutraal:** alle toegang gaat via EF Core. Providerspecifieke code (SQLite-foutcodes, `VACUUM INTO`, het bestandspad, `sqlite_master`, de schrijfcontrole van `/health`) staat alleen in `DatabaseMigrator`, `DatabaseLocation`, `AppDbContext`, `SqliteDatabaseBackup` en `HealthProbe`. SQL Server wordt niet ondersteund (16).
- **Opstartcontrole:** vóór de migraties en de sleutels controleert de app of hij kan schrijven in `data`, `backup` en `keys` (`DataFolders`, `WriteCheck`: een tijdelijk bestand maken en weghalen). Lukt dat niet, dan stopt hij met afsluitcode 1 en een Nederlandse melding met de map, het echte account (`WindowsIdentity`) en de oplossing (`StartupText`). Onder IIS komt die melding in het logboek *Toepassing* als gebeurtenis 1035 van de ASP.NET Core Module; de browser toont HTTP 500.30.

### 3.2 Tabellen

Het actuele schema staat in `AppDbContextModelSnapshot.cs`. Welke kolommen persoonsgegevens bevatten, waarvoor en hoe lang, staat in het gegevensoverzicht (`DataInventory`, 10.9); `DataInventoryTests` faalt als een tabel of kolom daar ontbreekt.

| Tabel | Doel | Sleutel en bijzonderheden |
|---|---|---|
| `Services` | Diensten: naam, ondertitel, icoon, omschrijving, instructies (opgeschoonde HTML), tekst van de afspraak, duur (`SlotMinutes`), zichtbaar van en tot, wijzigtermijn, herinnering in dagen, actief, volgorde, `ShowWithoutAccess`, `ShowWhenCombined` | Id. Naam plus ondertitel is uniek in de app, niet in de database (4.1) |
| `ServiceAssetTypes` | De Soorten (TOPdesk-sjablonen) van een dienst met *vanaf* en *tot en met* | Id; cascade naar de dienst (8.3) |
| `ServiceAccessRules`, `ServiceAccessConditions` | Toegangsregels en hun voorwaarden; `Values` als JSON-lijst via een waardeconversie | Id; cascade naar dienst en regel (6.1) |
| `PersonalAccess` | Persoonlijke uitzonderingen | Id; uniek op (`ServiceId`, `PersonKey`) (6.2) |
| `Reservations` | Afspraken: gebruikerssleutel `Sam`, naam, e-mail, organisatie, dienst, begin, einde, `Status`, `CancelledBy`, `TokenHash`, `Assets`, aangemaakt, gewijzigd | Id (GUID); uniek op `TokenHash`; gefilterde unieke index `UX_Reservations_ActivePerService` op (`Sam`, `ServiceId`) voor `Status` = 0 (4.5) |
| `Holds` | Vastgehouden tijden, met `ReplaceReservationId` bij verzetten | Id; geen foreign key naar de dienst |
| `CapacityOverrides` (`CapacityOverride`) | Een afwijkend aantal plekken per datum of weekdag, hele dag of dagdeel, met reden | Id (4.3) |
| `Settings` | Instellingen als JSON per sleutel (3.3) | `Key` |
| `LocalUsers` (`LocalUser`) | Lokale accounts: gebruikersnaam, rol, wachtwoordhash, actief, verplichte wijziging, foutteller, blokkade, laatste aanmelding, `SecurityStamp`, `TotpSecret` (ongebruikt) | Id; uniek op `Username` (5.2) |
| `Users`, `UserIdentities` | Gebruikers via SSO met hun externe identiteiten | Id (GUID als tekst); uniek op (`Provider`, `Value`), binair vergeleken (5.4) |
| `People` | Het laatst bekende e-mailadres per gebruikerssleutel en wanneer de adreslijst antwoordde | `Sam` (7.4) |
| `AuditLog` | De auditlog: tijdstip, `Who`, `Action` (een sleutel), `Details` (JSON) | Id; index op `WhenUtc` (10.8) |
| `CalendarSync` | De wachtrij van de agenda, één rij per afspraak | `ReservationId`, cascade; `DesiredVersion` is een concurrency-token (7.3) |
| `Reminders`, `Invitations`, `DeskCancellations` | De verzendstatus van herinneringen, uitnodigingen na niet verschijnen en de mail bij annuleren door de balie, met de reden | `ReservationId` (hooguit één per afspraak), cascade (7.7, 10.2, 10.3) |
| `DayReports` | De verzendstatus van het dagrapport per datum | `ReportDate` (10.5) |
| `Campaigns`, `CampaignServices` | Uitnodigingscampagnes en hun diensten | Id; cascade naar de campagne en de dienst (9) |
| `CampaignPeople` | De deelnemers van een campagne | Id; uniek op (campagne, TOPdesk-id); cascade naar de campagne (9.2) |
| `CampaignMails` | Elke mail van een campagne | Id; uniek op (deelnemer, soort, nummer); cascade naar de deelnemer (9.2) |
| `__EFMigrationsHistory`, `__EFMigrationsLock` | Van EF Core | |

Openingstijden, pauzes en gesloten dagen zijn geen eigen tabellen: ze staan in `Settings` (`scheduling`) en `CapacityOverrides`.

### 3.3 Instellingen in `Settings`

Elke sleutel is een JSON-object, altijd vers gelezen, met direct effect. Een veld dat in een oudere opgeslagen waarde ontbreekt, krijgt zijn standaard, dus een nieuw veld vraagt geen migratie.

| Sleutel | Klasse | Inhoud | Waar |
|---|---|---|---|
| `scheduling` | `SchedulingOptions` | Tijdzone, opening (09:00) en sluiting (16:30), pauzes, marge (5), plekken (5), minimaal dagen vooruit (1), voorbereidingstijd (0), stap voor begintijden (15), maximaal weken vooruit (9), vasthoudtijd (10), gesloten dagen | Regels en capaciteit (4) |
| `portal` | `PortalOptions` | Lokale login aan, IP-ranges (`0.0.0.0`), organisatienaam, webadres van de app | Instellingen › Algemeen (5.2, 12.3) |
| `startPage` | `StartPageSettings` | Titel, ondertitel, toelichting en 10 vorige versies | Startpagina (12.2) |
| `announcement` | `AnnouncementOptions` | De mededeling | Startpagina › Mededeling (12.2) |
| `access` | `AccessSettings` | Toegestane organisaties en het scheidingsteken van afdelingen (`/`) | Gebruikers › Toegang (5.5, 6.1) |
| `sso`, `ssoSecret`, `ssoTest` | `SsoPortalOptions` | SSO-instellingen, het versleutelde clientgeheim, de laatste geslaagde verbindingstest | SSO (5.6) |
| `calendar` | `CalendarOptions` | De agendakoppeling en de standaardtekst van de afspraak | Agenda en e-mail › Verbinding, Afspraaktekst (7.2, 7.5) |
| `reminders` | `ReminderOptions` | Herinneringen, tijdstip (09:00), mails per minuut (30), voorvoegsel, tekst | Agenda en e-mail › Herinneringen, Verbinding (7.7, 7.6) |
| `invitation` | `InvitationOptions` | De tekst van *Opnieuw uitnodigen* | Agenda en e-mail › Opnieuw uitnodigen (10.2) |
| `cancellation` | `CancellationOptions` | Mail bij annuleren door de balie (aan) en de tekst | Agenda en e-mail › Annuleren door de balie (10.3) |
| `dayReport` | `DayReportMailOptions` | Het dagrapport per e-mail (uit, 16:00, de volgende werkdag) | Agenda en e-mail › Dagrapport (10.5) |
| `alerts` | `AlertOptions` | Meldingen per e-mail (uit), ontvangers, soorten die uit staan | Agenda en e-mail › Meldingen (14.7) |
| `topdesk`, `topdeskSecret`, `topdeskTest` | `TopdeskOptions` | Adres en loginnaam, het versleutelde wachtwoord, de laatste geslaagde test | TOPdesk › Verbinding (8.1) |
| `topdeskFilter` | `TopdeskFilterOptions` | Het filter op de tegels (uit), de link, het datumveld (`purchase-date`), de terugval op het jaar (aan), de velden voor organisatie en afdeling | TOPdesk › Filter (8.3) |
| `backup`, `backupStatus` | `BackupOptions` | De dagelijkse back-up en de uitkomst | Instellingen › Back-up (11.4) |
| `retention`, `retentionStatus` | `RetentionOptions` | De opschoontaak en de uitkomst | Instellingen › Bewaartermijn (11.3) |
| `logo` | `LogoSettings` | Het logo in de PDF's (base64) | Instellingen › Logo (10.6) |

Een beschadigde waarde geeft nooit een fout op elke pagina: de lezer valt terug op de standaard (de mededeling: geen banner).

### 3.4 Statussen

| Waar | Waarden |
|---|---|
| `Reservations.Status` | 0 Geboekt (`Booked`), 1 Verschenen (`Attended`), 2 Niet verschenen (`NoShow`), 3 Geannuleerd (`Cancelled`), 4 Niet geregistreerd (`Unregistered`: verstreken zonder registratie) |
| `Reservations.CancelledBy` | 0 geen, 1 gebruiker, 2 balie, 3 verzet (de oude afspraak van een verzetting); alleen bij Geannuleerd |
| `CalendarSync.State` | `Pending`, `Synced`, `Failed`, `NotNeeded` |
| `Reminders`, `Invitations`, `DeskCancellations`, `DayReports`, `CampaignMails` (`ReminderState`) | `Pending` (wacht), `Sent` (verstuurd), `Failed` (mislukt), `Skipped` (overgeslagen of niet verstuurd) |
| `Campaigns.Status` | `Concept`, `Running`, `Paused`, `Ended` |
| `CampaignPeople.State` (`CampaignPersonState`) | `Waiting` (wacht op de uitnodiging), `Invited`, `Booked`, `BookedLate` (geboekt na de uiterste datum), `Dropped` (afgevallen), `Failed` (mislukt) |
| `LocalUsers.Role`, `Users.Role` | `Admin`, `Desk`; bij `Users` ook `User` |

---

## 4. Diensten, begintijden en capaciteit

### 4.1 Diensten

- **Opslaan** (`ServiceCatalog.SaveAsync`, controle in `ServiceValidator`, teksten in `ServiceTexts` en `SVC_TXT`): naam plus ondertitel is uniek, zonder verschil in hoofdletters en overtollige spaties, alleen gecontroleerd als naam of ondertitel verandert; een dienst is geen dubbel van zichzelf. De duur (`SlotMinutes`) is 5 tot en met 240 minuten (`ServiceTexts.MinSlotMinutes` en `MaxSlotMinutes`; het veld *Sloturatie (min.)* in `admin.js` heeft dezelfde grenzen, een test houdt ze gelijk). Een dubbel geeft 400 `DuplicateName`, of `DuplicateNameInactive` als alleen een niet-actieve dienst dezelfde naam heeft. Weergave achter elkaar altijd via `ServiceNaming.Label` (server) of `svcLabel` (`app.js`): "naam (ondertitel)", zonder haakjes bij een lege ondertitel.
- **Instructies en tekst van de afspraak** zijn opgemaakte tekst, opgeschoond bij opslaan (`ServiceMapper.Parse`) en tonen (`RichText.Clean`), met grenzen in `RichTextLimits`: instructies 1000 zichtbare tekens en 10.000 tekens HTML, de tekst van de afspraak 2000 en 20.000. De omschrijving is alleen voor beheerders.
- **Niet actief maken en terugzetten** met het veld `active`; de telling van toekomstige afspraken staat op één plek, `FutureReservations` (Core: Geboekt en einde na nu).
- **Kopiëren:** `GET /api/admin/services/{id}/copy` geeft een vooringevuld formulier (id 0, niet actief, zichtbaar van en tot leeg, een unieke naam met "(kopie)") en slaat niets op; opslaan met `copiedFromId` geeft de auditregel "dienst aangemaakt als kopie". Een kopie neemt de toegangsregels, `ShowWithoutAccess`, de Soorten en `ShowWhenCombined` over, niet de persoonlijke uitzonderingen en nooit afspraken.
- **Verwijderen** (`ServiceDeleteApi`, regel in `ServiceDeletion` in Core): alleen een dienst die niet actief is. `ServiceDeletion.Check` weigert, in deze volgorde: actief, toekomstige afspraken (`FutureReservations`), de dienst zit in een campagne die *Loopt* of *Gepauzeerd* is (`Campaign`), of een werker heeft nu een rij van `CalendarSync`, `Reminders`, `Invitations` of `DeskCancellations` van een afspraak van de dienst geclaimd (`Busy`: `LockedUntilUtc` na nu, `ServiceDeletion.IsBusy`). Een rij die alleen wacht, houdt niets tegen. `POST /api/admin/services/{id}/delete/check` geeft de aantallen per soort en de reden en verandert niets; `POST …/delete` met `{ name }` controleert de getypte naam tegen `ServiceNaming.Label` (hoofdlettergevoelig na trimmen; anders 400 `NameMismatch`). Weigeringen: 404 voor een onbekende dienst, 409 `ServiceDeleteRefused` met de reden en het aantal. **De transactie** (`BookingService.DeleteServiceAsync`, onder het boekslot): eerst een update zonder inhoud op de dienst (dat neemt het schrijfslot van SQLite), dan dezelfde controles opnieuw (`ReadDeleteAsync`), dan met `ExecuteDelete` de rijen van `Invitations`, `Reminders`, `CalendarSync` en `DeskCancellations` van de afspraken, de holds, de toegangsregels en voorwaarden, de persoonlijke uitzonderingen, de Soorten, de koppeling met campagnes, de afspraken en de dienst; dan één auditregel met de naam en aantallen. Alles gaat expliciet, ook waar de database zou cascaderen. De items in de Exchange-agenda en de oude auditregels blijven staan. De deelnemers van een beëindigde campagne houden hun `ServiceId` en tonen "(verwijderde dienst)" (`CampaignFollowUpTexts.DeletedService`). Op het scherm de dialoog van de app met de getypte naam (`svcDeleteOpen`).
- **API** (alleen beheerders): `GET /api/admin/services`, `POST /api/admin/services`, `PUT /api/admin/services/{id}`, `POST /api/admin/services/order`, de kopie en het verwijderen hierboven, en de persoonlijke uitzonderingen (6.2). De toegangsregels (`access`), `showWithoutAccess`, `assetTypes` en `showWhenCombined` gaan mee met de dienst; null = ongewijzigd.

### 4.2 Begintijden

**Eén plek:** `SlotGenerator.Generate`. De begintijden zijn openingstijd + n × de **stap voor begintijden** (`SchedulingOptions.StartStepMinutes`: 5, 10, 15, 20 of 30; standaard 15; een opgeslagen waarde buiten de keuzes telt als 15, `SlotGenerator.StartStep`), voor alle diensten gelijk; het raster begint na een pauze niet opnieuw. Een kandidaat telt als de afspraak zelf, [begin, begin + duur), binnen de openingstijden valt (`WithinOpening`), geen pauze raakt (`TouchesBreak`) en begin en einde als lokale tijd bestaan. Daarna gelden de voorbereidingstijd (`StartsInTime`, 4.4) en de capaciteit (`Fits`, 4.3). De afspraak duurt exact `SlotMinutes`; de marge hoort niet bij de stap en telt alleen in de bezetting.

- Een begin dat niet op de stap ligt, geeft bij vasthouden en boeken `SlotNotAvailable` (`CheckSlotAsync`). Een bestaande afspraak op een oude tijd blijft geldig en is geen conflict.
- `RulesValidator` weigert een andere stap; de auditregel noemt "stap voor begintijden (min.): oud → nieuw".
- Een nieuwe plek die begintijden nodig heeft, gebruikt `SlotGenerator.Generate`, nooit een eigen raster.

### 4.3 Capaciteit

**Het drukste moment telt**: één regel in Core, `Availability.Peak` (en `HasCapacity`). Een tijd past als op elk moment van [begin, einde + marge) het aantal bezette intervallen dat dat moment bevat, plus de nieuwe, niet meer is dan het aantal plekken op dat moment. Een bezet interval is [begin, einde + marge) van een afspraak met status Geboekt of Verschenen, of van een hold die nog niet is verlopen (`LoadOccupiedAsync`); de grenzen zijn halfopen. De berekening is een sweep over de begin- en eindpunten en de wisselmomenten (eerst de eindes, dan de begins), geen stap per minuut.

- **Plekken per moment:** `CapacityRules.PlacesAt` (in de tijdzone van de app) voor elk moment van de afspraak zelf, [begin, einde); in de marge geldt het aantal van het laatste moment van de afspraak. `CapacityRules.ChangesOn` geeft de momenten waarop de plekken die dag veranderen. Standaard 5 plekken (1 tot en met 50), alle diensten samen.
- **Afwijkingen** (`CapacityOverrides`): per datum of per weekdag (met optioneel *geldig van* en *tot*), hele dag of dagdeel (einde exclusief), 0 tot en met 50 plekken (0 = dicht), met een reden. Een datum wint van een weekdag, daarna het laagste aantal (`CapacityRules.Winner`).
- **Gebruikt door** `BookingService.Fits` voor de dagen (`AvailableDaysAsync`), de tijden (`GetAvailableSlotsAsync`) en vasthouden en boeken (`CheckSlotAsync`, ook verzetten).
- **Verlagen:** bestaande afspraken blijven staan. `POST /api/admin/rules/check` geeft vóór het opslaan de overboekte momenten (`BookingService.GetOverbookedAsync`: elke toekomstige afspraak getoetst tegen de andere, één keer per drukste moment, met het aantal en de plekken van dat moment) en de afspraken op dagen die nieuw gesloten worden (`closedDays`, `GetBookingsOnNewlyClosedDaysAsync` met `ClosedDays.NewlyClosed`). Het scherm vraagt eerst de bevestiging voor de gesloten dagen en daarna die voor de overboekte momenten. Er verandert niets aan de afspraken, de agenda of de herinneringen. `GET /api/admin/overbooked` geeft de overboekte momenten zonder wijziging (`OverbookedMoment`). De regels worden opgeslagen met `PUT /api/admin/rules` (`SchedulingSettings.SaveAsync`, controle in `RulesValidator`); de auditregel "regels gewijzigd" noemt alleen de gewijzigde velden als oud → nieuw (`SchedulingAudit`), de afwijkingen als telling. Teksten in `ClosedDayTexts` en `BookingWindowTexts`. Het rapport Conflicten krijgt de begintijden van de afspraken in een overboekt moment uit `GetOverbookedStartsAsync` (dezelfde berekening).
- Een nieuwe plek die capaciteit toetst, gebruikt `Availability.Peak`, nooit een eigen telling.

### 4.4 Boekingsvenster, voorbereidingstijd en de eerste maand

- **Venster** (`BookingWindow`): van vandaag + *Minimaal dagen vooruit* (0 tot en met 14, standaard 1) tot vandaag + *Maximaal weken vooruit* × 7 (1 tot en met 26, standaard 9), beide dagen meegeteld; `Days` = weken × 7 − dagen + 1 kalenderdagen. `RulesValidator` weigert 0 of minder dagen; bij 1 tot en met 6 dagen (`ShortWarningDays` = 7) antwoordt `PUT /api/admin/rules` met 409 `ConfirmShortWindow` en de eerste en laatste dag, en slaat pas op met `confirmShortWindow: true`. `GET /api/admin/rules` geeft `windowWarning` bij een opgeslagen leeg venster. `SlotGenerator.IsBookableDay` gebruikt het venster en de gesloten dagen.
- **Begonnen tijden en de voorbereidingstijd**: `SlotGenerator.StartsInTime(slot, nu, LeadTimeMinutes)`: een tijd kan alleen worden aangeboden en vastgehouden als hij **later** begint dan nu plus de voorbereidingstijd (0 tot en met 240 minuten, standaard 0). `CheckSlotAsync` weigert met 400 `SlotTooSoon`: bij vasthouden met de ingestelde voorbereidingstijd (ook de nieuwe tijd bij verzetten), bij boeken met 0, omdat een gegeven hold geldig blijft tot hij verloopt. Annuleren en de aanwezigheid kennen de voorbereidingstijd niet.
- **Eerste maand**: `GET /api/availability` zonder `year` en `month` kiest de maand van de eerste dag met een vrije tijd in het hele venster (`GetFirstAvailableDayAsync`), of de huidige maand met `noFreeDays`. Alleen `year` of alleen `month` geeft 400. De dagen per maand en het opzoeken gebruiken één methode, `AvailableDaysAsync`, met één query voor de bezetting van het venster. Met `noFreeDays` gaat "‹" in de kalender terug tot de maand die de server bij het openen gaf.

### 4.5 Vasthouden, boeken, verzetten en annuleren

**Boekbaar** (`BookingService.IsBookableAsync`): de dienst is open (`IsOpen`: actief en vandaag binnen *zichtbaar van* en *tot*) **en** de gebruiker heeft toegang (6). Dat geldt voor de tegels, `availability`, `slots`, `hold` en `book`, ook bij verzetten; annuleren vraagt het niet. Een dienst die niet open is: `hold` en `book` geven 400 `ServiceNotFound`, `availability` en `slots` lege lijsten. Zonder toegang alle vier 403 met `NoAccess`, `AccessIncomplete` of `AccessUnavailable`. De toegang wordt vóór het boekslot gecontroleerd en bij `book` opnieuw.

**Volgorde:**

1. `POST /api/hold`: controleren en een hold maken (standaard 10 minuten, `HoldMinutes`). Een gebruiker heeft hooguit één hold: een nieuwe verwijdert de oudere (`CreateHoldAsync`). Het antwoord geeft `holdId`, `expiresUtc` en `nowUtc`; het scherm telt af met het verschil tussen de klok van de server en die van de browser (`HOLD_TXT`, `startHoldTimer`; een melding bij één minuut, bij nul **Ja, boeken** uitgeschakeld en **Opnieuw een tijd kiezen**). De server beslist.
2. De samenvatting.
3. `POST /api/book`: de hold van deze gebruiker bestaat nog en is niet verlopen (anders `HoldNotFound` of `HoldExpired`), de tijd past (zonder de eigen hold), en de gebruiker heeft voor deze dienst nog geen actieve afspraak (`AlreadyBooked`). Dan de afspraak, in dezelfde transactie een rij in `CalendarSync` (7.3), de middelen bij de afspraak (8.5) en de koppeling met een campagne (9.2).

**Bewaking:** alle schrijfacties van `BookingService` (vasthouden, boeken, annuleren, de aanwezigheid, annuleren door de balie, een dienst verwijderen) lopen door één `SemaphoreSlim`; elke actie is één transactie. Netwerkaanroepen gebeuren nooit binnen dat slot.

**Eén actieve afspraak per gebruiker per dienst:** alleen een afspraak met status Geboekt die nog niet is afgelopen (`EndUtc` na nu) telt als actief. Vangnet in de database: de gefilterde unieke index `UX_Reservations_ActivePerService` op (`Sam`, `ServiceId`) voor `Status` = 0. Omdat een indexfilter niet naar de klok kan kijken, zet `BookAsync` vóór de controle op `AlreadyBooked` elke verstreken Geboekt-afspraak van die gebruiker en dienst op **Niet geregistreerd** (4), in dezelfde transactie, met één auditregel met alleen het aantal en de id's (`MarkEndedAsUnregisteredAsync`). Weigert de index toch een rij (een ander proces), dan krijgt de gebruiker dezelfde melding als bij `AlreadyBooked`.

**Verzetten** is een nieuwe boeking met `replaceReservationId` in de hold: in één expliciete transactie eerst de oude afspraak op Geannuleerd met `CancelledBy` = verzet, dan de nieuwe. De nieuwe neemt de afspraak in de agenda (`ExternalId`), de deelnemer van de afspraak en de middelen over. Een dienst die niet meer boekbaar is, kan alleen nog worden geannuleerd (`canReschedule` in `GET /api/my-reservations`, met een waarschuwing in de bevestiging).

**Annuleren** (`POST /api/reservations/{id}/cancel`): alleen een eigen afspraak, binnen de wijzigtermijn van de dienst (standaard 24 uur, `CanChange`); `CancelledBy` = gebruiker, de agenda krijgt de afzegging (7.3).

**Wie annuleerde**: `CancelledBy` wordt gezet in dezelfde transactie als de status, door `CancelAsync` (gebruiker), `CancelByDeskAsync` (balie) en `BookAsync` bij verzetten. Oudere rijen zonder waarde vult `BookingService.FillCancelledByAsync` bij elke start aan (alleen geannuleerde rijen zonder waarde; een rij in `DeskCancellations` = balie; een andere afspraak van dezelfde gebruiker en dienst met `CreatedUtc` gelijk aan de `ModifiedUtc` van de geannuleerde = verzet; de rest = gebruiker; één transactie, één logregel). Een rij die al was geanonimiseerd vóór de aanvulling, telt als gebruiker. Een nieuwe plek die een afspraak annuleert, zet `CancelledBy` in dezelfde transactie.

### 4.6 De API van de gebruikerspagina

| Eindpunt | Wat |
|---|---|
| `GET /api/me` | De aangemelde gebruiker |
| `GET /api/services` | De tegels: `tiles` (met per tegel `noAccess`, `assets`), `filtered`, `applied`, `showAllLink`, `all`, `nothingFits`; `?all=1` alleen met de link aan (8.3) |
| `GET /api/start-page` | De teksten van de startpagina (12.2) |
| `GET /api/availability` | De dagen van een maand met een vrije tijd, het venster en eventueel de eerste maand (4.4); met `replace` telt de eigen afspraak als vrij |
| `GET /api/slots` | De vrije tijden van een dag |
| `GET /api/my-reservations` | De lopende afspraken met `canChange`, `canReschedule` en `changeDeadlineHours` |
| `POST /api/hold`, `POST /api/book`, `POST /api/reservations/{id}/cancel` | Vasthouden, boeken (antwoord met `assets` voor "Neem mee"), annuleren |
| `GET /api/sign-in-options` | Het keuzescherm: `sso`, `ssoUrl`, `local`, `signedOut`, `signedOutNote`, `ssoSignedIn` |
| `GET /api/organization` | De organisatienaam voor de kopbalk (openbaar) |

**Directe link**: `/?service=<id>` (`BookingLink` in Core: alleen cijfers boven 0 binnen `int`). Na het aanmelden opent de kalender van die dienst als hij een tegel zonder `noAccess` is, met een lopende afspraak het afspraakscherm, anders de tegels (`openLink`). De link gaat mee door *Automatisch* (`UserSession`, `BookingLink.ReturnPath`), het keuzescherm (`withLinkReturn`) en in Development `/api/dev/login?…&service=<id>`. Zodra de pagina geladen is, haalt `stripLinkParameter` elke waarde van `service` uit de adresbalk. Geen token en geen campagne-id: de link volgt niemand en geeft geen rechten. Boven de kalender van een nieuwe afspraak staat `CAL_TXT.forService` (met de middelen) of `forServiceOnly`. In het paneel van een dienst staat de link met **Link kopiëren**. Een nieuwe plek die een link naar een dienst maakt of leest, gebruikt `BookingLink`.

**Tijden op de knoppen:** even brede knoppen in een raster onder de koppen *Ochtend* (begint vóór 12:00) en *Middag*, het uur uit het label van de server.

---

## 5. Aanmelden, sessies en rollen

### 5.1 Schema's, cookies en policies

| Schema | Cookie | Waarvoor | Eigenschappen |
|---|---|---|---|
| `AdminCookie` (standaard) | `sp_admin` | Lokale beheer- en baliesessie | `HttpOnly`, `SameSite=Strict`, buiten Development altijd `Secure`; 30 minuten met verlenging bij gebruik, hooguit 8 uur na het inloggen (`SessionLimit`) |
| `UserCookie` | `sp_user` | Sessie na SSO | `HttpOnly`, altijd `Secure`, `SameSite=Lax`, niet blijvend; bevat de interne id, het moment van aanmelden, een sessie-id en eventueel het versleutelde id_token (5.7) |
| `Oidc` | | De OpenID Connect-handler | Alleen geregistreerd als SSO aan staat (5.6) |
| `OidcCookie` | `sp_sso` | Alleen in Development: de claims voor `/dev/claims` | Hooguit 1 uur, niet verlengd |

- **Policies** (`AuthPolicies`, regels in `AdminAccess`): `Admin` (beheerder) en `Desk` (baliemedewerker of beheerder). De rolwaarden in de code zijn `Admin` en `Desk`; het scherm toont *Beheerder* en *Baliemedewerker*. De groep `/api/admin` vraagt `Admin`, `/api/desk` vraagt `Desk`; `GET /api/auth/me` en `POST /api/auth/password` vragen alleen een beheersessie. `EndpointAccessTests` controleert per eindpunt de keuze (13.4).
- **Gewone gebruikers** komen via `IUserProvider`: eerst een SSO-sessie, anders in Development een testgebruiker (`DevUserProvider`, cookie `dev_sam` via `/api/dev/login?sam=…`, naam volgens `TestUsers.NamePattern` `^[A-Za-z0-9._-]{1,20}$`; met SSO aan alleen met die cookie). Buiten Development bestaan `/api/dev/login` en de testgebruiker niet (webtest).
- **Sessie van het beheer** (`LocalAuth.ValidateSessionAsync`, bij elk verzoek): de leeftijd tegen `SessionLimit.MaxAge` (claim `login`), de IP-beperking, en voor een lokaal account de beveiligingsstempel (5.2). Een verworpen sessie wordt uitgelogd met 401 en de auditregel "beheersessie beëindigd" met de reden.

### 5.2 Lokale accounts

Lokale accounts zijn noodtoegang en eerste inrichting (hooguit 10). De logica staat in `LocalAccounts` (Data), cookie, IP-adres en sessie in `LocalAuth` (Web); teksten in `LoginTexts`, `LOGIN_TXT` en `PW_TXT`.

- **Wachtwoord:** PBKDF2 (`PasswordHasher`), minimaal 14 tekens (`PasswordHasher.CheckPolicy`), verplichte wijziging na een reset. `PasswordHasher.Verify` rekent alleen bij 600.000 tot en met 10.000.000 iteraties (alleen cijfers), een salt van 16 tot 64 en een hash van 32 tot 64 bytes en een opgeslagen tekst van hooguit 512 tekens; anders `false` zonder te rekenen.
- **Blokkade:** na 5 foute wachtwoorden 15 minuten. Een poging op een bestaand, actief account loopt in een slot per account in het proces (lezen, blokkade, wachtwoord, teller, opslaan), zodat gelijktijdige pogingen de blokkade niet missen. Een blokkade beëindigt een lopende sessie niet: iedereen die het inlogscherm bereikt, kan er een veroorzaken.
- **Eén melding** voor een onbekende gebruiker, een fout wachtwoord en een geblokkeerd account (foutcode `Invalid`), met dezelfde rekentijd (een controle tegen een vaste dummy-hash).
- **Auditregels:** pogingen bij een bestaand, actief account altijd ("poging x van 5", "account geblokkeerd"); pogingen zonder geldig account en weigeringen vóór de wachtwoordcontrole samen hooguit 20 regels per minuut (`AuditThrottle`), daarna "limiet loginregels bereikt" en later een samenvatting. De gebruikersnaam in een regel zonder stuurtekens en hooguit 64 tekens.
- **Grootte:** `POST /api/auth/login` en `POST /api/auth/password` hooguit 4 KB (`LoginRequestLimit`); groter: 413 `TooLarge`. Elk ander verzoek hooguit 2 MB (13.3).
- **Limieten:** per adres, per gebruikersnaam en adres, per gebruikersnaam en totaal (13.3), in deze volgorde: eerst de limiet per adres (op het eindpunt), dan de IP-beperking (een adres daarbuiten krijgt 403 en telt verder nergens mee), dan de drie andere in `RateLimits.LoginAccountLimiter`, en pas daarna de wachtwoordcontrole. Die drie worden eerst alleen bekeken en pas geteld als ze allemaal ruimte hebben, zodat een poging die één ervan weigert de andere niet opmaakt; de naam wordt genormaliseerd zoals `LocalAccounts` hem leest (getrimd, kleine letters, hooguit 64 tekens), ook voor onbekende namen. Per adres hooguit één auditregel per 15 minuten "te veel inlogpogingen", zonder de gebruikersnaam.
- **Beveiligingsstempel**: een willekeurige waarde van 128 bits per account (`SecurityStamp`), nieuw bij een wachtwoordwijziging en bij `--create-admin`. De sessie draagt hem als claim `stamp`; `LocalAccounts.CheckSessionAsync` vergelijkt bij elk verzoek stempel, rol en `Active` met de database (in constante tijd). Bij een verschil: uitgelogd met de auditregel. De browser die het wachtwoord wijzigt, krijgt een nieuwe cookie met dezelfde inlogtijd; de andere sessies vervallen.
- **Wachtwoord zelf wijzigen:** **Wachtwoord wijzigen** in de kopbalk (alleen bij een lokale sessie) opent de pagina `password` met hetzelfde formulier als na een reset (`pwFormHtml`); `POST /api/auth/password` met `old` en `new`. Een SSO-beheerder heeft geen wachtwoord (403).
- **Instellingen** (`PortalSettings`, `Settings`-sleutel `portal`, bij elke controle vers gelezen): lokale login aan of uit en de IP-ranges (5.5; `IpRange`). Lokale login uitzetten weigert de app (`PortalOptionsValidator.CheckLocalLoginOff`): de lokale beheerlogin blijft noodtoegang.
- **Commando's:** `--create-admin`, `--reset-ip-restriction`, `--set-ip-restriction` en `--show-ip-restriction` (12.4).

### 5.3 SSO met OpenID Connect

Eén generieke koppeling voor elke aanbieder (ADFS, Entra ID, Keycloak), zonder code of namen per aanbieder. Het inrichten bij ADFS staat in `docs/INSTRUCTIES-ADFS.md` en het script `tools/Adfs`.

- **Protocol:** authorization code flow met clientgeheim, PKCE (S256; uit te zetten voor een aanbieder die het weigert), een gewone terugkeer naar `https://<host>/signin-oidc`, de claims uit het id_token (geen userinfo), `SaveTokens = false`, `MapInboundClaims = false` en geen `ClaimActions`. Uitgever, doelgroep, geldigheid en handtekening worden gecontroleerd met het discovery-document; het discovery-document alleen via https (de standaard van ASP.NET Core). De correlatie- en nonce-cookie zijn Secure en Lax. Het aanmelden begint met een link en een omleiding, dus `form-action` van de CSP raakt het niet.
- **Instellingen:** `OidcSettings` (Core) bouwt de instellingen van de handler uit het portaal of de configuratie (scopes, PKCE, sessieduur).
- **Claimtoewijzing** alleen in `OidcClaimMap` (Core); geen andere code kent claimnamen (behalve de protocolclaims `iss`, `aud` en `exp` in `OidcProtocolClaims`). Instelbaar op de pagina SSO, tabblad Claims:

  | Claim | Standaard | Gebruik |
  |---|---|---|
  | Sleutel | `sub` | Herkenning; bij ADFS nooit `sub` (per applicatie anders) |
  | E-mail | `email` | Laatst bekend adres; zonder adres niemand aangemeld als *E-mail verplicht* aan staat |
  | Naam | `name` | Weergavenaam |
  | Organisatie, Afdeling | leeg | Toegestane organisaties en toegangsregels |
  | Gebruikersnaam | leeg | Weergave, de koppeling met TOPdesk en campagnes; nooit herkenning |
  | Voornaam | leeg | Alleen `{aanhef}` (7.5) |

- **`GET /sso/login?returnUrl=…`** start de aanmelding; alleen een lokaal pad (`OidcRules.IsLocalReturnUrl`: begint met één `/`, niet met `//` of `/\`, geen backslash of stuurteken, hooguit 512 tekens), anders 400 zonder omleiding. Alleen via https. Staat SSO uit: 404 met een nette melding.
- **De pagina's die de server zelf schrijft** (`Sso.WritePage`): `/sso/refused?reden=sleutel|email|organisatie|geblokkeerd`, "Aanmelden is niet gelukt", "Te veel aanmeldingen" (429), een ongeldig terugkeeradres, alleen https, SSO uit. Ze laden `js/notice.js` en `js/notice-start.js` voor de mededeling en hebben geen inline script.
- **Development:** `GET /dev/claims` toont `iss`, `aud`, `exp`, de toewijzing per claim en alle claims ruw, HTML-gecodeerd en `no-store`, zonder tokens; niets wordt gelogd of geaudit. Buiten Development bestaat hij niet. De webtests overschrijven de `Oidc`-instellingen van de ontwikkelaar (`AppFactory.OidcKeys`).
- **Fouten:** een fout van de aanbieder of de controle geeft een 400-pagina "Aanmelden met SSO is mislukt" met een vaste zin en het tijdstip in de tijdzone van de app (`OidcTexts.Failed`, `FailedMoment`), nooit de melding van de aanbieder of de controle; die gaat met hetzelfde tijdstip en het type van de fout als waarschuwing naar het log (categorie `DeskSlot.Sso`, `OidcTexts.LogFailed`, met de hint over PKCE), zonder tokens (IdentityModel toont standaard geen persoonsgegevens in een fout). De auditregel "aanmelding met SSO mislukt" blijft zonder de melding.
- **ADFS:** stuurt geen `name` (wel `unique_name`), maakt `sub` per applicatie anders en vermeldt PKCE niet in zijn discovery-document, terwijl hij het wel ondersteunt (de verbindingstest geeft dan "Let op"). Een objectGUID komt als base64 van de 16 bytes; de app behandelt elke sleutel als ondoorzichtige tekst. ADFS 2016 ondersteunt PKCE volgens Microsoft niet.
- **Het ADFS-script** (`tools/Adfs/Configure-AdfsDeskSlot.ps1` met `DeskSlot.Adfs.psm1`): één stappenlijst (`Get-AdfsSteps`) die `-Modus Uitvoeren` uitvoert en `-Modus Genereren` als leesbaar script schrijft, met `-Kort` een kort script met alleen de wijzigende opdrachten (`New-AdfsShortScriptText`). De opdrachten, variabelen, claimtypen, regels (acht, zonder `$`) en het doorgeefblok staan één keer in de module (`Get-AdfsCommands`, `Get-AdfsVariableLines`, `Get-AdfsClaimTypeLines`, `Get-AdfsRuleDefinitions`, `Get-AdfsHandoverLines`). Nooit overschrijven (afwijkingen alleen melden; regels alleen met `-RegelsToevoegen` na een back-up), het clientgeheim alleen bij aanmaken of `-NieuwGeheim` en één keer rechtstreeks naar de console, `-Controleren`, `-WhatIf`, `-Verwijderen` alleen binnen de eigen groep. Standaardnamen afgeleid van het client-ID (`Get-AdfsDefaultNames`, ADFS eist een unieke naam, MSIS7605). Fouten in gewone taal (`Show-Failure`); de schermuitvoer zonder letters met een accent (een sessie op afstand toont ze verkeerd). Getest met nagebootste ADFS-opdrachten met dezelfde parametersets (`AdfsScriptTests`).
- **Niet getest:** Entra ID en een tweede forest met trust.

### 5.4 Gebruikers en identiteiten

- **Model**: een gebruiker (`Users`) heeft een interne id (GUID als tekst), weergavenaam, e-mailadres, organisatie, afdeling, optioneel een gebruikersnaam en voornaam, rol, eerste en laatste aanmelding en de vlag `Blocked`. **De interne id is de gebruikerssleutel** (`Sam`) in afspraken, holds, `People` en de wachtrijen. De externe sleutel staat alleen in `UserIdentities` (aanbieder = `iss`, waarde = de sleutelclaim, uniek samen). Een wissel van aanbieder wordt later een extra identiteit; een tweede identiteit koppelen kan nog niet (16).
- **Aanmelden** (`OnTicketReceived`, `SsoUsers.SignInAsync`): de volgorde is sleutelclaim, e-mailadres (met *E-mail verplicht*), organisatie (bij een lijst toegestane organisaties), geblokkeerd; pas daarna aanmaken of bijwerken. Een onbekende identiteit maakt een gebruiker met rol `User` en de auditregel "gebruiker aangemaakt via SSO"; elke aanmelding werkt naam, e-mail, organisatie, afdeling, gebruikersnaam, voornaam en `LastLoginUtc` bij, en het adres in `People`. Twee eerste aanmeldingen tegelijk: de unieke index laat er één winnen. Een geweigerde aanmelding gaat naar `/sso/refused` met de auditregel "aanmelding met SSO geweigerd" met alleen de claimnaam, de organisatie of de interne id. In dezelfde transactie koppelt `PersonalAccessStore.LinkAtSignInAsync` open persoonlijke uitzonderingen op het e-mailadres uit het token (`SsoProfile.Email`; 6.2), en start de opzoeking in TOPdesk op de achtergrond (8.4).
- **Buiten Development** rondt de app de aanmelding zelf af in `OnTicketReceived` (`HandleResponse` en doorsturen), zodat er geen cookie met claims ontstaat.
- **Sessie** (`UserSession`, bij elk verzoek): jonger dan *Sessieduur* (`Oidc:SessionHours`, standaard 8, 1 tot en met 24), de gebruiker bestaat nog, is niet geblokkeerd (`AppUserRules.MaySignIn`) en zijn organisatie is toegestaan. Anders wordt de sessie beëindigd (401 bij de API). Organisatie en afdeling worden alleen bij een aanmelding bijgewerkt; binnen een sessie geldt de oude waarde.
- **Keuzescherm en *Automatisch*:** zonder sessie toont de gebruikerspagina **Aanmelden met SSO** en, als er een lokale aanmelding is (testgebruikers in Development), **Lokaal aanmelden**. Met *Aanmelden op de gebruikerspagina* = *Automatisch* (`SignInMode`) stuurt `UserSession` een paginabezoek (`GET /` met `Accept: text/html`, via https) zonder sessie naar `/sso/login`; API-aanroepen krijgen 401. Na Afmelden zet de cookie `sp_signedout` het keuzescherm terug tot de volgende aanmelding.
- **Voornaam**: alleen in `Users.GivenName`, nooit per afspraak; gelezen bij het versturen met `PeopleStore.GivenNameAsync`.
- **Teksten:** `OidcTexts`, `AccessTexts` (server), `SIGNIN_TXT` (`app.js`).

### 5.5 Rollen, rechten en de IP-beperking

- **De rol staat in de app**: een beheerder geeft een SSO-gebruiker de rol Baliemedewerker of Beheerder op de pagina Gebruikers (`PUT /api/admin/users/{id}/role`). De rol wordt bij elk verzoek uit de database gelezen en komt nooit uit het token of uit groepen; een rolclaim van de aanbieder wordt genegeerd.
- **Rechten van een SSO-gebruiker:** `UserSession` zet bij een rol een principal met dezelfde claims als een lokale beheersessie (naam, rol, weergavenaam, bron `sso`) als `HttpContext.User`, zodat de policies ongewijzigd werken, maar alleen als (1) het verzoek uit de IP-ranges van de pagina Instellingen komt (`AddressAllowsRightsAsync`), (2) de aanmelding niet langer geleden is dan *Sessieduur voor rechten* (`Oidc:PrivilegedSessionHours`, standaard 8, nooit langer dan de sessieduur) en (3) er niet langer dan *Inactiviteit voor rechten* (`Oidc:IdleMinutes`, standaard 30) geen verzoek was (`SsoActivity`, per sessie-id `sid`, in het geheugen: na een herstart komen de rechten pas terug met een nieuwe aanmelding). Anders is het een gewone gebruiker. Een lokale beheercookie wint als beide er zijn.
- **Naam en sleutel:** in de auditlog en het logboek heet een SSO-gebruiker met rechten `sso:<gebruikersnaam> (id <interne id>)` (`AppUserRules.AdminName`); de limieten per beheerder gebruiken de interne id (`UserSession.AdminKey`: `sso-id:<id>`, lokaal `local:<naam>`).
- **Auditregel bij een aanmelding met rechten**: `sso.privileged-sign-in` met de interne id, de rol en of de rechten vanaf dit adres gelden; geen IP-adres.
- **Veiligheden:** nooit zonder beheerder (`AppUserRules.LeavesNoAdmin`: een wijziging die de laatste actieve beheerder, lokaal of via SSO, zijn rechten afneemt of blokkeert, wordt geweigerd; alleen met unit-tests gedekt); jezelf niet blokkeren; een wijziging geldt bij het volgende verzoek.
- **Pagina Gebruikers** (`UsersApi`, `USR_TXT`): zoeken met `POST /api/admin/users/search` (de tekst en filters in de body, zodat ze niet in de logbestanden van IIS komen: `q`, `organization`, `department` en `role`, exact op `Users.Role` met de code `Admin`, `Desk` of `User`; een onbekende rol geeft 400 met `AccessTexts.UnknownRoleFilter`, leeg is alles; `total` telt de gefilterde gebruikers, de keuzelijsten met organisaties en afdelingen blijven over alle gebruikers; hooguit 500 rijen; ook op de interne id; lokale accounts staan niet in de lijst, en de pagina zegt dat), het paneel met de gegevens, **Id kopiëren**, Rol en Blokkeren (`POST /api/admin/users/{id}/block`, `…/unblock`). Geen verwijderen (de opschoontaak ruimt oude gebruikers zonder rol op, 11.3).
- **Toegestane organisaties** (`AccessSettings`, `Settings`-sleutel `access`; tabblad Toegang): leeg = iedereen; anders exact gelijk, zonder verschil in hoofdletters en buitenste spaties (`AccessRules`); zonder organisatie geen toegang. Hooguit 200 namen van 200 tekens. Geldt ook voor lopende sessies. Sluit een nieuwe lijst een gebruiker met een rol uit, dan eerst 409 met die gebruikers en een bevestiging. `GET`/`PUT /api/admin/access`.
- **IP-beperking** (`PortalOptions.AllowedRanges`, pagina Instellingen): losse adressen of CIDR-ranges, IPv4 en IPv6, hooguit 50, met strenge controle (IPv4 alleen vier getallen 0–255 zonder voorloopnullen; fouten met het regelnummer). `0.0.0.0` of leeg = geen beperking. Gecontroleerd bij lokaal inloggen (vóór de wachtwoordcontrole), bij elk beheerverzoek en voor de rechten van SSO-gebruikers. Sluit een nieuwe lijst het eigen adres uit, dan 409 `ExcludesSelf` tot een bevestiging. Buiten Development waarschuwt de pagina zonder beperking (`warnNoRestriction`). **IP-adres:** het adres van de directe verbinding (`LocalAuth.ClientIp`); de app vertrouwt nooit `X-Forwarded-For`, `X-Real-IP` of `Forwarded` (`ForwardedHeaderTests`). Achter een proxy, loadbalancer of ZTNA-gateway ziet de app voor iedereen hetzelfde adres; dan delen alle gebruikers de tellers per adres en één IP-beperking. Een lijst met vertrouwde proxy's (`UseForwardedHeaders` met `KnownProxies`) is niet gebouwd (16).

### 5.6 SSO-instellingen in het portaal

- **Bron**: het portaal is leidend (`Settings`: `sso`, `ssoSecret`, `ssoTest`). Zolang het portaal leeg is, gelden de `Oidc:*`-instellingen uit de configuratie als beginwaarde, het clientgeheim alleen in Development. Bij de eerste keer opslaan neemt het portaal ze over.
- **Direct effect** (`SsoRuntime`): na elke opslag leegt het de opties-cache van de handler en de sessiecookie en voegt het het schema `Oidc` toe of haalt het weg. Een ongeldige of onleesbare configuratie zet alleen SSO uit, met een melding; de lokale login werkt door. Standen (`OidcState`): `On`, `Off`, `Incomplete`, `SecretUnreadable`, `Invalid`.
- **Pagina SSO** (`SsoSettingsApi`, `SSO_TXT`; tabbladen Verbinding, Claims, Sessies en aanmelden): aan of uit, adres van de aanbieder, client-ID, clientgeheim, scopes (standaard `openid profile email`), PKCE, de claims (5.3), *E-mail verplicht* (aan), *Sessieduur*, *Sessieduur voor rechten*, *Inactiviteit voor rechten*, *Aanmelden op de gebruikerspagina* (`Keuzescherm` of `Automatisch`) en *Ook afmelden bij de aanbieder* (aan). Regels in `SsoPortalRules`: adres alleen https zonder gebruikersnaam, query of fragment; vaste grenzen voor uren en minuten; claimnamen zonder stuurtekens. Auditregel "instellingen SSO gewijzigd" met oud en nieuw per instelling, nooit het geheim. Op Verbinding de twee terugkeeradressen met een kopieerknop.
- **Clientgeheim:** alleen schrijven, versleuteld met `SecretProtector`; de API geeft alleen de stand (`set`, `notSet`, `unreadable`, `configuration`). Leeg veld = ongewijzigd. **Geheim wissen** (`POST /api/admin/sso/secret/clear`) met een auditregel zonder waarde; SSO gaat dan uit. **Een ander adres van de aanbieder** wist het opgeslagen geheim en zet SSO uit, in dezelfde transactie, zodat het geheim nooit naar een andere server gaat: met een melding op het tabblad Verbinding en de velden *clientgeheim gewist (ander adres)* en *aan/uit: aan → uit (ander adres)* in de auditregel. Alleen een eerder opgeslagen adres telt (niet de eerste opslag of de beginwaarden uit de configuratie), vergeleken zonder een slash aan het eind en zonder op hoofdletters te letten. Een nieuw geheim in dezelfde opslag blijft staan; SSO kan dan pas aan na een geslaagde test met het nieuwe adres. Een andere client-ID of claim wist niets. Onleesbaar (na het verlies van de sleutels): stand `SecretUnreadable`, één auditregel per proces, SSO uit tot het opnieuw is ingevoerd.
- **Verbinding testen** (`POST /api/admin/sso/test`, `OidcConnectionTest`): alleen het discovery-document ophalen (geen proxy, geen doorverwijzingen, normale certificaatcontrole, hooguit 512 KB, 20 seconden), met een uitkomst per stap: a. adres, b. bereikbaar, c. certificaat, d. discovery-document, e. uitgever, f. code-flow (en PKCE, "Let op" als de aanbieder het niet vermeldt), g. afmelden bij de aanbieder, h. terugkeeradres na afmelden. "Let op" telt niet als mislukt. **SSO kan alleen aan na een geslaagde test met hetzelfde adres.**
- **Een andere sleutelclaim of aanbieder** met gekoppelde gebruikers: eerst 409 met het aantal; alleen met een bevestiging opgeslagen, met een eigen auditregel. Iedereen wordt dan een nieuwe gebruiker.

### 5.7 Afmelden

- **`POST /api/sso/logout`** (`SsoSignOut`, in de groep `/api`, dus met de CSRF-controle): eerst altijd de sessie van de app (`sp_user` met alle delen, `sp_sso`), dan alleen bij een geldige SSO-sessie en met *Ook afmelden bij de aanbieder* aan: het `end_session_endpoint` uit het discovery-document (hooguit 5 seconden wachten, `OidcSignOut.Timeout`). Het antwoord `{ outcome, redirect }`: `provider` (naar de aanbieder met `id_token_hint`, `client_id` en `post_logout_redirect_uri`), `app` (alleen de app), `unsupported` (geen eindpunt) of `unavailable` (niet op tijd). De uitkomst komt via `sp_signedout` als zin op het keuzescherm. De app hangt nooit.
- **Vast terugkeeradres:** `post_logout_redirect_uri` is altijd `https://<host>/` (`SsoSignOut.PostLogoutUri`, op dezelfde basis als de redirect URI), nooit uit een parameter of veld. De aanbieder moet het kennen (bij ADFS als redirect URI van de servertoepassing).
- **id_token:** versleuteld in de eigenschappen van `sp_user` (Data Protection), alleen als afmelden bij de aanbieder aan staat en mogelijk is, en hooguit `OidcSignOut.MaxIdTokenLength` (4096) tekens; groter: niet bewaard, één logregel per uur, afmelden zonder hint. De cookie blijft dan rond 6 KB.
- **Lokaal account:** `POST /api/auth/logout` gaat nooit naar de aanbieder.
- **Aanmelden zonder wachtwoord:** met geïntegreerde Windows-aanmelding bij ADFS meldt **Aanmelden met SSO** na Afmelden direct weer aan; dat bepaalt de aanbieder (INSTRUCTIES-ADFS 8a).
- **Niet getest:** Entra ID.

### 5.8 Sleutels en geheimen

- **Data Protection-sleutels** (`KeyStorage`) staan in de map `keys` naast de database, met de applicatienaam `DeskSlot`, op Windows versleuteld met DPAPI op machineniveau. Een gekopieerde database of sleutelmap is op een andere server niet te ontsleutelen. Bij de start maakt de app meteen een sleutel (zelftest). Een sleutelbestand dat geen geldige XML is, wordt overgeslagen met een waarschuwing (`TolerantKeyRepository`). Buiten Windows weigert de app te starten, behalve in Development.
- **De beveiliging leunt op de rechten van de datamap:** elk account dat de sleutelbestanden kan lezen, kan ze op die server ontsleutelen. Daarom hebben alleen de app-poolidentiteit (wijzigen), Administrators en SYSTEM toegang tot de datamap (14.1).
- **Geheimen** (het SSO-clientgeheim, het TOPdesk-wachtwoord) staan nooit in een bestand, script, omgevingsvariabele of Git, alleen versleuteld in `Settings` via `SecretProtector`. Uitkomsten: `NotSet`, `Readable`, `Unreadable` (één waarschuwing per geheim in het log, zonder waarde; het geheim telt als niet ingesteld). Het portaal toont alleen de stand. Een herstel op een andere server vraagt het geheim opnieuw.
- **Herstel:** `keys` hoort bij de serverback-up, samen met `data`; zonder `keys` moeten gebruikers opnieuw aanmelden en geheimen opnieuw worden ingevoerd.

---

## 6. Toegangsregels per dienst

### 6.1 Regels en beoordeling

- **Model**: per dienst toelatingsregels en uitsluitregels (`ServiceAccessRule`, `Kind` `Allow` of `Exclude`), elk met één of meer voorwaarden (`ServiceAccessCondition`: kenmerk, vergelijking, waarden). Binnen een regel "en", tussen toelatingsregels "of". Kenmerken: `organization` en `department` (`AccessAttributes`). Vergelijkingen (`AccessOperator`): `Is`, `IsNot`, `IsOneOf`, `IsNoneOf`, `StartsWith`, `NotStartsWith`.
- **Vergelijken:** zonder verschil in hoofdletters, na het wegknippen van spaties. *Begint met* op de grens van het scheidingsteken: `OD` raakt `OD` en `OD/TH`, niet `ODX` (`AccessEvaluator.StartsWithSegment`). Het scheidingsteken (standaard `/`, 1 tot en met 3 tekens zonder letters of cijfers) staat op de pagina Gebruikers, tabblad Toegang (`PUT /api/admin/access/separator`).
- **Beoordeling** (`AccessEvaluator`, Core): driewaardig; een voorwaarde op een ontbrekend of niet beschikbaar kenmerk is *onbekend*; een regel is onwaar zodra één voorwaarde onwaar is. Volgorde: (0) een actieve persoonlijke uitzondering beslist (6.2); (1) een uitsluitregel die waar is: geweigerd (`Excluded`); (2) toelatingsregels die allemaal onwaar zijn: geweigerd (`NotAllowed`); (3) een uitsluitregel die onbekend is: geweigerd (`Undecided`); (4) geen toelatingsregel waar maar een onbekend: geweigerd (`Undecided`); (5) anders toegelaten. Zonder regels heeft iedereen toegang. De uitkomst (`AccessDecision` met een `AccessReason`) noemt de beslissende regel en de ontbrekende kenmerken.
- **Afdwinging:** één plek, `BookingService.IsBookableAsync` (4.5), via `TileDecision` (8.3). Bestaande afspraken blijven bij elke wijziging staan.
- **Tegels:** zonder toegang standaard weggelaten; met `ShowWithoutAccess` getoond met `noAccess`. Bij een onbekende uitkomst altijd getoond, uitgeschakeld, met "Je gegevens zijn niet compleet; neem contact op met de Servicedesk." (`AccessIncomplete`) of `AccessUnavailable`.
- **Bron van de kenmerken:** `IUserAttributeSource`, nu `ProfileAttributeSource` (organisatie en afdeling uit de aanmelding; voor een testgebruiker uit de testcookies `dev_org` en `dev_dept`). Een kenmerk is `Known`, `Missing` of `Unavailable`.
- **Grenzen** (`AccessRuleLimits`): 20 regels per dienst, 10 voorwaarden per regel, 20 waarden per voorwaarde, 200 tekens per waarde, geen stuurtekens (`AccessRuleValidator`).
- **Samenvatting** in gewone zinnen (`AccessSummary`): "Toegestaan als: … . Behalve als: … ."
- **API** (`ServiceAccessApi`): `GET /api/admin/access/values` (bekende organisaties en afdelingen, vergelijkingen, grenzen); `POST /api/admin/access/check` (fouten, samenvatting en **Test deze gebruiker** met een bekende gebruiker of zelf ingevulde waarden, dezelfde beoordeling als bij het boeken). De regels gaan mee met de dienst (4.1).
- **Auditregels:** "toegangsregels van dienst gewijzigd" met de samenvatting vóór en na (hooguit 4000 tekens); "toegang tot dienst niet vast te stellen" met de dienst en het ontbrekende kenmerk, hooguit één per uur per gebruiker en dienst (`OncePerKey`); "scheidingsteken van afdelingen gewijzigd".
- **Scherm:** het tabblad Toegang van het paneel van een dienst (`ACC_TXT`); teksten van de server in `ServiceAccessTexts`.

### 6.2 Persoonlijke uitzonderingen

- **Model** (`PersonalAccess`): per dienst en persoon `Allow` (altijd toelaten) of `Deny` (altijd weigeren), met een verplichte opmerking (1 tot en met 200 tekens, nooit in de auditlog) en een optionele einddatum (tot en met die dag, in de tijdzone van de app, `PersonalAccessRules.IsActive`). Eén per persoon per dienst via `PersonKey` (`user:<id>` of `email:<adres>`); hooguit 200 per dienst (`PersonalAccessLimits`). Gaat vóór alle regels, ook als een kenmerk ontbreekt.
- **Persoon:** een bekende gebruiker (zoeken vanaf 2 tekens op naam of adres, hooguit 10: `POST /api/admin/access/people/search` met de tekst in de body) of een e-mailadres. Een adres van precies één bekende gebruiker wordt meteen gekoppeld; anders blijft het open en koppelt `LinkAtSignInAsync` het bij de aanmelding, alleen met het adres uit het token.
- **API** (`PersonalAccessStore`): `GET`/`POST /api/admin/services/{id}/personal`, `PUT …/personal/{pid}`, `POST …/personal/{pid}/delete`. Elke wijziging wordt meteen opgeslagen. Een einddatum mag niet in het verleden liggen (behalve een ongewijzigde).
- **Verlopen:** `PersonalAccessExpiryWorker` (bij de start en elk uur) en het opvragen van de lijst schrijven één auditregel "persoonlijke uitzondering verlopen" (`ExpiryLogged`).
- **Auditregels:** toegevoegd, gewijzigd, verwijderd, verlopen, gekoppeld, met de dienst, de soort, de einddatum en de gebruikersnaam (anders het adres); nooit de opmerking.

### 6.3 De impactmelding

`BookingService.GetAccessImpactAsync(serviceId, rulesAfter, personalAfter)` beoordeelt elke toekomstige afspraak (Geboekt, begin na nu) vóór en na de wijziging, op de bewaarde organisatie en afdeling, met één query met een left join op `Users`. Geteld wordt wie **nu wel en daarna geen** toegang heeft; een afspraak zonder rij in `Users` (testgebruiker) wordt apart geteld (`NotAssessed`). Is het aantal groter dan 0 zonder `confirmImpact`, dan 409 `ConfirmAccessImpact` met het aantal en de eerste 20 afspraken (datum, tijd, naam), en wordt er niets opgeslagen. Dat geldt voor het opslaan van een dienst met regels en voor elke wijziging van een uitzondering. Het scherm vraagt met **Niet opslaan** (opvallend) en **Toch opslaan** (`IMPACT_TXT`). Afspraken worden nooit automatisch geannuleerd.

---

## 7. Agenda en e-mail (Exchange via EWS)

**Voorwaarden in Exchange**: een gedeelde balie-postbus; een serviceaccount zonder eigen postbus met volledige toegang (delegatie) tot alleen die postbus; geen impersonation en geen beheerdersrollen. Uitnodigingen voor afspraken in de agenda van de balie gaan uit met alleen volledige toegang; losse e-mail vanaf het adres van de balie (herinneringen, dagrapport, campagnes, meldingen) vraagt Send As. De app pool draait onder het serviceaccount; de app gebruikt de standaard-inloggegevens van het proces (Kerberos), zonder wachtwoord of accountveld. Een organisatie met Exchange Online heeft een andere koppeling nodig (16).

### 7.1 `EwsClient`

Alle EWS-verkeer gaat via `EwsClient` (`DeskSlot.Data/Ews`), met eigen SOAP-berichten (`EwsSoap`, `RequestServerVersion` `Exchange2013_SP1`); geen EWS-bibliotheek.

- **HTTP:** `SocketsHttpHandler` zonder automatische doorverwijzingen, proxy of cookies; verbinden 10 seconden, verzoek 30 seconden; antwoorden hooguit 1 MB; de normale certificaatcontrole. Inloggegevens alleen voor het schema Negotiate (`NegotiateOnlyCredentials`); voor Basic, Digest of een kale NTLM-uitdaging geeft de app niets. De kopregel `X-AnchorMailbox` bevat het adres van de balie-postbus.
- **DNS en Kerberos vooraf:** vóór een aanroep zoekt `EwsClient` de naam uit de EWS-URL op in DNS (5 seconden); daarna vraagt `KerberosCheck` uitdrukkelijk een Kerberos-ticket voor `HTTP/<host>` (pakket `Kerberos`, zonder terugval op NTLM). Lukt een van beide niet, dan volgt geen aanroep, met de reden ("De naam … is niet gevonden in DNS."). Een geslaagde controle wordt 10 minuten onthouden, een mislukte 1 minuut. *Alleen Kerberos* staat standaard aan en hoort aan te blijven: met de optie uit kan Windows met NTLM antwoorden naar de host in de EWS-URL (die alleen een beheerder kan wijzigen); de pagina waarschuwt dan. De aanroep zelf gebruikt Negotiate van .NET (nodig voor channel binding), dat Kerberos kiest als er een ticket is.
- **Eén gedeelde teller** (`EwsGate`): hooguit 2 aanroepen tegelijk voor de hele app (de wachtrij van de agenda, de adreslijst, de verbindingstest en alle mail). Na `ErrorServerBusy` wacht elke volgende aanroep tot `BackOffMilliseconds` voorbij is (zonder waarde 30 seconden, hooguit 5 minuten).
- **XML lezen** (`EwsSoap.Parse`): `DtdProcessing.Prohibit`, geen `XmlResolver`, hooguit 1 MB tekens en 1024 tekens uit entiteiten. Alleen `Message` buiten de types-namespace is een fouttekst.
- **Uitkomst van een aanroep:** `EwsCallResult` (geslaagd, of een soort fout met de code).
- **Foutcodes** op één plek (`EwsErrors`): `ErrorNonExistentMailbox`, `ErrorSendAsDenied` en een postbus zonder rechten (`ErrorConnectionFailed` met "Cannot open mailbox") zijn blijvend; een gewone `ErrorConnectionFailed`, `ErrorMailboxStoreUnavailable`, een naam die niet in DNS staat, geen Kerberos-ticket, een certificaatfout, 401, 403, 404 of een doorverwijzing zijn een verbindingsprobleem; een time-out, afgebroken verbinding of serverfout is tijdelijk.
- **Geen ruwe foutteksten**: de database, de auditlog en de schermen krijgen alleen een vaste code met een vaste Nederlandse zin (`ConnectionTestTexts`, `AddressTexts`, `MailFailure`); een antwoordcode van Exchange alleen als gewone naam (`EwsErrors.SafeCode`). De ruwe tekst (die een hostnaam, IP-adres of e-mailadres kan bevatten) schrijft `EwsClient` als waarschuwing in het log, onder IIS ook in het logboek *Toepassing* (bron .NET Runtime). `RawErrorTextTests` bewaakt dat.
- **SOAP-trace** (`SoapTrace`): alleen in Development, per dag een bestand met verzoek en antwoord zonder kopregels, in `%LOCALAPPDATA%\DeskSlot\soap-trace`.

### 7.2 Instellingen en verbindingstest

- **Instellingen** (`CalendarOptions`, `Settings`-sleutel `calendar`; pagina Agenda en e-mail, tabblad Verbinding; `CalendarApi`, `CalendarSettings`): aan of uit, soort koppeling (alleen `ExchangeOnPremises`), EWS-URL, adres van de balie-postbus, *Alleen Kerberos*, toegestane ontvangstdomeinen (hooguit 50; los van de accepted domains van Exchange), locatie, categorie (standaard "Reservering Servicedesk"), de standaardtekst van de afspraak (7.5) en in Development het e-maildomein voor testgebruikers. Controle in `CalendarOptionsRules`: de EWS-URL alleen `https`, poort 443, een hostnaam met een punt, geen IP-adres in welke schrijfwijze ook, geen gebruikersnaam, `?` of `#`. **Een andere URL of postbus zet de koppeling uit.** Aanzetten geeft eerst 409 `ConfirmEnable` met het aantal toekomstige afspraken dat alsnog wordt verstuurd. Auditregel met oud en nieuw. Op dezelfde tab: **Maximaal aantal mails per minuut** (7.6) en de zin met het webadres van de app (12.3).
- **Verbindingstest** (`POST /api/admin/calendar/test`, `CalendarConnectionTest`): met de opgeslagen instellingen, stoppend bij de eerste fout: a. de regels van de URL; b. DNS (5 s); c. TCP-poort 443 (5 s); d. TLS met de certificaatcontrole (10 s, met de reden; verbindt met `FastConnect`); e. een Kerberos-ticket (zonder ticket en met *Alleen Kerberos* geen f en g); f en g. één `GetFolder` op de agenda van de balie-postbus (f: 401, 403, 404, doorverwijzing of time-out; g: `ErrorNonExistentMailbox` of geen rechten); h. `ResolveNames` op het adres van de balie-postbus: alleen "Gelukt" of "Let op", nooit "Mislukt". Er wordt niets aangemaakt of verstuurd; Send As is zo niet te controleren (daarvoor **Testmail versturen**, 7.7). Elke test geeft een auditregel met de stap en een code. De knop staat uit zolang een test loopt.
- **Status** (`GET /api/admin/calendar/status`): aan of uit, de pauze met reden, de laatste geslaagde actie, het aantal wachtende en mislukte afspraken, en de opmerkingen (zonder uitnodiging, opnieuw aangemaakt, stond al niet meer in de agenda). `POST /api/admin/calendar/retry/{id}` zet een mislukte rij terug (auditregel "afspraak opnieuw geprobeerd").

### 7.3 De wachtrij van de agenda

Een boeking wordt eerst in de database opgeslagen en daarna via een wachtrij naar Exchange geschreven; een boeking mislukt nooit omdat Exchange even weg is.

- **Interface:** `ICalendarService` (Core: aanmaken, bijwerken, annuleren, zoeken op reservation-id), met de uitkomsten `Ok`, `Transient`, `Permanent`, `ConnectionProblem` en `NotFound` in plaats van een uitzondering. De afspraak (`CalendarAppointment`, `AppointmentData`) wordt bij het versturen vers opgebouwd uit de reservering.
- **Tabel `CalendarSync`:** één rij per afspraak. Boeken voegt de rij toe in dezelfde transactie; elke wijziging verhoogt `DesiredVersion`; klaar is de rij als `SyncedVersion` gelijk is. Verzetten draagt `ExternalId` en `AttendeeEmail` over naar de nieuwe afspraak (de oude rij wordt eerst als gewijzigd gemarkeerd en dan leeggemaakt); meerdere wijzigingen vlak na elkaar geven één `UpdateItem` met de laatste tijd. Een afspraak die wordt gemaakt terwijl de koppeling uit staat, is `Pending`; een verstreken afspraak die nooit is verstuurd, wordt `NotNeeded` zonder aanroep.
- **De werker** (`CalendarSyncWorker`): direct na een boeking of annulering (`CalendarSignal`) en verder elke minuut, buiten het boekslot. Een rij wordt geclaimd met een voorwaardelijke update (`LockedUntilUtc`, 5 minuten). Het resultaat wordt opgeslagen tegen `DesiredVersion`: is de afspraak tijdens de aanroep gewijzigd, dan bewaart de werker alleen wat er met de afspraak in Exchange gebeurde en volgt de nieuwe versie in een volgende ronde. Met de koppeling uit doet een ronde niets.
- **Per rij:** geboekt zonder afspraak: aanmaken; geboekt met afspraak: bijwerken; geannuleerd met afspraak: annuleren; geannuleerd zonder afspraak: `NotNeeded`.
- **Een verdwenen afspraak:** een afspraak die in Outlook of OWA is verwijderd, krijgt in *Verwijderde items* een nieuw `ItemId`, dus Exchange antwoordt `ErrorItemNotFound`. Bij verzetten: eerst `FindItem` op het reservation-id, anders opnieuw aanmaken met de opmerking "De afspraak was uit de agenda verwijderd en is opnieuw aangemaakt." Bij annuleren: geslaagd, met de opmerking "De afspraak stond al niet meer in de balie-agenda; er is geen afzegging verstuurd."
- **Geen dubbele afspraak:** na een mislukte of onderbroken poging zoekt de werker eerst met `FindItem` op de verborgen eigenschap met het reservation-id, en neemt een gevonden afspraak over. Een rij zonder `ExternalId` met zo'n poging zoekt ook bij annuleren eerst (gevonden: annuleren; niet gevonden: `NotNeeded`).
- **Herhalen** (`CalendarRetry`): na 1, 5 en 15 minuten, daarna elk uur; na 24 uur `Failed` met **Opnieuw proberen**. Een blijvende fout meteen `Failed`. Een verbindingsprobleem geeft geen fout per rij maar pauzeert de hele koppeling (1, 5, 15 minuten, dan elk uur; `CalendarOutbox.Pause`); een wijziging van de instellingen heft de pauze op. De pauze geldt ook voor de herinneringen, uitnodigingen, annuleringen en campagnes.
- **Melding 1004** als de koppeling aan staat en er al 4 uur afspraken wachten zonder dat sindsdien iets is gelukt (`CalendarOutbox.GetDownAsync`, `CalendarHealthRules`; 14.6).

### 7.4 Afspraken in Exchange

- **Aanmaken** (`EwsCalendarService`, `EwsSoap.CreateAppointment`): `CreateItem` in de agenda van de balie-postbus (`SavedItemFolderId` met haar adres) met `SendMeetingInvitations="SendToAllAndSaveCopy"`. Onderwerp `[Dienst] – [Naam]` (`ServiceNaming.Label`), de tekst als HTML (`BodyType="HTML"`, 7.5, door `XmlWriter.WriteString` ge-escaped, geen CDATA), categorie en locatie uit de instellingen, begin en einde in UTC met `StartTimeZone` en `EndTimeZone` als Windows-id (een IANA-id wordt omgezet), en de gebruiker als verplichte deelnemer met `RoutingType` SMTP. Een verborgen eigenschap (`ExtendedProperty` in een vaste property set, naam `DeskSlotReservationId`) bevat het reservation-id. `ItemId` en `ChangeKey` worden `ExternalId` en `ExternalVersion`.
- **Verzetten:** `UpdateItem` op het opgeslagen `ItemId` met `ConflictResolution="AlwaysOverwrite"` (zonder `ChangeKey`) en `SendToAllAndSaveCopy` als er een deelnemer is, anders `SendToNone`. Gewijzigd: de tekst, begin, einde en de tijdzones; onderwerp, categorie, locatie, deelnemers en de verborgen eigenschap blijven. De tekst komt uit dezelfde opbouw als bij aanmaken; een aanpassing in Outlook wordt overschreven.
- **Annuleren:** `DeleteItem` met `MoveToDeletedItems` en `SendMeetingCancellations="SendToAllAndSaveCopy"` als er een deelnemer is, anders `SendToNone`.
- **De deelnemer:** het adres wordt alleen gekozen vlak vóór `CreateItem` (een nieuwe afspraak, of een verzetting die een verdwenen afspraak opnieuw maakt): (1) opzoeken met `ResolveNames` (`IAddressDirectory`, `EwsAddressDirectory`); (2) zonder bruikbaar resultaat het laatst bekende adres uit `People`, anders dat van de reservering; (3) de toets op de toegestane ontvangstdomeinen (`AttendeeAddress`). Buiten de domeinen of zonder adres komt de afspraak zonder deelnemer in de agenda, met een waarschuwing (`Warning`). Bij verzetten en annuleren blijft de deelnemer van de afspraak (`CalendarSync.AttendeeEmail`) en wordt niet opnieuw opgezocht. **Beperking:** is het oude adres helemaal uit Exchange verdwenen, dan komt een bijwerking of afzegging niet aan.
- **Opzoeken** (`ResolveNames`): alleen een geldig e-mailadres (`AddressRules.IsLookupAddress`, hooguit 254 tekens), als `SMTP:` plus het adres, met `ReturnFullContactData="false"` en `SearchScope="ActiveDirectory"`, dus nooit op een naam. Precies één resultaat: dat adres (`People` bijgewerkt); geen resultaat: het laatst bekende adres zonder waarschuwing; meer dan één of een blijvende fout: het laatst bekende adres met een waarschuwing; een verbindingsprobleem: pauze; tijdelijk: het herhaalschema. Geen cache. Een mail-contact telt als één resultaat. Het serviceaccount zonder postbus mag de adreslijst doorzoeken; geeft Exchange toch `ErrorNameResolutionNoMailbox`, dan werkt de koppeling door met het laatst bekende adres.
- **`People`** wordt bijgewerkt bij het boeken (in de transactie, alleen met een adres), bij een SSO-aanmelding en na een antwoord van de adreslijst (`CheckedUtc`).
- **Voorbeeldbestanden:** `tests/DeskSlot.Tests/Samples/Ews` bevat echte, geanonimiseerde verzoeken en antwoorden; `EwsRecreateFlowTests` controleert dat de app de verzoeken bij een verdwenen afspraak nog precies zo bouwt. Verzonnen en niet tegen Exchange gecontroleerd: `ErrorSendAsDenied` bij een afspraak, een `FindItem` met een gevonden afspraak, `ResolveNames` met meer resultaten en `ErrorNameResolutionNoMailbox`.
- **Niet getest:** of een bijwerking een door de gebruiker verwijderde kopie in diens agenda terugzet.

### 7.5 De tekst: kader, sjabloon en invulplaatsen

Eén bouwsteen in Core (`AppointmentHtml`) voor de afspraak en alle mails.

- **Sjabloon** (`AppointmentHtml.ChooseTemplate`): de tekst van de dienst, anders de standaardtekst (Agenda en e-mail, tabblad Afspraaktekst), anders de tekst van de app (`AppointmentTexts.DefaultTemplate`). Leeg = geen zichtbare tekst. De andere mails hebben een eigen standaardtekst en een eigen afsluitende regel.
- **Eerst opschonen, dan invullen:** het sjabloon gaat door `RichText.CleanForMail` (dezelfde lijst als de startpagina, met HtmlSanitizer; zonder `target` en `rel`); alleen `https` en `mailto` blijven als link. Daarna gaat de app in één keer langs de tekstknopen (AngleSharp) en vervangt de invulplaatsen door nieuwe knopen; ingevulde waarden worden niet opnieuw bekeken, en een invulplaats in een attribuut nooit. Een onbekende invulplaats blijft staan zoals getypt.
- **Invulplaatsen:**

  | Invulplaats | Inhoud | Waar |
  |---|---|---|
  | `{aanhef}` | `Salutation.For`: "Beste {voornaam}," met als terugval het deel na de eerste komma van de naam, de hele naam, of "Goedendag," | Alle mails aan een gebruiker; niet het dagrapport |
  | `{naam}`, `{dienst}`, `{datum}`, `{tijd}` | Volledige naam, dienst met ondertitel, datum en tijd in de tijdzone van de app | Afspraak, herinnering, uitnodiging, annulering, campagne |
  | `{instructies}` | De opgeschoonde instructies van de dienst; alleen in een alinea vervangt het die alinea, zonder instructies valt hij weg | Afspraak, herinnering |
  | `{link}` | Een link naar het webadres van de app (`IAppUrlProvider`); zonder webadres valt het blok met de link weg | Alle mails |
  | `{middelen}` | "Neem mee: Laptop W22001 en Smartphone G21001." (`BookedAssets.Sentence`); in een campagne alleen de opsomming; leeg: de alinea weg | Afspraak, herinnering, campagne |
  | `{reden}` | De reden van de balie | Annuleren door de balie |
  | `{uiterlijk}` | De uiterste datum | Campagne |
  | `{dag}`, `{aantal}` | De weekdag en "3 afspraken" | Dagrapport |

  De waarden gaan als `AppointmentValues` naar de opbouw. Een invulplaats buiten zijn mail blijft staan zoals getypt. Teksten van de app in `AppointmentTexts`, `CalendarTexts`, `ReminderTexts`, `InvitationTexts` en `CancellationTexts`.
- **Kader** (`AppointmentHtml.Document`): tabellen met inline opmaak, hooguit 600 pixels breed (met een tabel van 600 voor Outlook), geen flexbox, grid, afbeeldingen of externe bronnen; een kop met de organisatienaam, de tekst en een afsluitende regel. Elke cel heeft een expliciete achtergrond- en tekstkleur en de mail zegt `color-scheme: light`, zodat een mailprogramma in donkere modus het contrast houdt.
- **Kleuren:** de app leest bij het starten de lichte waarden uit `tokens.css` (`MailColors.FromTokens`); er staan geen kleuren in de code, en een test controleert dat elke kleur in de HTML daaruit komt. `MailFrameProvider` levert naam en kleuren.
- **Voorbeeldweergave:** elke tekst heeft een voorbeeld met verzonnen gegevens (Jan Voorbeeld, een werkdag over een week om 10:00), gemaakt met dezelfde code als de echte mail en hooguit 10 minuten in het geheugen bewaard (`AppointmentPreviews`, hooguit 200), alleen voor de beheerder die hem vroeg. `GET /api/admin/calendar/preview/{id}` geeft de pagina met een eigen beleid (`ContentSecurity.PreviewPolicy`) in plaats van dat van de site, en `X-Frame-Options: SAMEORIGIN`; het scherm toont hem in een `iframe` met `sandbox`. Links zijn in het voorbeeld niet aanklikbaar (`AppointmentPreview.InertLinks`). Zonder webadres zegt het voorbeeld dat de zin met de link wegvalt. Een verlopen, onbekend of ander-mans voorbeeld geeft 404 met één vaste kleine pagina (`AppointmentPreview.ExpiredPage`) in het lettertype en de kleuren van de tekst van het kader (`--font`, `--tx`, `--card` via `MailColors`, als inline stijl).
- **Bestaande afspraken** houden hun tekst tot ze worden verzet; er is geen massale bijwerking.
- **Een nieuwe mail aan een gebruiker** gebruikt `{aanhef}` met de voornaam uit `PeopleStore.GivenNameAsync` en `IAppUrlProvider` voor de link.

### 7.6 De verzendlaag voor losse e-mail

Alle losse mail gaat vanuit de balie-postbus via `IMailService` (`EwsMailService`).

- **Versturen:** `CreateItem` met `MessageDisposition="SaveOnly"` als concept in *Concepten* van de balie-postbus (From = de balie-postbus, de ontvangers, geen Cc of Bcc), dan `SendItem` met de Id én de ChangeKey van het concept en `SaveItemToFolder="false"`: geen kopie in *Verzonden items* (`SendOnly` ondersteunt geen delegatie). Mislukt `SendItem`, dan bewaart de rij het concept (`DraftId`) en verstuurt de volgende poging datzelfde concept na `GetItem` voor de actuele ChangeKey; is het concept weg, dan was het al verstuurd. Nooit een tweede concept, dus nooit dubbel. Een concept dat niet meer wordt verstuurd, gaat weg met `HardDelete`.
- **Eén keer versturen zonder bewaard concept** (`SendOnceAsync`, voor het dagrapport, *Nu mailen* en de meldingen): het concept krijgt in de verborgen eigenschap `DeskSlotDraft` een vaste waarde (`dagrapport` of `melding`). Mislukt iets nadat het concept bestaat (ook een time-out of het stoppen van de app), dan volgt meteen `DeleteItem`; is het concept na een `SendItem` zonder bekende uitkomst weg, dan telt het als verstuurd. Lukt verwijderen niet, dan de auditregel "concept niet verwijderd" en melding 1007. Vóór een nieuw concept ruimt `FindItem` (`EwsSoap.FindDrafts`) eigen concepten met die waarde op die ouder zijn dan tien minuten (hooguit 20). Een bijlage gaat met `CreateAttachment`, daarna `GetItem` voor de nieuwe ChangeKey.
- **Gemeenschappelijke regels:** het adres van een gebruiker als bij een nieuwe afspraak (`CalendarOutbox.ReminderAddressAsync`: opzoeken, laatst bekende adres, toegestane domeinen; anders overgeslagen); hooguit 2 EWS-aanroepen tegelijk (`EwsGate`); **één gedeelde teller per minuut** (`SendRateLimiter`, een singleton, gedeeld door herinneringen, uitnodigingen, annuleringen, campagnes en meldingen; de grens is *Maximaal aantal mails per minuut*, standaard 30, 1 tot en met 60, op Agenda en e-mail › Verbinding, opgeslagen bij de herinneringen); het herhaalschema van de agenda (`CalendarRetry`); een verbindingsprobleem pauzeert; nooit tegelijk met een back-up of opschoonrun (`MaintenanceGate`, 11.2); het voorvoegsel van het onderwerp van de herinneringen (standaard leeg, hooguit 40 tekens; een opgeslagen waarde blijft staan).
- **Redenen** zijn eigen Nederlandse zinnen (`MailFailure.Explain`), nooit de tekst van Exchange: `ErrorSendAsDenied` met de hulp over Send As, `ErrorIrresolvableConflict` ook met een verwijzing naar Send As, `Timeout` "Exchange reageerde niet op tijd; probeer het opnieuw.", `Cancelled` het stoppen van de app. De auditregel krijgt `code: zin` (`MailFailure.Audit`).

| Mail | Wanneer | Verzendwijze | Zonder Send As | Waar beschreven |
|---|---|---|---|---|
| Herinnering | Dagen vóór de afspraak | Concept bewaard | Alle herinneringen wachten, melding 1005 | 7.7 |
| Opnieuw uitnodigen | Na *Niet verschenen*, op vraag van de balie | Concept bewaard | Alleen deze mail mislukt | 10.2 |
| Annuleren door de balie | Na een annulering door de balie | Concept bewaard | Alleen deze mail mislukt | 10.3 |
| Dagrapport | Werkdagen op een tijdstip, en *Nu mailen* | Eén keer, met PDF | Alleen dit rapport mislukt, melding 1006 | 10.5 |
| Campagne | Gespreid over verzenddagen | Concept bewaard | De campagne pauzeert, melding 1009 | 9.2 |
| Melding | Bij een storing van TOPdesk en het herstel | Eén keer | Na de pogingen een log- en auditregel | 14.7 |
| Testmail | Op verzoek van een beheerder | Concept, bij mislukken verwijderd | 422 met de reden | 7.7, 9.2, 14.7 |

### 7.7 Herinneringen

- **Wanneer** (`ReminderRules`): voor een afspraak met status Geboekt bij een dienst met *Herinnering (dagen vooraf)* > 0, op de dag zoveel dagen vóór de afspraakdag; in een weekend of op een gesloten dag de laatste open dag ervoor (`SlotGenerator.IsOpenDay`; een afwijking met 0 plekken telt niet als gesloten; hooguit 60 dagen terug), op het tijdstip van de instellingen (standaard 09:00). Alleen als dat moment na het boeken of verzetten ligt (`Reservation.CreatedUtc`); een gemiste herinnering wordt ingehaald tot een uur vóór de afspraak (`CatchUpMargin`).
- **Eén keer:** tabel `Reminders` met de reservering als sleutel; de rij ontstaat pas als het moment er is (porties van 100) en wordt geclaimd met een voorwaardelijke update. Verzetten naar een andere dag geeft een nieuwe herinnering.
- **De werker** (`ReminderService.RunOnceAsync`, `ReminderWorker`): elke minuut, de eerste ronde een minuut na de start (de inhaalslag). Alleen met de agendakoppeling aan en het blok Herinneringen aan (standaard uit); de pauze van de koppeling geldt. Na een ronde met iets gedaan één auditregel met alleen aantallen.
- **De mail** (`ReminderMail.Build`): het kader met de eigen tekst, onderwerp `[voorvoegsel]Herinnering: {dienst} op {datum}` (de dienst hooguit 80 tekens met "…").
- **Send As ontbreekt** (`ErrorSendAsDenied`): alle herinneringen blijven wachten zonder dat een poging telt, de tab toont de melding, melding 1005 met het aantal, en één nieuwe poging per 15 minuten (of direct na een geslaagde testmail of **Opnieuw proberen**); 1900 na de eerste geslaagde mail. Andere fouten: het herhaalschema, na 24 uur *Mislukt*.
- **Beheer** (`ReminderApi`, tabblad Herinneringen): `GET`/`PUT /api/admin/calendar/reminders` (instellingen en status: vandaag verstuurd, wachtend, mislukt met dag, tijd, dienst en reden, Send As, laatste ronde, eerstvolgende; geen namen of adressen), `POST …/preview`, `POST …/test` (**Testmail versturen** naar een ingevuld adres binnen de toegestane domeinen, ook met de koppeling uit; auditregel zonder adres) en `POST …/retry/{id}`. Een wijziging van het aantal per minuut heeft een eigen auditsleutel (`calendar.mail-per-minute-changed`).
- **Niet getest tegen Exchange:** `ErrorServerBusy`.

---

## 8. TOPdesk

De koppeling gebruikt alleen de REST API. TOPdesk bepaalt welke tegels relevant zijn, niet wie toegang heeft: het filter raakt alleen de tegels, nooit `IsBookableAsync`. Zonder antwoord van TOPdesk ziet een gebruiker alle tegels.

### 8.1 Verbinding, `TopdeskClient` en `TopdeskGate`

- **Instellingen** (`TopdeskOptions`, `Settings`-sleutel `topdesk`, `topdeskSecret`, `topdeskTest`; pagina TOPdesk, tabblad Verbinding; `TopdeskApi`): het adres (`https://<host>`, alleen poort 443, een hostnaam met een punt, geen IP-adres of pad; `TopdeskRules`), de loginnaam en het applicatiewachtwoord van het API-account (versleuteld met `SecretProtector`, alleen schrijven; **Wachtwoord wissen**: `POST /api/admin/topdesk/password/clear`). **Een ander adres wist het opgeslagen wachtwoord en zet het filter uit** (8.3), in dezelfde transactie, met een melding (`TD_TXT.filterOff`) en de velden *applicatiewachtwoord gewist* en *TOPdesk-filter uitgezet* in de auditregel `topdesk.settings-changed`. Het adres wordt genormaliseerd (de hostnaam in kleine letters), dus andere hoofdletters zijn hetzelfde adres. Een andere loginnaam of een nieuw wachtwoord laat de laatste geslaagde test vervallen, maar het filter aan. Auditsleutels `topdesk.*`.
- **`TopdeskClient`** (Data) is de enige netwerkcode voor TOPdesk en de uitvoering van `IAssetDirectory` (`AssetLookup`: gevonden met `AssetItem`s (Middel-ID, sjabloon, aanschafdatum), persoon onbekend, geen antwoord met een code, of niet ingesteld): Basic-aanmelding over https, geen doorverwijzingen, proxy of cookies, antwoorden hooguit 1 MB en een JSON-diepte van 32, verbinden met `FastConnect` (2.5). Time-out 5 seconden voor een gebruiker, 15 seconden voor een stap van de test en voor het lezen in porties. Een foutantwoord wordt nooit als JSON gelezen, alleen de statuscode. Logregels alleen met het pad en een vaste code, nooit de query met de gebruikersnaam.
- **Wat de app vraagt:** personen in versie 2 (`application/x.topdesk-collection-person-v2+json`) op `networkLoginName` met `archived==false`; alleen een gebruikersnaam volgens `^[A-Za-z0-9._-]{1,20}$`; meer dan één persoon telt als onbekend. Middelen in versie 2 (`application/x.topdesk-am-assets-v2+json`) met `fields=name,<datumveld>` en een `$filter` op `templateId`; het sjabloon staat in `type_id`. Sjablonen via `assetmgmt/templates`. 200 en 206 (meer pagina's) zijn een antwoord, een naam die niet bestaat geeft 200 met een lege `item`.
- **De datum** komt als UTC zonder `Z`: als UTC lezen, omrekenen naar de tijdzone van de app, dan pas datum en jaar nemen (`AssetMatch.DateOf`).
- **`TopdeskGate`:** hooguit 2 verzoeken tegelijk; na een storing of een 429 wachten op `Retry-After` (anders 5 minuten, hooguit een uur); een plafond van 300 verzoeken per minuut voor de hele app (daarboven alle tegels en één logregel per minuut, geen 1008). De verbindingstest wacht alleen op een plek en beëindigt het wachten als hij slaagt. Een te groot antwoord telt niet als storing.
- **Development:** zonder ingestelde echte TOPdesk een nagebootste (`TopdeskAssets`, `DevTopdesk`): vaste sjablonen (Laptop, Smartphone, Tablet, Monitor), de middelen van de testaanmelding (`/api/dev/login?…&assets=Laptop:2021-03-01`, cookie `dev_assets`) en een vaste populatie van vijf verzonnen personen (`DevTopdesk.Population`). Het filter kan dan zonder verbindingstest aan. Buiten Development nooit.

### 8.2 De verbindingstest

`POST /api/admin/topdesk/test` (`TopdeskConnectionTest`), met de opgeslagen instellingen: a. adres en account; b. DNS, met de IPv4- en IPv6-adressen apart; c. poort 443 per familie met de tijd (één werkende familie is *Gelukt*, met een opmerking); d. het certificaat (met een zin over basiscertificaten op een server zonder internet); e. aanmelden (`/version`); f. personen lezen (de naam `sp-verbindingstest`, die niet bestaat); g. sjablonen lezen; h. middelen lezen (één middel, niet getoond). Elke 403 noemt het ontbrekende recht. De auditregel bewaart een vaste code; de pagina Auditlog toont er een Nederlandse zin bij (`AuditTexts.TopdeskTestReason`). Een geslaagde test beëindigt een storing (`TopdeskHealth.Record(true)`).

### 8.3 Het filter op de tegels

- **Soorten per dienst** (tabblad Middelen van het paneel; `ServiceAssetTypes`, `ServiceAssetType`): een of meer sjablonen van TOPdesk met *Aangeschaft vanaf* (mag leeg) en *Aangeschaft tot en met* (verplicht), hooguit 10, met de naam van het sjabloon bewaard voor als TOPdesk niet antwoordt. Gecontroleerd met `TopdeskRules.ValidateAssetTypes`; auditregel `service.asset-types-changed`. Een dienst zonder Soorten blijft altijd zichtbaar. *Ook tonen als een gecombineerde dienst past* (`ShowWhenCombined`).
- **De regels** (`AssetMatch`, Core): per Soort het **oudste** middel; de datum uit het datumveld (standaard `purchase-date`), anders (met de terugval aan) 31 december van het jaar uit de twee cijfers na de beginletter van de Middel-ID (`YearFromName`). Een Soort past tussen *vanaf* en *tot en met* (beide dagen meegeteld); een gecombineerde dienst als elke Soort past; de meest specifieke dienst wint (een losse dienst waarvan de sjablonen een echte deelverzameling zijn, valt weg, behalve met `ShowWhenCombined`); een lopende losse afspraak houdt de gecombineerde tegel weg; een dienst met een lopende afspraak houdt zijn tegel; "altijd toelaten" houdt de tegel altijd. Een passend middel is een `MatchedAsset` met de naam van het sjabloon. Een nieuwe regel van het filter komt in `AssetMatch`.
- **De gedeelde beslissing** (`TileDecision`, Core): `Access` (de toegang per dienst, eerst een persoonlijke uitzondering), `IsShown` en `Filter` (`AssetMatch.Apply`). De tegels en de campagnes gebruiken dezelfde beslissing, zodat ze gelijk blijven.
- **De tegels** (`BookingService.GetFilteredTilesAsync`): eerst `GetTilesAsync` (open en toegang), dan alleen met de hoofdschakelaar aan en een gevonden persoon het filter. `GET /api/services` geeft per tegel `assets` (`id`, `type`, `purchased`, `year`), en `filtered`, `applied`, `showAllLink`, `all` en `nothingFits`. De gebruikerspagina toont de link **Mijn apparaat staat er niet bij** (als die aan staat; `?all=1`), bij geen tegel alleen de titel en de zin dat er geen afspraak te maken is, en bij één tegel na het filter "Deze dienst past bij jouw apparaat." Een nieuwe plek die de tegels toont, gebruikt `GetFilteredTilesAsync`.
- **Tabblad Filter** (`PUT /api/admin/topdesk/filter`, alleen aanzetten na een geslaagde test met het huidige adres; een ander adres zet het uit, 8.1): de hoofdschakelaar, de link, het datumveld, de terugval op het jaar, de velden voor organisatie en afdeling van TOPdesk (voor campagnes, 9.1; in de code leeg) en een waarschuwing als de claim Gebruikersnaam leeg is. **Test een gebruiker** (`POST /api/admin/topdesk/usertest`, de gebruikersnaam in de body): altijd een nieuwe opzoeking, ook met het filter uit; toont de middelen, de velden en de tegels, met de kenmerken en uitzonderingen van de gebruiker in de app; auditregel `topdesk.user-tested` met alleen wie en de gebruikersnaam. `GET /api/admin/topdesk/templates` geeft de sjablonen voor het tabblad Middelen.

### 8.4 Opzoeken, het geheugen en een storing

- **`TopdeskLookups`** (in het geheugen): bij een SSO-aanmelding start de opzoeking op de achtergrond (alleen met het filter aan); het verzoek om tegels wacht hooguit 5 seconden, anders alle tegels terwijl de opzoeking doorgaat. Een bruikbare uitkomst (gevonden of persoon onbekend) blijft 10 minuten per interne id, met de vraag als handtekening; een mislukte uitkomst niet. Eén opzoeking per gebruiker tegelijk, hooguit 20.000 gebruikers in het geheugen. Niets over middelen in de database, behalve de middelen bij een afspraak (8.5).
- **`TopdeskHealth`:** twee mislukte pogingen op rij geven melding **1008** via `ProblemTracker` (elke 4 uur opnieuw), een bruikbaar antwoord 1900 met de duur vanaf de eerste mislukte poging. Op de pagina TOPdesk staat de storing één keer bovenaan. **`TopdeskMonitor`** (elke minuut, alleen met het filter aan) doet `GET /version` als er 5 minuten geen poging was (een verzoek van de soort `Probe`), langs de wachttijd van de gate.
- **Niet getest tegen TOPdesk:** een 429, meer dan 100 middelen per persoon en een account zonder leesrecht op Asset Management.

### 8.5 De middelen bij een afspraak

Kolom `Reservations.Assets`: een kleine JSON-lijst `[{"type":"Laptop","id":"W22001"}]` (`BookedAssets`: hooguit 10, elk veld hooguit 100 tekens). `BookAsync` neemt de middelen van de tegel van die dienst (`FittingAssetsAsync`, met de opzoeking uit het geheugen, buiten het boekslot); verzetten neemt ze over; de anonimisering maakt ze leeg. Een tegel die via de link *Mijn apparaat staat er niet bij* is gekozen en niet past, krijgt geen middelen. Op de bevestiging "Neem mee: …", in de afspraak en de herinnering `{middelen}`, op de pagina Afspraken en in deel 1 van de PDF een kolom Middelen (alleen als een afspraak van die dag middelen heeft). Een nieuwe plek die de middelen van een afspraak toont, gebruikt `BookedAssets`.

### 8.6 Alle personen en middelen lezen

Voor een campagne (`TopdeskClient.ReadAsync`, `IAssetPopulation`, `TopdeskPopulation.cs`): personen in versie 2 met `archived==false` en alleen `id`, `email`, `networkLoginName`, `firstName`, `dynamicName` en de twee gekozen velden, 2000 per pagina, daarna `next` gevolgd **alleen** als het https, dezelfde host, de standaardpoort en het pad `/tas/api/persons` heeft (`NextPath`). Middelen van de sjablonen van alle open diensten met Soorten met `@assignments`, 500 per pagina met `pageStart`. Een antwoord boven 1 MB: dezelfde pagina met de halve grootte (tot 50). Dezelfde eerste rij als de vorige pagina of meer dan 500 pagina's stopt met de code `paging`. Een persoonsveld (`ReadField`) is een tekst of de `name` van een lijstwaarde, ook één niveau diep. Een middel dat alleen aan een locatie hangt of alleen gearchiveerde personen heeft, telt apart als informatie. Voor één persoon (vlak vóór een campagnemail): `IAssetPopulation.ReadPersonAsync` met twee verzoeken.

---

## 9. Uitnodigingscampagnes

Een campagne nodigt per dienst iedereen uit die volgens TOPdesk in aanmerking komt, met een persoonlijke mail en een directe link. Alleen beheerders (`CampaignApi`, pagina Campagnes; `CMP_TXT`). Voor het eerst bewaart de app daarbij gegevens van mensen die zich nog niet hebben aangemeld; dat is een eigen verwerking in het gegevensoverzicht.

### 9.1 Campagne en selectie

- **Instellingen** (`Campaigns`, `CampaignServices`; `CampaignStore` met `CampaignRules.Validate`): naam (hooguit 80 tekens), diensten (hooguit 20, alleen met Soorten; een dienst in hooguit één lopende campagne), startdatum, uiterste datum, hooguit mails per verzenddag (standaard 100, 1 tot en met 2000; uitnodigingen en herinneringen samen), verzenddagen (standaard dinsdag tot en met donderdag), verzendvenster (standaard 09:00 tot 11:00, minstens 30 minuten), dagen tussen herinneringen (standaard 7, 1 tot en met 30) en maximaal aantal herinneringen (standaard 2, 0 tot en met 10); onder 3 dagen 409 `ConfirmShortTerm`. Status `Concept`, `Running`, `Paused` of `Ended`. Tijdens het lopen geen andere dienst of startdatum en geen uiterste datum vóór vandaag; een beëindigde campagne niet meer wijzigen. Auditregels `campaign.created`, `campaign.changed`, `campaign.deleted`.
- **Voorbeeld** (`POST`/`GET /api/admin/campaigns/{id}/preview`, `CampaignPreviews`): op de achtergrond, hooguit één tegelijk in de app, 10 minuten per beheerder in het geheugen, niets bewaard; vraagt een geslaagde TOPdesk-test met het huidige adres. Leest alle personen en middelen (8.6) en past per persoon `CampaignSelection.Select` toe (Core, zonder database; de context één keer gelezen met `GetSelectionContextAsync`). Toont aantallen per dienst en per reden, een lijst met naam, adres, dienst en middelen met een keuzelijst *Uitkomst*, de afwijkingen tussen TOPdesk en de app, de middelen zonder persoon, en een vooruitblik (`CampaignTexts.ForecastText`, `CampaignRoom`, 9.3). Auditregel `campaign.previewed` met alleen aantallen.
- **De selectie:** elke gelezen persoon krijgt precies één uitkomst (`CampaignReason`). Volgorde: een middel van de Soorten (anders `NoAssetOfTypes`), de gebruikersnaam (`TopdeskRules.IsLookupName`) en eenduidigheid, een gebruiker in de app op `Users.Username` (geblokkeerd valt af) met zijn kenmerken, adres, afspraken en uitzonderingen, anders de velden uit TOPdesk en een open uitzondering op het adres; dan `TileDecision` en de dienst van de uitnodiging (een behouden tegel van de campagne met middelen; de meeste Soorten eerst); dan toegang (ook de toegestane organisaties), een lopende afspraak, het adres (`AddressRules.IsLookupAddress`) en de toegestane domeinen. Wie afvalt omdat een middel niet past, een andere dienst beter past, er al een afspraak is of geen toegang, krijgt per Soort het oudste middel met het jaar (`AssetMatch.Oldest`, `CampaignTexts.Owned`).

### 9.2 Starten en versturen

- **Starten** (`POST …/start` met `confirm`): de campagne is een concept, de uiterste datum niet voorbij, het TOPdesk-filter aan, e-mail en webadres ingesteld (`InvitationRules.NotPossible`) en er is een voorbeeld van deze beheerder. Dezelfde selectie opnieuw, en in één transactie alleen de uitgenodigden als `Waiting` in `CampaignPeople`, status `Running`, auditregel `campaign.started` met alleen aantallen.
- **Bewaard per deelnemer:** TOPdesk-id, gebruikersnaam en `UsernameKey` (kleine letters), weergavenaam, het adres van de laatste mail, dienst, middelen, stand, datums, het aantal verstuurde herinneringen, de interne id en de reservering als die er zijn, en een vaste reden. Niet: organisatie, afdeling en voornaam.
- **De werker** (`CampaignWorker` elke minuut, `CampaignSignal`; `CampaignSender.RunOnceAsync`): beëindigt eerst campagnes 30 dagen na de uiterste datum (`CampaignSendRules.EndsBySelf`) en schrijft per campagne na het venster één auditregel `campaign.day-sent` met de aantallen van die dag. Daarna, alleen als e-mail is ingesteld, de agendakoppeling niet gepauzeerd is, er vandaag geen verzendlimiet of dagplafond was en `MaintenanceGate` vrij is:
  - **Hoeveel** (`AllowedByNow`): op een verzenddag die een open dag is, tussen start en uiterste datum, binnen het venster, gelijk verdeeld: mail k (vanaf 0) op minuut ceil(k × venster / N) (`SlotMinute`), in de laatste minuut alles; min wat vandaag al meetelt (`UsedTodayAsync`). Een mail die op een herhaalpoging wacht, gaat altijd zodra hij aan de beurt is.
  - **Wie** (`CampaignSendRules.DueNow`): wacht of is uitgenodigd, de volgende mail is aan de beurt (`DueDate`: de start voor de uitnodiging, de laatste mail plus de termijn voor een herinnering, zolang het maximum niet is bereikt en nooit na de uiterste datum), geen mail die op een herhaalpoging wacht, en geen campagnemail vandaag aan dezelfde deelnemer, gebruikersnaam of hetzelfde adres over alle campagnes (`MailedToday`). Hooguit 100 per ronde. Een nieuwe plek die bepaalt wie vandaag een campagnemail krijgt, gebruikt `DueNow` met `MailedToday`.
  - **Dagplafond** (`CampaignSendRules.DailyCap`, 8000): alle mails van de app van vandaag samen (`CapReached`).
- **Per mail:** de rij in `CampaignMails` eerst maken (uniek: nooit twee keer) of claimen; dan vlak ervoor TOPdesk voor die ene persoon (`ReadPersonAsync`) en `CampaignSelection.Select`. Geen antwoord: de mail wacht 5 minuten zonder poging (`TopdeskWait`) en het tabblad Verzending zegt het. Niet meer passend: afgevallen met de reden. Al een afspraak voor een dienst van de campagne: geboekt en gekoppeld. Anders de mail (`CampaignMailBuilder`, met de voornaam uit TOPdesk) naar het adres van de uitkomst. **Vóór het claimen en vlak vóór Exchange** (na TOPdesk) kijkt de werker of de campagne nog `Running` is; zo niet, dan gaat er niets uit, valt niemand af, telt er geen poging en niets voor de dag, en stopt die campagne voor de ronde: een mail die op een herhaalpoging wachtte, blijft wachten (de claim vrij), een mail die in deze ronde is gemaakt, verdwijnt weer. Een mail waarvan de aanroep naar Exchange al loopt, rondt af. Een nieuwe plek die namens een campagne iets naar buiten stuurt, kijkt vlak daarvoor of de campagne nog *Loopt*. **Uitkomsten:** gelukt (de deelnemer `Invited`); verbindingsprobleem (de pauze van de koppeling); `ErrorSendAsDenied` (de mail wacht, de campagne `Paused` met reden `SendAs`, auditregel `campaign.paused-send-as`, melding 1009; 1900 bij de eerstvolgende mail die wel uitgaat); een verzendlimiet van Exchange (`LimitCodes`: `ErrorMessageSubmissionBlocked`, `ErrorQuotaExceeded`, `ErrorSubmissionQuotaExceeded`: niets meer die dag); een andere blijvende fout (de mail en de deelnemer `Failed`); tijdelijk (het herhaalschema).
- **De mail** (`CampaignMailBuilder`): de tekst van de campagne of `CampaignSendTexts.InvitationTemplate` en `ReminderTemplate`; onderwerp met het voorvoegsel van de campagne en standaard "Kies een tijd voor de vervanging van: {middelen}" of "Herinnering: kies een tijd voor de vervanging van: {middelen}"; `{link}` is het webadres plus `BookingLink.PathFor`.
- **Geboekt en geannuleerd** (`CampaignTracking`, in de transactie van `BookAsync`, `CancelAsync` en `CancelByDeskAsync`): een nieuwe boeking koppelt de deelnemers van een lopende of gepauzeerde campagne met dezelfde dienst op `UsernameKey` of het adres: `Booked` (na de uiterste datum `BookedLate`); verzetten neemt de koppeling over; annuleren zet terug op `Invited` (of `Waiting`), zodat de herinneringen terugkomen. Niet verschijnen raakt de campagne niet.
- **Beheer:** `POST …/pause`, `…/resume`, `…/end` (met `confirm`), `GET …/sending` (aantallen, redenen, de volgende verzending met `CampaignSendRules.Next`, nooit "vandaag, 0 mails"; meldingen bij Send As, wachten op TOPdesk, verzendlimiet of dagplafond; `noResponse`, `room`, `roomWarning`, `canSearchNew`), `PUT …/texts`, `POST …/mailpreview` en `POST …/testmail`. Tabbladen *Instellingen*, *Voorbeeld*, *Teksten*, *Verzending* en *Deelnemers*.
- **Niet getest tegen Exchange:** de foutcodes van een verzendlimiet. Niet getest: een campagne die weken loopt.

### 9.3 Volgen

- **Deelnemers** (`POST …/participants` met `state`, `search` en `page` in de body; `CampaignParticipants`, `ParticipantTable`): per persoon naam, gebruikersnaam, e-mailadres, dienst, middelen, stand met reden, uitgenodigd op, laatste mail en herinneringen; 50 per pagina; zoeken in .NET. **Niet gereageerd** staat op één plek, `CampaignFollowUp.NoResponse`: uitgenodigd, en de uiterste datum voorbij, of het maximum aan herinneringen verstuurd en één termijn sinds de laatste mail voorbij. Een deelnemer met een verwijderde dienst toont "(verwijderde dienst)".
- **Export** (`POST …/participants/export`, CSV of Excel): dezelfde rijen, `no-store`, hooguit 50.000 (422), bestandsnaam `deskslot-campagne-<id>-deelnemers`, auditregel `campaign.people-exported` zonder namen of zoekterm.
- **Nieuwe deelnemers zoeken** (`POST …/newpeople`, dan `…/newpeople/add` met `confirm`): alleen bij `Running` of `Paused`, vóór de uiterste datum, met het filter aan. `PreviewMode.Search` houdt in het geheugen wie nieuw is (`CampaignFollowUp.NewPeople`: geen deelnemer op TOPdesk-id of gebruikersnaam; een eerder afgevallen deelnemer telt apart en wordt nooit toegevoegd); `PreviewMode.Add` leest TOPdesk opnieuw en voegt in één transactie toe met `Waiting`. Auditregels `campaign.new-searched` en `campaign.people-added`.
- **Vooruitblik van de vrije plekken** (`CampaignRoom`, `BookingService.GetCampaignRoomAsync`): van vandaag plus *Minimaal dagen vooruit* tot de uiterste datum (niet verder dan het venster), per minuut op open dagen binnen de openingstijden en buiten de pauzes de plekken min de bezette intervallen van Geboekt en Verschenen, gedeeld door de gemiddelde duur plus marge (gewogen naar het aantal per dienst), naar beneden afgerond, als "ongeveer" (`CampaignFollowUpTexts.RoomText`, `RoomWarning`). Een nieuwe plek die de vrije plekken van een periode schat, gebruikt `CampaignRoom`.

### 9.4 Pauzeren, beëindigen, verwijderen en bewaren

- **Een beëindigde campagne verwijderen** (`POST …/ended/check`, `…/ended/delete` met de getypte naam; `CampaignStore.DeleteEndedAsync`, `CampaignRules.MayDeleteEnded` en `NameConfirmed`): in één transactie, eerst het schrijfslot (een update zonder inhoud), dan geweigerd zolang de werker een mail van de campagne geclaimd heeft (`LockedUntilUtc` na nu; 409 met `CampaignTexts.StillSending`, ook in de controle vooraf; een mail die alleen wacht telt niet), dan de mails, deelnemers, diensten en de campagne; de afspraken blijven. Auditregel `campaign.deleted` met de naam en de aantallen. De controle vooraf geeft ook `mailedToday`: een mail van de campagne die vandaag (tijdzone van de app) is gemaakt of verstuurd; dan waarschuwt de dialoog dat de regel "hooguit één mail per persoon per dag" die mails na het verwijderen niet meer ziet. Verwijderen blijft mogelijk. Een concept verwijderen: `POST …/delete`.
- **Bewaren:** de deelnemers en hun mails van een campagne die langer dan `RetentionOptions.CampaignMonths` (standaard 3, 1 tot en met 12, nooit langer dan de termijn van de afspraken) *Beëindigd* is, verwijdert de opschoontaak (11.3); de campagne blijft.

---

## 10. Balie, rapporten en exports

### 10.1 Het dagoverzicht en de PDF *Afspraken per dag*

- **Toegang:** de groep `/api/desk` met de policy `Desk` (baliemedewerkers en beheerders). Een SSO-baliemedewerker heeft die rechten onder dezelfde voorwaarden als een SSO-beheerder (5.5). Pagina **Afspraken** (`DAY_TXT`, `dayHtml`; API in `DeskApi`).
- **Dagoverzicht** (`GET /api/desk/day?date=…&services=…`; zonder datum vandaag, zonder diensten alle): `DayOverviewStore` leest bij elk verzoek vers, met één query voor de niet-geannuleerde afspraken van die dag met een left join op `CalendarSync` voor de markering ("nog niet in de agenda", "niet in de agenda: versturen mislukt"). De opbouw staat zonder database in `DayOverviewBuilder` (Core). Per afspraak (`DayEntry`) alleen tijd, naam, organisatie, dienst, middelen, status, markering en de knoppen (10.2, 10.3); nooit het e-mailadres. Daarnaast `today`, `tomorrow` en `nextWorkday` (berekend op de server). Een onbekende dienst of ongeldige datum geeft 400.
- **Grens van een jaar:** een dag die meer dan een jaar vóór vandaag ligt, toont niets (`DayReportRules.WithinRetention`), ongeacht de bewaartermijn; vanaf 31 dagen vóór die grens staat de vaste regel `ReportTexts.RetentionNote` op het scherm en in de PDF.
- **Gesloten dag:** een weekend, een gesloten dag of 0 plekken tijdens de hele openingstijd (`DayOverviewBuilder.ClosedDay`, met de reden van de afwijking); een gesloten dagdeel staat in het raster als "Gesloten".
- **De PDF** (`POST /api/desk/day/pdf` met `{ date, services }`; `DayReportPdf`): A4 liggend; kop met titel, afdrukmoment, de gekozen diensten en het logo; voettekst "Pagina X van Y". **Deel 1** per dienst een tabel met tijd, naam, organisatie, eventueel middelen, status met markering en een leeg vakje *Aanwezig* voor papier. **Deel 2** het dagraster op een nieuwe pagina: de rijen zijn de begintijden van de getoonde diensten (`SlotGenerator.Generate`), elk begin van een afspraak (ook op een oude tijd) en de pauzes; de kolommen de diensten (zes per tabel, met de tijdkolom en *Bezet* herhaald); per cel de namen van de afspraken die beginnen, en vóór die namen "↓ naam" voor een afspraak die in een eerdere rij begon en nog loopt (`GridRow.Continued`, cursief op `--tint`). *Bezet* telt alle afspraken van alle diensten die op dat moment lopen, tegenover de plekken. Pauzes en gesloten rijen grijs met tekst. De kopregel van elke tabel staat op elke pagina.
- **Niets bewaard:** de PDF wordt in het geheugen gemaakt en verstuurd met `Cache-Control: no-store` en de naam `afspraken-yyyy-MM-dd.pdf`. Hooguit 1000 afspraken per rapport (`DayReportRules.MaxAppointments`, anders 422 `TooManyAppointments`). Auditregel "rapport gemaakt" zonder namen; het tonen op het scherm geeft geen regel.
- **Lange namen**: op het scherm breekt een cel met naam of organisatie af (klasse `day-name`); in de PDF 10.6.
- **Een waarschuwing voor eerdere dagen** zonder registratie (`unrecorded`, `DayOverviewStore.UnrecordedDaysAsync`: Geboekt of Niet geregistreerd, vóór vandaag en binnen het jaar; hooguit 10 dagen als knop).

### 10.2 Aanwezigheid en opnieuw uitnodigen

**Overgangen** (`AttendanceRules`, Core; de server beslist, de knoppen komen als `actions` per afspraak uit `AttendanceRules.Actions`):

| Huidige status | Mag worden | Wanneer |
|---|---|---|
| Geboekt | Verschenen, Niet verschenen | Vanaf het begin van de afspraak |
| Niet geregistreerd | Verschenen, Niet verschenen | Altijd (correctie achteraf) |
| Verschenen | Niet verschenen, terugzetten | Altijd |
| Niet verschenen | Verschenen, terugzetten | Altijd |
| Geannuleerd, geanonimiseerd | Niets | |

*Terugzetten* geeft Geboekt, of Niet geregistreerd als dezelfde gebruiker voor die dienst al een andere Geboekt-afspraak heeft (de unieke index). Een afspraak buiten het jaar van het dagoverzicht of een onbekende id: 404; een andere weigering: 409 met `NotStarted`, `NotAllowed`, `Cancelled` of `Anonymous` (`AttendanceTexts`).

- **Uitvoering** (`BookingService.SetAttendanceAsync`, `MarkAllAttendedAsync`, onder het boekslot): `POST /api/desk/attendance` met `{ id, status }`; `POST /api/desk/attendance/all` met de ids van de getoonde rijen (hooguit 1000), alleen begonnen Geboekt-afspraken worden Verschenen. Dezelfde status opnieuw verandert niets. Niet verschijnen heeft geen gevolgen; de balie overrulet de toegangsregels nooit.
- **Opnieuw uitnodigen** (`POST /api/desk/invite`; `InvitationService`, `InvitationWorker`, `InvitationSignal`): na *Niet verschenen* vraagt het scherm het; een rij in `Invitations`, alleen voor een afspraak met *Niet verschenen* die het dagoverzicht toont, en alleen als e-mail kan (`InvitationRules.NotPossible`: EWS-URL, balie-postbus en webadres ingevuld). Hooguit één per afspraak (`AlreadyInvited`); een mislukte wordt bij een nieuwe vraag weer `Pending`. Geen eigen schakelaar en de agendakoppeling hoeft niet aan. De mail (`InvitationMail.Build`, standaardtekst `InvitationTexts.DefaultTemplate`) noemt alleen dienst en datum van de gemiste afspraak, met de link *Nieuwe afspraak maken*; onderwerp `[voorvoegsel]Nieuwe afspraak maken: {dienst}`. Staat de afspraak bij het versturen niet meer op *Niet verschenen*, dan vervalt de uitnodiging. De tekst op Agenda en e-mail › Opnieuw uitnodigen (`InvitationApi`, `InvitationSettings`, `Settings`-sleutel `invitation`).
- **Auditregels** met alleen de id van de afspraak, oud → nieuw en wie; nooit namen of adressen.

### 10.3 Annuleren door de balie

- **Regel** (`CancellationRules`): alleen Geboekt, nog niet begonnen, niet geanonimiseerd; de wijzigtermijn telt niet. Een verplichte reden van 1 tot en met 200 tekens (`CleanReason`: stuurtekens en regeleinden worden een spatie). `NoMail` beslist op het moment van annuleren of er een mail gaat: `Off` (de schakelaar), `MailNotConfigured` (geen EWS-URL of balie-postbus), anders wel; het webadres is niet nodig.
- **Annuleren** (`BookingService.CancelByDeskAsync`, onder het boekslot, één transactie): status Geannuleerd, `CancelledBy` = balie, de afzegging via de wachtrij van de agenda en een rij in `DeskCancellations` (`Pending`, of `Skipped` met een vaste zin). `POST /api/desk/cancel` met `{ id, reason }`, `POST /api/desk/cancel/all` met de getoonde ids (hooguit 1000; `NoneToCancel` als er niets kan) en `POST /api/desk/cancel/retry`. Auditregel `desk-cancel.cancelled` met alleen id's en wat er met de mail gebeurt; nooit de reden.
- **De mail** (`CancellationService`, `CancellationWorker`, `CancellationSignal`; `CancellationMail.Build` met `{reden}`): onderwerp `[voorvoegsel]Afspraak geannuleerd: {dienst} op {datum}`; zonder webadres zonder de zin met de link. Staat de schakelaar intussen uit, dan *Overgeslagen*. De tekst en de schakelaar (standaard aan) op Agenda en e-mail › Annuleren door de balie (`CancellationApi`).
- **Scherm:** **Annuleren** per afspraak, **Alle afspraken van deze dag annuleren** in de werkbalk, de reden in de dialoog, en het blok *Geannuleerd door de balie* onder de lijst met de reden, de stand van de mail en **Opnieuw proberen**.
- **Bewaren:** de reden blijft tot de anonimisering (11.3) of het verwijderen van de dienst.

### 10.4 Aanvullende rapporten

Pagina **Rapporten** voor balie en beheerders (`REP_TXT`, `ReportsApi`). `GET /api/desk/reports` geeft de standaardwaarden; vier knoppen maken elk een PDF met een POST. `PeriodReportStore` leest vers (`ReportRead`: het aantal en of het de grens van de afspraken was), de bouwers staan zonder database in Core (`PeriodReportBuilder`, met `WeekReport`, `ProgressRow` en `ConflictKind`), de PDF's maakt `PeriodReportPdf`. Per gebruiker alleen naam en organisatie.

| Rapport | Eindpunt | Inhoud |
|---|---|---|
| Weekoverzicht | `POST /api/desk/reports/week` met de maandag | Maandag tot en met vrijdag: per dag het aantal afspraken per dienst en de bezetting in procenten (per stap van vijf minuten binnen de openingstijden: lopende afspraken tegenover de plekken; een gesloten dag zonder percentage), met de afwijkingen onder de dag. Een weekkiezer (ISO-weeknummer; `PeriodReportRules.WeekNumber`, `ShiftWeek`, `WeekLabel`; het scherm rekent hetzelfde, een schermtest vergelijkt beide) |
| Bezetting en voortgang | `POST …/progress` met `{ from, to }` | Per dienst: Gereserveerd, Voorbij nog niet geregistreerd, Verschenen, Niet verschenen, Niet geregistreerd, Geannuleerd door de gebruiker, Geannuleerd door de balie en Verzet, met een totaalrij; standaard van de eerste tot en met de laatste afspraak |
| Niet verschenen | `POST …/noshow` met `{ from, to }` | Per afspraak met het aantal keer niet verschenen, de uitnodiging en of er sindsdien een afspraak voor die dienst is; standaard de laatste 30 dagen |
| Conflicten | `POST …/conflicts` | Geboekte, toekomstige afspraken op een dag die nu gesloten is, in een pauze, buiten de openingstijden of in een overboekt moment, met dezelfde regels als de rest (`SlotGenerator.TouchesBreak`, `WithinOpening`, `GetOverbookedStartsAsync`) |

- **Grenzen:** een periode van hooguit vijf jaar (anders 400 `BadPeriod`); de lijsten hooguit 1000 regels en de tellingen hooguit 50.000 afspraken (422 `TooManyRows` met het echte aantal en de grens, `PeriodReportTexts.Limit`). *Tot en met* vóór *Van* geeft dezelfde zin op scherm en server (`PeriodReversed`). Auditregel "rapport gemaakt" met rapport, periode en aantal; nooit namen. Bestandsnamen zonder persoonsgegevens (`weekoverzicht-<van>-tot-en-met-<tot>.pdf` enzovoort).
- **Niet in de rapporten:** blokkades in de agenda van de balie en "nog niet ingepland" (16).

### 10.5 Het dagrapport per e-mail

- **Instellingen** (`DayReportMailOptions`, `DayReportSettings`, `Settings`-sleutel `dayReport`; Agenda en e-mail › Dagrapport; `DayReportApi`): schakelaar (uit), ontvangers (hooguit 10, elk binnen de toegestane domeinen; `MailRecipients`, ook gebruikt door de meldingen), tijdstip (16:00), de dag (de volgende werkdag of vandaag), onderwerp (hooguit 150 tekens, standaard `[DeskSlot] Afspraken voor {dag} {datum}`) en tekst. De voorbeeldweergave gebruikt de dag van het volgende rapport en het echte aantal afspraken (`DayReportPreview`). Auditregel zonder adressen.
- **De mail** (`DayReportMail.Build`): één mail aan alle ontvangers met de PDF *Afspraken per dag* van die dag als bijlage, in het geheugen gemaakt; `{link}` gaat naar `/admin/`.
- **Planning** (`DayReportMailRules.Due`): op een werkdag (maandag tot en met vrijdag) vanaf het tijdstip tot het einde van de dag; de dag van het rapport is `DayReportRules.NextWorkday` (slaat weekend en gesloten dagen over) of vandaag. `DayReportWorker` kijkt elke minuut (de eerste keer een minuut na de start); na middernacht wordt een gemist rapport niet meer verstuurd. Het versturen doet `DayReportService`. Voorwaarde: EWS-URL, balie-postbus en webadres ingevuld; de agendakoppeling hoeft niet aan.
- **Eén keer per datum:** tabel `DayReports` met de datum als sleutel, geclaimd met een voorwaardelijke update. Op een gesloten dag of een dag zonder afspraken meteen *Niet verstuurd* met de reden. **Beperking:** een back-up die dezelfde dag na het tijdstip wordt teruggezet en van vóór het versturen is, laat het rapport nog een keer uitgaan; stopt de app precies tussen het versturen en het vastleggen, dan kan het ook twee keer uitgaan (bewust geaccepteerd).
- **Versturen** met `SendOnceAsync` (7.6); herhalen na 1, 5 en 15 minuten, na vier pogingen *Mislukt*; een blijvende fout (ook `ErrorSendAsDenied`) meteen. *Mislukt* geeft een reden in het blok, de auditregel en melding **1006**; 1900 na het volgende geslaagde rapport.
- **Nu mailen** (pagina Afspraken; `POST /api/desk/day/mail` met `{ date, address }`): de PDF van de gekozen dag naar één adres binnen de toegestane domeinen, direct, ook voor een gesloten of lege dag (de mail zegt dat dan). Geen rij in `DayReports`; auditregel zonder adres.

### 10.6 PDF-opmaak en het logo

- **Gedeelde opmaak** (`ReportPdfLayout`, PDFsharp en MigraDoc exact 6.2.4): A4 liggend, marges 1,5 cm, Liberation Sans (gewoon en vet) als ingebedde bron in `DeskSlot.Data.dll` via een eigen `IFontResolver` (`ReportFontResolver`), zodat PDFsharp nooit systeemlettertypen leest. De licentietekst van het lettertype gaat mee in de map `licenses`. Kleuren uit `tokens.css` (`ReportStyle`, `ReportColors`).
- **De kop** is een tabel zonder randen: de titel (13 pt vet, in een eigen kolom), een vaste tussenruimte van 0,6 cm en het afdrukmoment (rechts, 5,8 cm), met het logo daarnaast. `TitleLines` meet de titel met het ingebedde lettertype en maakt de bovenmarge per extra regel 0,55 cm groter. Een zin bij een lege periode (`ReportPdfLayout.Message`) is 9 pt met 6 pt ruimte eronder.
- **Namen in cellen:** `AddFitted` breekt een woord dat breder is dan de cel binnen de cel af (gemeten met het lettertype, bij voorkeur na een koppelteken); `AddShortened` zet een vervolgregel op één regel met "…". Een nieuwe tabelcel met een naam gebruikt `AddFitted`.
- **Logo** (`LogoRules`, `LogoSettings`, `Settings`-sleutel `logo`; Instellingen › Logo): PNG of JPEG, het type uit de eerste bytes, hooguit 512 KB, zijden van 16 tot en met 4000 pixels; daarna een proef-PDF met het logo. Geen SVG (een renderer is een nieuwe bibliotheek en een SVG kan scripts bevatten). Rechtsboven op elke pagina in hooguit 4 × 1,1 cm met dezelfde verhouding (`LogoRules.Fit`); zonder logo is de PDF als voorheen. Niet in de mails. `GET /api/admin/logo` (nooit de inhoud), `GET /api/admin/logo/image` (het voorbeeld, `no-store`), `POST /api/admin/logo` (base64 in de body) en `POST /api/admin/logo/remove`; auditregel met alleen de handeling, het type, de grootte en de afmetingen.

### 10.7 Overzicht en export

- **API** (alleen beheerders): `POST /api/admin/bookings/search` en `…/export` met in de body `all`, `from` en `to` (lokale datums, beide meegeteld), `services`, `statuses`, `search` (hooguit 100 tekens) en `page` of `format`. Gecontroleerd in `BookingRules.Parse`. Zoeken geeft 50 rijen per pagina met het totaal.
- **Gegevens** (`BookingsStore`): één query over `Reservations` met `Services`, `Users` (de gebruikersnaam) en `People` (het laatst bekende adres, anders dat van de boeking), gesorteerd op begin. De database filtert op periode, dienst en status; de zoekterm vergelijkt .NET met naam, adres en gebruikersnaam (`CurrentCultureIgnoreCase`, rij voor rij; `%` en `_` zijn geen jokertekens). Een geanonimiseerde afspraak heet "(geanonimiseerd)" en wordt door een zoekterm nooit gevonden.
- **Tabel** (`BookingTable`): Datum, Tijd, Dienst, Gebruikersnaam, Naam, E-mailadres, Organisatie, Status, Geannuleerd door (Gebruiker, Balie of Verzet, `BookingListTexts.CancelledByText`), Keer niet verschenen (per gebruikerssleutel het aantal *Niet verschenen*, `NoShowsAsync`), met de soort per kolom (`Kinds`). Datum en tijd in de tijdzone van de organisatie.
- **CSV** (`CsvWriter`): UTF-8 met BOM, puntkomma, CRLF, aanhalingstekens waar nodig; een waarde waarvan het eerste teken dat geen spatie is `=`, `+`, `-` of `@` is, of die met een tab of regeleinde begint, krijgt een apostrof ervoor (formule-injectie). Gestreamd.
- **Excel** (`XlsxWriter`, `DocumentFormat.OpenXml`): één werkblad met een vette, vastgezette kop met filter; datums en tijden als echte waarden, getallen als getal, de rest als tekst; een waarde die de CSV een apostrof geeft, krijgt de *quote prefix* van Excel; tekens die XML niet toestaat, vallen weg; kolombreedte op de inhoud (8 tot en met 60 tekens, `XlsxWriter.Widths`). In het geheugen gemaakt.
- **Grenzen:** hooguit 50.000 rijen (eerst geteld; anders 422 `TooManyRows`), `no-store`, bestandsnaam `deskslot-afspraken-<van>-<tot>` of `-alle`, auditregel "afspraken geëxporteerd" met periode, diensten, statussen, "met zoekterm" zonder de term, het aantal en het formaat.

### 10.8 De auditlog

- **Opslag met sleutels**: elke regel komt van `Audit.Add(db, wie, AuditEvent)`. `Action` is een Engelse sleutel `gebied.gebeurtenis` (`AuditKeys`), `Details` de parameters als JSON (`AuditEvent`, met `AuditChanges` voor gewijzigde velden), `Who` een naam of een vaste sleutel `~system`, `~commandline`, `~sso` of `~unknown` (een naam die met `~` begint, krijgt een extra `~`; `AuditWho`). De Nederlandse tekst maakt de server pas bij het tonen (`AuditView`, met per gebied een bestand `AuditTexts.<Gebied>.cs` met sleutels, fabrieksmethoden in `AuditEvents` en teksten). Regels van vóór de sleutels worden getoond zoals ze zijn; een regel die niet te tonen is, toont de opgeslagen waarden met één waarschuwing per verzoek. Nooit wachtwoorden, geheimen, opmerkingen van uitzonderingen, redenen van de balie of e-mailadressen van ontvangers.
- **Gebieden** (`AuditSearchRules.Groups`, op het eerste deel van de sleutel):

  | Gebied | Voorvoegsels van de sleutel |
  |---|---|
  | Inloggen en sessies | `login`, `session`, `password`, `account` |
  | SSO en gebruikers | `sso`, `user`, `access` |
  | Instellingen en regels | `settings`, `ip`, `rules` |
  | Diensten en toegang | `service`, `exception` |
  | Afspraken en aanwezigheid | `booking`, `attendance`, `desk-cancel` |
  | Agenda en e-mail | `calendar`, `reminder`, `invitation`, `dayreport`, `alert` |
  | TOPdesk | `topdesk` |
  | Campagnes | `campaign` |
  | Rapporten en export | `report`, `bookings`, `auditlog` |
  | Onderhoud | `backup`, `retention` |
  | Startpagina, mededeling en logo | `startpage`, `announcement`, `logo` |

  *Oudere regels* zijn de regels zonder sleutel. Een nieuwe sleutel moet een gebied hebben (`AuditSearchTests`), een tekst (`AuditKeyTests`) en een fabrieksmethode.
- **Doorzoeken** (`POST /api/admin/auditlog/search`; `AuditLogApi`, `AuditLogStore`, `AuditSearchRules`): standaard de laatste 30 dagen, nieuwste eerst, 50 per pagina; filters op periode, soort, wie (vaste waarden, die ook het oude Nederlandse woord vinden, en *Naam bevat*) en een zoekterm in de getoonde tekst. De database filtert op periode, soort en vaste wie; *Naam bevat* en de zoekterm vergelijkt .NET in porties van 500. De kolom **Gebruiker** (de gebruikersnaam met de korte id, voor de sleutels in `UserIdKeys`) en de kolom **Afspraak** (dienst, datum en tijd zonder naam; bij meer afspraken op één dag de dag met het aantal) met één query per portie.
- **Export** (`…/export`, `AuditTable` met CSV en Excel): hooguit 50.000 regels (422), `no-store`, bestandsnaam `deskslot-auditlog-<van>-<tot>`, auditregel `auditlog.exported` zonder zoekterm of naam.

### 10.9 Het gegevensoverzicht

- **Eén bron** (`DataInventory`, Core): de verwerkingen (categorieën, betrokkenen, doel, herkomst, wie het ziet, ontvangers, bewaartermijn, opruimen, de tabellen en kolommen en de technische bron), de tabellen zonder persoonsgegevens, de beveiligingsmaatregelen, *Door de organisatie in te vullen* en *Wat de applicatie (nog) niet kan*. De termijnen komen uit de instellingen (`InventoryValues`).
- **Pagina** `GET /api/admin/privacy` (`PrivacyApi`): leest alleen instellingen, nooit gegevens uit de tabellen. **Afdrukken** met een printopmaak in `site.css` (tabellen binnen de pagina, de lichte kleuren ook vanuit een donker scherm).
- **Document:** `dotnet run --project tools/MakePdf` schrijft `docs/GEGEVENSOVERZICHT.md` met de standaardwaarden en de PDF.
- **Bewaakt door** `DataInventoryTests`: elke tabel en kolom van het EF-model staat er precies één keer in, het document is actueel en er staan geen echte gegevens in. Een gewijzigde werking zonder nieuwe kolom bewaakt de test niet.

---

## 11. Achtergrondtaken

### 11.1 Overzicht

Alle taken zijn een `BackgroundService` in hetzelfde proces, buiten het boekslot. De webtests halen ze weg waar dat moet (`AppFactory`), `tools/Screenshots` ook.

| Taak | Klasse | Wanneer | Doet |
|---|---|---|---|
| Wachtrij van de agenda | `CalendarSyncWorker` | Direct na een wijziging, verder elke minuut | Afspraken naar Exchange (7.3); melding 1004 |
| Herinneringen | `ReminderWorker` | Elke minuut, eerste ronde na een minuut | 7.7 |
| Opnieuw uitnodigen | `InvitationWorker` | Direct na de vraag, verder elke minuut | 10.2 |
| Annuleren door de balie | `CancellationWorker` | Direct na een annulering, verder elke minuut | 10.3 |
| Dagrapport | `DayReportWorker` | Elke minuut, eerste ronde na een minuut | 10.5 |
| Campagnes | `CampaignWorker` | Elke minuut, eerste ronde na 45 seconden | 9.2 |
| Meldingen per e-mail | `AlertWorker` | Bij een nieuwe melding of herhaalpoging | 14.7 |
| Verlopen uitzonderingen | `PersonalAccessExpiryWorker` | Bij de start en elk uur | 6.2 |
| Gezondheid | `HealthWorker` | Elke minuut | Melding 1003 (14.5) |
| TOPdesk | `TopdeskMonitor` | Elke minuut, alleen met het filter aan | 8.4 |
| Back-up | `BackupWorker` | Dagelijks (01:30), inhaalslag na 2 minuten | 11.4 |
| Opschonen | `RetentionWorker` | Dagelijks (02:30) als het aan staat, inhaalslag na 3 minuten | 11.3 |

Verlopen holds hebben geen eigen taak: ze tellen nergens mee, een nieuwe hold van dezelfde gebruiker verwijdert de oude, en de opschoontaak ruimt ze op. Onder IIS draaien de taken alleen door zonder bezoekers met `AlwaysRunning`, een idle-timeout van 0 en `preloadEnabled` (14.1). Een statuspagina voor alle taken bestaat niet (16).

### 11.2 Eén slot voor onderhoud

`MaintenanceGate` (`DeskSlot.Data/Backups`) zorgt dat de back-up, de opschoontaak en de mailrondes (`MaintenanceTask.Reminders`: herinneringen, uitnodigingen, annuleringen, het dagrapport en de campagnes) nooit tegelijk lopen. Wie het slot bezet aantreft, wacht niet maar probeert het later (een ronde de volgende minuut, de back-up en het opschonen na 30 seconden); op het scherm geeft **Nu back-up maken** of **Nu uitvoeren** dan 409 met de reden.

### 11.3 De opschoontaak voor de bewaartermijn

- **Opbouw**: de regels in Core (`Retention.cs`: `RetentionOptions`, `RetentionRules`, `RetentionCounts`), de taak in `DeskSlot.Data/Retention` (`RetentionSelection` met de queries, `RetentionService`, `RetentionSettings`, `RetentionWorker`), de API in `RetentionApi`, de teksten in `RetentionTexts` en `RET_TXT`. Alleen EF Core.
- **Termijnen:** afspraken en de gegevens eromheen standaard 12 maanden, de auditlog een eigen termijn (standaard 12), beide 3 tot en met 60 maanden; de deelnemers van campagnes 1 tot en met 12 maanden na *Beëindigd* (standaard 3, nooit langer dan de termijn van de afspraken). De grens is strikt ouder dan nu min de termijn, in UTC.

| Gegevens | Wat de taak doet | Voorwaarde |
|---|---|---|
| `Reservations` | **Anonimiseren:** `Sam`, naam, e-mail, organisatie en middelen leeg, `TokenHash` een nieuwe willekeurige waarde; dienst, tijden, status en `CancelledBy` blijven. Een verstreken Geboekt-afspraak wordt eerst Niet geregistreerd. De rij in `DeskCancellations` (met de reden) gaat weg | Het einde langer dan de termijn geleden |
| `Holds` | Verwijderen | Verlopen |
| `CalendarSync` | Verwijderen als `Synced`, `Failed` of `NotNeeded`; `Pending` blijft en wordt apart geteld | De afspraak langer dan de termijn geleden afgelopen |
| `People` | Verwijderen | Geen afspraak, aanmelding of opzoeking binnen de termijn |
| `Users` met `UserIdentities` | Verwijderen (eerst de identiteiten) | Rol `User`, niet geblokkeerd, geen persoonlijke uitzondering, geen afspraak die nog niet is geanonimiseerd (einde binnen de termijn of in de toekomst, elke status; dezelfde grens als `People`), eerste en laatste aanmelding langer dan de termijn geleden |
| `AuditLog` | Verwijderen | Ouder dan de termijn van de auditlog |
| `CampaignPeople` met `CampaignMails` | Verwijderen (eerst de mails); de campagne blijft | De campagne langer dan de campagnetermijn *Beëindigd* |
| `PersonalAccess`, `LocalUsers`, `Services`, `Settings`, de back-ups | Nooit | |

- **Voorbeeld = uitvoering:** het voorbeeld telt dezelfde queries die de run in porties van 500 afwerkt, elk in een eigen transactie (bij SQLite met het schrijfslot vanaf het begin); geen query hangt af van een eerdere stap. Een verwijdering past de selectie in de transactie opnieuw toe. Een tweede run doet niets meer.
- **Planning:** standaard **uit**, ook buiten Development; standaard 02:30, met een inhaalslag 3 minuten na de start voor een gemist gepland moment. Nooit tegelijk met een back-up (`MaintenanceGate`).
- **Beheer** (Instellingen › Bewaartermijn; `GET`/`PUT /api/admin/retention`, `GET …/preview`, `POST …/run` met `confirm: true`): *Automatisch opruimen*, tijdstip, de termijnen, **Voorbeeld** en **Nu uitvoeren** (pas na een voorbeeld, met een bevestiging). De laatste run en de volgende staan in het blok (`retentionStatus`).
- **Audit:** per run één regel met alleen aantallen per soort. Mislukken: wat klaar is, blijft klaar; een Nederlandse zin op het scherm; melding **1002** alleen bij de automatische run.
- **Gevolgen:** een geanonimiseerde afspraak blijft in het dagoverzicht en de PDF als "(geanonimiseerd)" en telt mee. Een verwijderde gebruiker wordt bij een volgende SSO-aanmelding opnieuw aangemaakt met een nieuwe interne id. Wat de taak opruimt, blijft in de back-ups tot die verlopen, en in Exchange.

### 11.4 De dagelijkse back-up

- **Opbouw**: `BackupWorker` en `BackupService` (`DeskSlot.Data/Backups`); het SQLite-deel achter `IDatabaseBackup` (`SqliteDatabaseBackup`), de vrije ruimte achter `IDiskSpace`, de map achter `IBackupFolder` (`FileSystemBackupFolder`); de regels in `Backups.cs` (`BackupOptions`, `BackupRules`, `BackupFiles`, `BackupSchedule`), de teksten in `BackupTexts` en `BKP_TXT`.
- **Planning:** standaard 01:30 in de tijdzone van de app (02:00 bestaat bij de overgang naar zomertijd niet), met een inhaalslag 2 minuten na de start als er geen geslaagde back-up is, de laatste ouder is dan 24 uur of een gepland moment is gemist. Een mislukte automatische back-up wordt tot drie keer opnieuw geprobeerd met een uur ertussen (`MaxRetries`, `RetryInterval`), nooit na het volgende geplande moment. Beginwaarde: aan, maar uit in Development.
- **Een run:** de database bestaat; de app kan in `backup` schrijven (`WriteCheck`); een achtergebleven eigen `.tmp` gaat weg; vrije ruimte minstens twee keer de database (bestand plus WAL) en altijd 50 MB (een netwerkpad zonder bekende ruimte: geen controle); `VACUUM INTO` naar `app-daily-yyyyMMdd-HHmmss.db.tmp`; controle (alleen-lezen openen, `PRAGMA integrity_check`, dezelfde tabellen, per tabel hetzelfde aantal rijen binnen 100 of 10%); pas dan hernoemen (een bezette naam schuift naar de eerstvolgende vrije seconde); daarna opruimen. Mislukt een stap, dan gaat de tijdelijke kopie weg.
- **Opruimen**, alleen na een geslaagde back-up en alleen bestanden direct in `backup` met een naam die precies aan een patroon voldoet (de leeftijd uit de naam):

  | Soort | Naam | Gemaakt door | Bewaard (standaard, instelbaar) |
  |---|---|---|---|
  | Dagelijks | `app-daily-yyyyMMdd-HHmmss.db` | De back-up | 14 dagen (1 tot en met 90) |
  | Vóór een migratie | `app-before-migration-yyyyMMdd-HHmmss.db` | De app bij een migratie | 30 dagen (1 tot en met 365) |
  | Vóór een update | `app-before-update-yyyyMMdd-HHmmss.db` met `-wal` en `-shm` | Het uitrolscript bij `-Update` | 30 dagen (dezelfde termijn) |

  De nieuwste dagelijkse back-up wordt nooit verwijderd. Andere bestanden in `backup` raakt de app nooit aan.
- **Een map die niet leesbaar of niet schrijfbaar is:** elke plek die de map leest, vangt de fout op; de lijst is dan leeg met de reden en de rest van het blok werkt. Leesbaar niet, schrijfbaar wel: de back-up wordt gemaakt en er wordt niets opgeruimd.
- **Beheer** (Instellingen › Back-up; `GET`/`PUT /api/admin/backup`, `POST …/run` **Nu back-up maken**): aan of uit, tijdstip, de twee termijnen, de laatste uitkomst, het volgende moment, een wachtende herhaalpoging en de nieuwste 10 back-ups (naam, datum, grootte). Een waarschuwing als de laatste geslaagde back-up ouder is dan 36 uur of de back-up uit staat buiten Development. **Geen download:** een kopie bevat alle persoonsgegevens. Antwoorden: 422 met de foutcode `Backup` en de reden bij een afgehandelde mislukking, 409 bij een lopende run, 500 met een Nederlandse melding bij iets onverwachts.
- **Audit en meldingen:** "back-up gemaakt" per geslaagde run; "back-up mislukt" pas na de herhaalpogingen (of direct bij **Nu back-up maken**), hooguit één per dag; melding **1001** na de laatste herhaalpoging; de ruwe tekst van Windows alleen in het log.
- **Niet in de back-up van de app:** de map `keys` en de serverback-up van de organisatie (14.4).

---

## 12. Beheer en configuratie

### 12.1 Configuratie en het portaal

- **In configuratie en omgeving staan alleen opstartwaarden:** de database-verbinding (`ConnectionStrings:Default`, optioneel), de omgeving (`ASPNETCORE_ENVIRONMENT`; IIS zet hem niet, zonder waarde is het `Production`), de poort of binding, het logniveau en `AllowedHosts`. Het logniveau van `Microsoft.EntityFrameworkCore` staat op Warning (geen SQL-opdrachten in het log); bij een commando wordt dat afgedwongen.
- **Alles anders staat in het portaal** (3.3), met een auditregel en direct effect; ook de SSO-koppeling, de EWS-URL en de balie-postbus. Geheimen staan nooit in een bestand (5.8).
- **Beginwaarden:** bij de eerste start legt `EnsureStoredAsync` regels en instellingen eenmalig vast, met een auditregel: uit `appsettings.json` als daar bij een oudere installatie nog `Scheduling` of `LocalLogin` staat, anders neutrale waarden uit de code (de tijdzone van de server, organisatienaam "Reserveringssysteem", een pauze van 12:30 tot 13:00). Daarna is de database leidend en wordt het bestand genegeerd. De `Oidc:*`-configuratie is beginwaarde zolang de pagina SSO leeg is (5.6).

### 12.2 Startpagina en mededeling

- **Startpagina** (`StartPageSettings`, `StartPageApi`, `Settings`-sleutel `startPage`; pagina Startpagina, tabbladen Mededeling, Teksten en Vorige versies): titel, ondertitel en toelichting met de editor, opgeschoond met `RichText` (HtmlSanitizer, een lijst van toegestane opmaak), met een voorbeeldweergave, de neutrale standaardtekst (`StartPageText.Standard`) en de huidige tekst plus 10 vorige versies (`POST /api/admin/start-page/restore/{number}`, `/default`, `/preview`). De gebruikerspagina en het voorbeeld gebruiken `js/startpage.js`.
- **Mededeling** (`AnnouncementOptions`, `AnnouncementRules`, `AnnouncementSettings`, `AnnouncementApi`; `Settings`-sleutel `announcement`): een schermbrede banner boven de kopbalk van de gebruikerspagina en de pagina's van `Sso.WritePage`, niet in het beheer. Niveaus `Info`, `Warning`, `Outage` (op het scherm "Info:", "Waarschuwing:", "Storing:"; `role="status"` bij Info, anders `role="alert"`), kleuren als tokens `--nt-*` (licht en donker, minstens 4,5:1). Platte tekst, hooguit 300 tekens na het opschonen (teksten in `AnnouncementTexts`), alleen met `textContent` getoond; *Tonen vanaf* en *Tonen tot en met* (beide dagen meegeteld, in de tijdzone van de app). `GET /api/announcement` is openbaar (buiten `/api`, eigen limiet): 200 met alleen `level` en `text`, of 204; `no-store`. `Notice.start` haalt hem bij het laden en elke 5 minuten op en vult de banner alleen als hij verandert. Beheer met `GET`/`PUT /api/admin/announcement`, auditregel met de gewijzigde velden.

### 12.3 Organisatie, tijdzone en webadres van de app

Op de pagina Instellingen, tabblad Algemeen (`SettingsApi`, `PortalSettings`, `PortalOptionsValidator`, `SETTINGS_TXT`; `GET`/`PUT /api/admin/settings`):

- **Organisatienaam** (kopbalk, paginatitel, kop van de mails; `GET /api/organization`) en **tijdzone** (`scheduling`).
- **Webadres van de app** (`PortalOptions.AppUrl`): alleen `https`, een hostnaam met een punt, geen IP-adres, gebruikersnaam, pad, `?` of `#` (`AppUrlRules`); opgeslagen als `https://<host>/`. **Eén bron:** `IAppUrlProvider`, een verplichte parameter van de diensten die mails maken; leeg = de alinea met de link valt weg. `AppUrlRules.HostMismatch` waarschuwt (`appUrlWarning`, `role="status"`) als het adres niet de hostnaam is waarop het beheer is geopend; `appUrlEmpty` bij een leeg adres. Een oudere installatie met het adres bij de agenda: `PortalSettings.MoveAppUrlFromCalendarAsync` verplaatst het bij de start eenmalig, met de auditregel `settings.app-url-moved`. Hetzelfde adres hoort ook als redirect-URI bij de SSO-aanbieder en als binding in IIS (één vaste hostnaam).
- **Lokale login en IP-ranges** (5.2, 5.5) en het blok **Versie** (14.3).
- **Favicon** (`Favicon` in Core, `FaviconProvider` en `FaviconApi`): `GET /favicon.svg`, openbaar en buiten `/api`, het icoon `general` uit `icons.js` in `--pri` uit `tokens.css` (licht, en donker met `@media (prefers-color-scheme: dark)` in het SVG), bij het starten één keer gemaakt; `image/svg+xml`, `no-cache` met een `ETag` uit de inhoud (304), limiet `favicon-per-address`. Elke pagina (ook `Sso.WritePage`) heeft `<link rel="icon" href="/favicon.svg" type="image/svg+xml">`.

### 12.4 De opdrachtregel

Alle commando's staan in `CommandLine.cs` en in de README (de test `Readme_lists_exactly_the_same_commands` houdt ze gelijk). Ze tonen eerst het gebruikte databasebestand, voeren de migraties uit zoals de app en werken ook terwijl de site draait. Een onbekend argument dat met `--` begint, stopt met afsluitcode 1; ASP.NET-opties (`--urls`, `--environment`) en configuratie (`--Sectie:Sleutel=…`) mogen.

| Commando | Wat |
|---|---|
| `--create-admin <naam>` | Maakt een beheerder of zet het wachtwoord opnieuw (de app vraagt het; verplichte wijziging bij de eerste aanmelding; een nieuwe beveiligingsstempel; een account met een andere rol wordt beheerder, met een auditregel). Weigert met omgeleide invoer. Zonder naam: de gebruiksregel |
| `--reset-ip-restriction` | IP-ranges op `0.0.0.0` en lokale login aan, met een auditregel (bron opdrachtregel) |
| `--set-ip-restriction <ranges>` | De IP-beperking met dezelfde controle als de pagina Instellingen; weigert `0.0.0.0`; een auditregel als hij verandert |
| `--show-ip-restriction` | Toont de beperking; afsluitcode 0 met beperking, 2 zonder |
| `--help`, `-h` | De lijst |

Teksten in `CommandLine`, `IpRestrictionTexts` en `StartupText`.

---

## 13. Beveiliging

### 13.1 Beveiligingskoppen, caching en de CSP

- **Koppen** (`SecurityHeaders`, alle waarden op één plek): op elk antwoord `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY`, `Permissions-Policy` (camera, microfoon, locatie, betalen en USB uit), `Cross-Origin-Opener-Policy` en `Cross-Origin-Resource-Policy: same-origin`; op `/api/*` `Cache-Control: no-store`. Buiten Development over https HSTS met `max-age=2592000` (30 dagen), zonder `includeSubDomains` en `preload` (niet voor `localhost`). Kestrel stuurt geen `Server`-kop; onder IIS haalt `web.config` `Server` en `X-Powered-By` weg.
- **Pagina's en scripts**: `VersionedPages` serveert elk `.html`-bestand in `wwwroot` met `Cache-Control: no-cache`, `text/html` en een `ETag` uit de inhoud zoals verstuurd (een 304 alleen bij een passende `If-None-Match`), en zet achter elke verwijzing naar een eigen `.js`- of `.css`-bestand `?v=<versie>`, de hash van de inhoud (`AssetVersions.Version`: de eerste 8 bytes van SHA-256, base64url). Een bestand dat met de huidige `?v=` wordt gevraagd, krijgt `Cache-Control: public, max-age=31536000, immutable` (`SecurityHeaders.VersionedCacheControl`); zonder of met een andere `?v=` de gewone caching. De pagina's van `Sso.WritePage` krijgen dezelfde versies. Geen eigen script of stijl laadt zelf een ander bestand (`AssetVersionTests`). Na een update is de cache legen niet nodig.
- **CSP, afgedwongen**: `Content-Security-Policy` met `default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self'; font-src 'self'; connect-src 'self'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'; form-action 'self'; report-uri /api/csp-report`, zonder `unsafe-inline` en `unsafe-eval`. Het beleid staat op één plek in Core (`ContentSecurity.Policy`, `PreviewPolicy`, `ReportPath`, `HeaderName`), zodat de app en de schermtests hetzelfde gebruiken. Geen `report-to` (met `report-to` in het beleid negeert Edge `report-uri`); de kop `Reporting-Endpoints` staat klaar. Geen schakelaar: terug gaat met het vorige pakket. De downloads gaan via `fetch`, een `blob:`-adres en een link met `download`; het aanmelden met SSO via een link en een omleiding.
- **Meldpunt** `POST /api/csp-report` (zonder aanmelding, de enige schrijfactie zonder de CSRF-kopregel; `CspReportApi`, `CspReportParser`, `CspReportLog`): `application/csp-report` en `application/reports+json`, hooguit 8 KB (anders 413), andere typen 415, ongeldig 400, anders 204. Bewaart alleen de regel, wat werd tegengehouden (`inline`, `eval` of schema plus host) en de pagina als vaste naam; nooit IP-adres, gebruiker, cookies of volledige adressen. Hooguit 100 verschillende meldingen in het geheugen, elke combinatie hooguit één keer per uur als waarschuwing in het log ("CSP-melding (tegengehouden door de browser): …").
- **Plakken in de editor:** Quill leest onder een beleid met `style-src` `node.style` niet; een eigen matcher (`pastedStyleMatcher`, `pastedStyleFormats` in `admin.js`) leest het `style`-attribuut en zet alleen vet, cursief en onderstreept, precies wat de server houdt. Kleuren, lettertypen, grootte en afbeeldingen vallen bewust weg. `CspPasteTests` plakt nagemaakte HTML van Word en Google Docs.
- **Geen inline stijlen of scripts** in `wwwroot` (`InlineStyleTests`; de enige uitzondering is een tabelfunctie in `quill.js` die de app niet gebruikt). HTML in de pagina alleen met `esc()`: `HtmlSinkTests` laat elke toewijzing aan `innerHTML` of `outerHTML` en elke `insertAdjacentHTML` alleen toe met een vaste tekst, `esc()` of `encodeURIComponent()`, een getal, een functie van een korte lijst, of een regel `// html-safe: <reden>` die ook in de test staat. `HtmlBuildTests` beoordeelt ook elke `${…}` in de templates die HTML opbouwen: door `esc()`, een getal, een vaste tekst, HTML van een opbouwfunctie (naam op `Html`) of een geneste template; een adres in `href`, `src` of `action` met een vast begin of door `localUrl()` (alleen een pad van de app, anders `#`); geen `on…`- of `style`-attribuut met een waarde; een uitzondering als `${/* html-safe: <reden> */ …}` en in de lijst van de test (drie: de door de server opgeschoonde tekst van de startpagina en de instructies, en de inhoud van de editor).

### 13.2 CSRF

`CsrfProtection`: elk wijzigend verzoek naar `/api` (POST, PUT, DELETE, PATCH), ook inloggen, moet de kopregel `X-DeskSlot-Request: 1` hebben. Stuurt de browser `Origin`, dan moet die exact deze site zijn; stuurt hij `Sec-Fetch-Site`, dan moet die `same-origin` zijn (`same-site` niet: andere sites onder hetzelfde domein gelden als same-site). Anders 403 `CsrfCheckFailed`, vóór het aanmelden en het lezen van de inhoud, zonder auditregel. Uitzondering: `POST /api/csp-report`. De schermen zetten de kopregel op één plek (`api()` in `app.js` en `admin.js`); een nieuwe `fetch` gaat via `api()`. Geen antiforgery-tokens: geen HTML-formulieren, alleen JSON, en de app geeft nooit CORS-toestemming. Elke schrijfactie staat onder `/api`. Zoekteksten staan nooit in het adres maar in de body (`AddressParameterTests` faalt bij een nieuwe parameter in een adres die niet is beoordeeld).

### 13.3 Limieten

**Grootte van een verzoek**: elk verzoek hooguit 2 MB, op één plek (`RequestSizeLimit.MaxBytes`): Kestrel, IIS in-process (`IISServerOptions`) en een middleware die bij een grotere `Content-Length` 413 `TooLarge` geeft (zonder `Content-Length` stopt de server met lezen bij de grens). `web.config` heeft dezelfde waarde in `requestLimits` (`maxAllowedContentLength`); een test houdt ze gelijk. Onder IIS weigert IIS zelf een verzoek boven de grens met een `Content-Length` al vóór de app, in de stap Request Filtering (geen JSON): IIS 10 op Windows Server 2025 geeft 413.1, oudere versies van IIS kunnen 404.13 geven; daarom controleert `api()` in het beheer de grootte vóór het versturen (`MAX_REQUEST_BYTES`, gelijk gehouden door een test) en toont dezelfde zin als bij 413. Het grootste echte verzoek is een dienst met de meeste toegangsregels (ongeveer 0,9 MB JSON), dan het logo (ongeveer 0,7 MB). Inloggen en het wachtwoord wijzigen houden 4 KB (5.2).

Met de rate limiter van ASP.NET Core; alle limieten staan in één tabel in `RateLimits.cs` (`Rules`), per minuut, in het geheugen (na een herstart leeg). `RateLimitValuesTests` legt de waarden vast. Een nieuw eindpunt in de groep `/api` valt vanzelf onder het plafond per adres en de limiet per aangemelde gebruiker; een wijzigend eindpunt krijgt ook een eigen limiet met `.Limit(...)`.

| Limiet | Telt per | Per minuut | Eindpunten |
|---|---|---|---|
| `login-per-address` | adres (glijdend), vóór de IP-beperking | 60 | `POST /api/auth/login` |
| `login-per-account-and-address` | gebruikersnaam en adres (glijdend), na de IP-beperking | 10 | idem |
| `login-per-account` | gebruikersnaam (glijdend), na de IP-beperking | 20 | idem |
| `login-total` | alles samen, na de IP-beperking | 100 | idem |
| `password-per-user` | beheerder | 5 | `POST /api/auth/password` |
| `hold-per-user` | gebruiker | 30 | `POST /api/hold` |
| `booking-per-user` | gebruiker | 10 | `POST /api/book`, annuleren |
| `lookup-per-user` | gebruiker | 120 | `GET /api/availability`, `/api/slots` |
| `user-api-per-user` | aangemelde gebruiker (zonder gebruiker geen limiet) | 600 | de groep `/api` |
| `user-api-per-address` | adres | 20.000 | de groep `/api` |
| `sso-login-per-address` | adres (glijdend) | 2000 | `/sso/login` en `/signin-oidc` samen |
| `announcement-per-address` | adres (glijdend) | 3000 | `GET /api/announcement` |
| `favicon-per-address` | adres (glijdend) | 3000 | `GET /favicon.svg` |
| `health-per-address` | adres | 60 | `GET /health` |
| `csp-report-per-address` | adres | 20 | `POST /api/csp-report` |
| `csp-report-total` | alles samen | 200 | idem |
| `report-pdf-per-user` | baliemedewerker of beheerder | 6 | `POST /api/desk/day/pdf` |
| `reports-per-user` | baliemedewerker of beheerder | 12 | de vier rapporten samen |
| `attendance-per-user` | baliemedewerker of beheerder | 120 | `POST /api/desk/attendance`, `/attendance/all` |
| `invite-per-user` | baliemedewerker of beheerder | 30 | `POST /api/desk/invite` |
| `desk-cancel-per-user` | baliemedewerker of beheerder | 30 | `POST /api/desk/cancel`, `/cancel/retry` |
| `desk-cancel-all-per-user` | baliemedewerker of beheerder | 3 | `POST /api/desk/cancel/all` |
| `dayreport-mail-per-user` | baliemedewerker of beheerder | 3 | `POST /api/desk/day/mail` |
| `calendar-test-per-admin` | beheerder | 10 | `POST /api/admin/calendar/test` |
| `calendar-retry-per-admin` | beheerder | 30 | `POST /api/admin/calendar/retry/{id}` |
| `appointment-preview-per-admin` | beheerder | 20 | `POST /api/admin/calendar/preview` |
| `reminder-preview-per-admin` | beheerder | 20 | `POST /api/admin/calendar/reminders/preview` |
| `reminder-test-per-admin` | beheerder | 3 | `POST /api/admin/calendar/reminders/test` |
| `reminder-retry-per-admin` | beheerder | 30 | `POST /api/admin/calendar/reminders/retry/{id}` |
| `invitation-preview-per-admin` | beheerder | 20 | `POST /api/admin/calendar/invitation/preview` |
| `cancellation-preview-per-admin` | beheerder | 20 | `POST /api/admin/calendar/cancellation/preview` |
| `dayreport-preview-per-admin` | beheerder | 20 | `POST /api/admin/calendar/dayreport/preview` |
| `alert-test-per-admin` | beheerder | 3 | `POST /api/admin/calendar/alerts/test` |
| `sso-test-per-admin` | beheerder | 10 | `POST /api/admin/sso/test` |
| `topdesk-test-per-admin` | beheerder | 10 | `POST /api/admin/topdesk/test` |
| `topdesk-usertest-per-admin` | beheerder | 10 | `POST /api/admin/topdesk/usertest` |
| `topdesk-templates-per-admin` | beheerder | 20 | `GET /api/admin/topdesk/templates` |
| `campaign-save-per-admin` | beheerder | 20 | campagne opslaan, teksten, een concept verwijderen, `…/ended/check` |
| `campaign-preview-per-admin` | beheerder | 3 | `POST …/preview`, `…/newpeople` |
| `campaign-send-per-admin` | beheerder | 10 | starten, pauzeren, hervatten, beëindigen, `…/newpeople/add` |
| `campaign-mail-preview-per-admin` | beheerder | 20 | `POST …/mailpreview` |
| `campaign-test-per-admin` | beheerder | 3 | `POST …/testmail` |
| `campaign-export-per-admin` | beheerder | 6 | `POST …/participants/export` |
| `campaign-delete-per-admin` | beheerder | 5 | `POST …/ended/delete` |
| `bookings-export-per-admin` | beheerder | 6 | `POST /api/admin/bookings/export` |
| `auditlog-export-per-admin` | beheerder | 6 | `POST /api/admin/auditlog/export` |
| `backup-run-per-admin` | beheerder | 3 | `POST /api/admin/backup/run` |
| `retention-preview-per-admin` | beheerder | 10 | `GET /api/admin/retention/preview` |
| `retention-run-per-admin` | beheerder | 3 | `POST /api/admin/retention/run` |
| `logo-per-admin` | beheerder | 10 | `POST /api/admin/logo`, `/logo/remove` |
| `service-delete-check-per-admin` | beheerder | 20 | `POST /api/admin/services/{id}/delete/check` |
| `service-delete-per-admin` | beheerder | 5 | `POST /api/admin/services/{id}/delete` |

- **De sleutels:** een gebruiker is de interne id of de testnaam; een beheerder of baliemedewerker `UserSession.AdminKey` (`sso-id:<id>` of `local:<naam>`); een adres is `LocalAuth.ClientIp` (geen `X-Forwarded-For`; `127.0.0.1` zonder uitzondering). Een glijdend venster heeft zes stappen van 10 seconden.
- **Reden van "per gebruiker" met een ruim plafond per adres:** achter de ZTNA-firewall ziet de app voor alle gebruikers één adres. 20.000 per minuut is genoeg voor 2000 gebruikers met elk een volledige boekflow; `user-api-per-user` voorkomt dat één gebruiker met een lus het gedeelde plafond opmaakt. Vóór de aanmelding is er geen gebruiker, dus de SSO-route telt per adres. De limieten per gebruikersnaam bij lokaal inloggen voorkomen dat één persoon de noodtoegang voor iedereen dichthoudt. Daarom tellen zij en de limiet van alle adressen samen alleen pogingen vanaf een adres binnen de IP-beperking, en telt een poging die één ervan weigert bij geen andere; alleen `login-per-address` komt vóór de IP-beperking, zodat een adres daarbuiten de instellingen niet onbeperkt laat lezen.
- **Boven een limiet:** 429 met `Retry-After: 60` en `TooManyRequests`; de schermen tonen een zin in gewone taal; de SSO-route geeft een HTML-pagina. Per limiet hooguit één samenvattende waarschuwing per minuut in het log (`RateLimitLog`, categorie `DeskSlot.RateLimits`). De testkopregel met de limiet die weigerde, voegt alleen het testproject toe (`RateLimits.RejectedBy`).

### 13.4 Rollen per eindpunt

`EndpointAccessTests` somt alle eindpunten op uit de routering (`EndpointDataSource`) en heeft per eindpunt een uitdrukkelijke keuze: openbaar, gebruiker, beheersessie, balie of beheerder (Bijlage A). Een eindpunt zonder keuze, of een keuze voor een eindpunt dat niet meer bestaat, laat de test falen. De keuze wordt gecontroleerd tegen de autorisatie in de code (`IAuthorizeData`) en, in `EndpointBehaviourTests` in Production, tegen het gedrag: zonder sessie geeft elk niet-openbaar eindpunt 401, en elke schrijfactie zonder de kopregel 403 `CsrfCheckFailed` (behalve het CSP-meldpunt). Een webtest stuurt elk eindpunt van `/api/admin` als baliemedewerker en verwacht overal 403. De gebruikers-API's geven 401 zonder gebruiker; annuleren en wijzigen alleen voor een eigen afspraak.

### 13.5 Invoer, uitvoer en persoonsgegevens

- **Opgemaakte tekst** gaat altijd door `RichText` (HtmlSanitizer met een lijst van toegestane tags, attributen en adressen, `https` en `mailto`), bij opslaan en bij tonen. De mededeling is platte tekst met `textContent`.
- **XML** van Exchange zonder DTD, zonder resolver en begrensd (7.1); **JSON** van TOPdesk begrensd op 1 MB en een diepte van 32 (8.1).
- **Exports** met bescherming tegen formules (10.7). **Zip-pakketten** worden vóór het uitpakken op onveilige namen gecontroleerd (14.2).
- **Geen ruwe foutteksten** van Windows, het netwerk of Exchange in de database, de auditlog of op het scherm (7.1); de backup-meldingen en TOPdesk-meldingen ook niet.
- **Logs:** geen wachtwoorden, geheimen, tokens of claimwaarden; EF Core op Warning. Meldingen in het Windows-logboek laten alles weg wat geen vaste tekst, getal of korte naam is (`OperationalEvents.Message`).
- **Minimale persoonsgegevens** en de bewaartermijn: zie het gegevensoverzicht (10.9) en de opschoontaak (11.3). Back-ups bevatten ook persoonsgegevens (11.4).

### 13.6 Onderdelen van derden en geen internet

- Alle pakketten hebben een exacte versie in het projectbestand en in `packages.lock.json` (in Git); publiceren gebeurt met `RestoreLockedMode`. PDFsharp en MigraDoc blijven op 6.2.4 (`Pdfsharp_stays_at_the_last_mit_version`). Elke bibliotheek staat met licentie en doel in `THIRD-PARTY.md`; de controle op kwetsbaarheden in `docs/ONDERHOUD-EN-BEVEILIGING.md`.
- Geen CDN, webfonts, telemetrie of updatecontrole (`OfflineTests`); de CSP met `'self'` laat de browser dat ook afdwingen. De netwerkcode staat op vaste plekken (2.5).

---

## 14. Installatie, updates en bewaking

### 14.1 Server en IIS

- **Onderdelen:** Windows Server met IIS en de ASP.NET Core Hosting Bundle (in-process, ANCM V2) en de module *Application Initialization*. *Directory Browsing* hoort niet aan te staan.
- **Mappen:** een programmamap met `data` (de database, `backup` en `keys`) en `logs`, of een aparte datamap met een absoluut pad in `appsettings.Production.json` (voorbeeld in `docs/appsettings.Production.example.json`). Programmamap, datamap en logmap zonder overerving; Administrators en SYSTEM volledig; de app-poolidentiteit lezen en uitvoeren op de programmamap en wijzigen op data en logs; niemand anders (geen Users). De commando's werken daardoor alleen als administrator.
- **App pool:** *No Managed Code*, identiteit het serviceaccount (een domeinaccount of gMSA), `startMode = AlwaysRunning`, idle-timeout 0, `disallowOverlappingRotation` aan en `maxProcesses` 1; de site met `preloadEnabled`. Alleen een https-binding met SNI op de hostnaam, geen http-binding. Over http (behalve `localhost`) werkt inloggen niet door de `Secure`-cookies.
- **Niet getest:** een gMSA als identiteit en het gedrag van de achtergrondtaken over vele uren onder IIS.

### 14.2 Het uitrolscript

`tools/Deploy`: `Publish-DeskSlot.ps1` (ontwikkel-pc), `Install-DeskSlot.ps1` (server), `DeskSlot.Deploy.psm1` (de testbare logica) en `tests/Deploy.Tests.ps1` (in `dotnet test` via `DeployScriptTests`). Windows PowerShell 5.1, UTF-8 met BOM, zonder extra modules: IIS via `Microsoft.Web.Administration.dll`, verder `icacls`, `robocopy`, `curl.exe` en `Get-WinEvent`. Geen internet.

- **Pakket** (`Publish-DeskSlot.ps1`): stopt bij een vuile werkboom, een draaiende app, rode tests of een externe verwijzing; publiceert met de lockbestanden; maakt `deskslot-<versie>-<korte commit>.zip` met `manifest.json` (product, versie, pakketnaam, commit, datum, doelruntime, de geteste runtime, het aantal bestanden) en een `.sha256`-bestand (zip en scripts); controleert de versie van de gebouwde DLL en weigert een zip met een database, sleutels, user-secrets, instellingen van een omgeving, geheimen of testbestanden (`Test-PackageZip`). Het ADFS-script gaat mee in de zip en ernaast; het voorbeeld van het instellingenbestand (`instellingen.voorbeeld.psd1`) staat ook naast de zip, met zijn controlesom.
- **Installeren:** eerst de controlesom (of `-ExpectedSha256`), het manifest, onveilige namen in het zip-bestand (`Find-UnsafeEntryNames`: een begin met `\` of `/`, een dubbele punt, een mapnaam van alleen punten) en de versie van de Hosting Bundle (minstens de geteste runtime); dan uitpakken en controleren. Daarna mappen, rechten (`ConvertFrom-IcaclsOutput`, `Compare-FolderRights`; elke rechtenopdracht via `Test-RightsTarget`), app pool, site, de gebeurtenisbron (`Install-EventSource`), de IP-beperking (`--set-ip-restriction`, een bestaande blijft staan) en de eerste beheerder (`--create-admin`; het wachtwoord vraagt de app, hooguit drie pogingen, `Get-AdminAttemptOutcome`). Herhaalbaar: alleen een verschil komt als stap in de lijst.
- **Uitvoer**: eerst alle controles en vragen, dan een koptekst (wat, de versies met de commit, de site, het logbestand), *Controles vooraf*, de lijst met alleen echte wijzigingen en één vraag `Doorgaan? (J/N)` (alleen J of j). Elke stap op één regel met OK, LET OP, OVERGESLAGEN of MISLUKT (het woord altijd erbij, in kleur) en hooguit een paar regels eronder; details alleen in het logbestand; één eindregel *Resultaat*. Nooit een Engelse vraag van PowerShell (`$ConfirmPreference = 'None'`, geen `ShouldProcess`). `-WhatIf` in een eigen vlag, `-Confirm` per stap, `-Yes` (en `-Confirm:$false`) zonder vraag; zonder interactieve sessie en zonder `-Yes` een melding (`Test-CanAsk`). `-SettingsFile` leest een `.psd1`-bestand met dezelfde namen als de parameters (een waarde op de opdrachtregel gaat voor). `PositionalBinding = $false`. Het hoofddeel is `Invoke-Main`, zodat de tests een hele run kunnen draaien. Een nieuwe stap is een `New-Step` met een titel in de module en een `OnFailure`.
- **`-Verify`** (`Get-VerifyResults`): twintig controles, onder meer de bestanden, rechten, app pool, binding, het https-verzoek met `curl.exe --resolve` naar `127.0.0.1`, *Beveiligingskoppen* (de koppen van datzelfde antwoord met `Test-SecurityHeaders`, met de exacte waarden van `SecurityHeaders.Always` in de module, gelijk gehouden door `DeployHeaderListTests`; geen report-only, geen `Server` of `X-Powered-By`), *Gezondheid* (`/health`), *Gebeurtenisbron*, de IP-beperking (`--show-ip-restriction`) en *Directory browsing* (aan: MISLUKT; uit met de rol geïnstalleerd: LET OP). Afsluitcode 2 als een controle mislukt, 0 bij alleen LET OP. Installeren en `-Update` eindigen met deze controles.
- **`-Update`:** app pool stoppen, een kopie van de programmamap naar `<programmamap>-vorige`, een kopie van de database (`app-before-update-…` met `-wal` en `-shm`), de nieuwe bestanden erover (data, keys, logs en `appsettings.Production.json` blijven), starten, wachten tot `/health` `ok` geeft, en de controles. Gelijke bestanden (`Get-ChangedPackageFiles`): "Er is niets te wijzigen." Werkt het, dan mag de kopie weg; anders toont het script de terugweg.
- **`-Remove`** verwijdert de site en de app pool, nooit gegevens; de gebeurtenisbron blijft. **`-CheckPackage`** toont alleen het pakket.
- **Niet getest:** een MISLUKT midden in een stap (alleen de tests); in `dotnet test` worden de IIS-stappen alleen nagebootst (op Windows Server 2025 zijn ze getest, TECHNISCHE-NASLAG 8.6a); `tools/Deploy/tests/Test-LocalIis.ps1` doet die proef op een eigen pc.

### 14.3 Versies en releases

- **Versie**: alleen in `Directory.Build.props` (nu 0.2.1). `AppVersion` (Core) leest de versie en de commit uit de *informational version*; het blok **Versie** op Instellingen › Algemeen toont ze met de .NET-runtime, alleen voor beheerders. Melding 1100 noemt ze bij de start.
- **Releases** (`tools/Release/New-Release.ps1`, `DeskSlot.Release.psm1`): alleen een geteste versie uit `main`, op opdracht van de gebruiker. Eerst de controles (gh aangemeld, werkmap schoon, op `main` gelijk aan `origin/main`, de tag bestaat nog niet, de versie hoger dan de vorige, de notities met *Nieuw*, *Getest* en *Niet getest*), dan het pakket, een samenvatting, en pas na het letterlijk intypen van de versie een annotated tag en `gh release create` met de bestanden uit het `.sha256`-bestand (`Get-ReleaseFileNames`). `-Opruimen -InProductie` bewaart de laatste 5 en de versie in productie (tags blijven). Geen GitHub Actions. Getest met een nagebootste gh (`ReleaseScriptTests`).

### 14.4 Herstel

App pool stoppen, de huidige `app.db` met `app.db-wal` en `app.db-shm` samen opzij zetten, de kopie als `app.db` terugzetten en starten (TECHNISCHE-NASLAG 8.9). Een kopie van vóór een migratie of update vraagt ook de vorige programmaversie, of de app voert de migraties opnieuw uit. De app zet de journaalmodus bij de start terug op WAL (3.1). `keys` hoort bij de serverback-up, samen met `data`. Na een herstel moeten SSO-gebruikers met rechten opnieuw aanmelden (de inactiviteit staat in het geheugen); een gebruiker die zich pas na de back-up aanmeldde, bestaat in de kopie niet. Mails die na de back-up zijn verstuurd (herinneringen, campagnemails, het dagrapport van dezelfde dag) kunnen opnieuw uitgaan; de schakelaars komen met de database terug, dus uitzetten vóór het herstel helpt niet (TECHNISCHE-NASLAG 8.9). De opschoontaak ruimt bij de volgende run opnieuw op wat te oud is. Versleuteling van schijf en serverback-up is aan de organisatie (handleiding A).

### 14.5 Gezondheid

`GET /health`: buiten `/api`, zonder aanmelding, alleen `ok` (200) of `fout` (503) als platte tekst met `no-store`, zonder versie of namen. Niet ok is alleen een database die niet te lezen of te schrijven is, of een datamap die niet beschrijfbaar is (`HealthRules.Decide`, de controles in `HealthProbe` achter `IHealthProbe`). `HealthMonitor` onthoudt de uitkomst 10 seconden (één controle tegelijk), `HealthWorker` controleert elke minuut, zodat melding 1003 ook komt als niemand `/health` vraagt. Een mislukte back-up, de agenda, SSO of TOPdesk maken `/health` niet rood; die gaan via het logboek.

### 14.6 Het Windows-logboek

Vaste meldingen in het logboek *Toepassing*, bron `DeskSlot` (tabel `OperationalEvents` in Core):

| Nummer | Soort | Wanneer |
|---|---|---|
| 1001 | Fout | De automatische back-up is mislukt, ook na de herhaalpogingen |
| 1002 | Fout | De automatische opschoontaak is mislukt |
| 1003 | Fout | De database is niet te lezen of te schrijven, of de datamap niet beschrijfbaar |
| 1004 | Waarschuwing | De agendakoppeling staat aan en er wachten al 4 uur afspraken zonder dat iets is gelukt (met de aantallen) |
| 1005 | Waarschuwing | Herinneringen wachten: geen Send As (met het aantal) |
| 1006 | Fout | Het dagrapport van een datum is niet verstuurd (datum en soort fout) |
| 1007 | Waarschuwing | Een concept van het dagrapport of *Nu mailen* kon niet worden verwijderd; eenmalig, zonder herhaling en zonder 1900 |
| 1008 | Waarschuwing | TOPdesk gaf twee keer op rij geen bruikbaar antwoord (met de soort fout); gebruikers zien alle tegels en campagnemails wachten |
| 1009 | Waarschuwing | Een campagne is vanzelf gepauzeerd: geen Send As (met het aantal campagnes) |
| 1100 | Informatie | De app is gestart (versie en korte commit) |
| 1900 | Informatie | Herstel van een eerdere melding (het nummer en de duur staan erin) |

- **`ProblemTracker`** (Core): een melding bij het begin van een probleem, elke 4 uur opnieuw zolang het duurt (`OperationalEvents.Interval`), en 1900 als het over is; in het geheugen (na een herstart begint het opnieuw), met `TimeProvider`. De duur in 1900 telt voor 1004 en 1008 vanaf het begin van het probleem (`ProblemSince`), voor de andere vanaf de melding. `ProblemTracker.Note` geeft een eenmalige melding (1007). Getallen als hele zinnen (`CountedPhrase`, `Plural.Pick`).
- **Schrijven** (`IOperationalEventLog`, `WindowsEventLog` met `System.Diagnostics.EventLog` uit het gedeelde framework): alleen als de bron bestaat (eenmalig gelezen in het register); zonder bron, buiten Windows of na een fout niets meer, met één logregel. Elke melding gaat ook naar het gewone log. Het uitrolscript maakt de bron.
- **Niet getest buiten de tests:** 1001, 1002 en 1004 in een echt logboek.

### 14.7 Meldingen per e-mail

- **Bron**: `ProblemTracker` heeft een optionele waarnemer `IOperationalEventObserver`, die na het schrijven elke echte melding hoort (`OperationalNotice`: de melding, de fase `AlertPhase` Started, Repeated of Recovered, het begin, het moment en de argumenten), in een try/catch: een fout raakt de tracker en het logboek nooit. In de app is dat `AlertQueue`: een begrensde wachtrij in het geheugen (`Channel`, 50) die alleen soorten uit `AlertKinds` opneemt en nooit wacht (vol: weggooien met één logregel). Er is geen eigen telling of drempel.
- **Versturen** (`AlertService`, `AlertWorker`): één mail aan alle ontvangers met `SendOnceAsync` (marker `melding`), via de gedeelde teller per minuut; voorwaarde EWS-URL en balie-postbus (`AlertRules.CanSend`), de agendakoppeling hoeft niet aan. Mislukt: opnieuw na 1, 5 en 15 minuten, hooguit 4 pogingen (`AlertRules.MaxAttempts`); een nieuwere melding van dezelfde soort vervangt een al geprobeerde; daarna een log- en auditregel, geen gebeurtenisnummer.
- **De mail** (`AlertMail`, `AlertTexts`): het kader van de mails, het voorvoegsel van de herinneringen, sinds wanneer, de soort fout als zin (`AuditTexts.TopdeskTestReason`), het gevolg met het aantal lopende campagnes, bij herstel de duur, en een link naar `/admin/`.
- **Instellingen** (`AlertOptions`, `AlertSettings`, `Settings`-sleutel `alerts`; Agenda en e-mail › Meldingen; `AlertApi`): de schakelaar (uit), 1 tot en met 10 ontvangers (`MailRecipients`), per soort een vinkje (nu alleen *Storing van TOPdesk*, standaard aan; de soorten die uit staan worden bewaard), **Testmelding versturen** (ook met de schakelaar uit) en een status zonder adressen (in het geheugen). Auditsleutels `alert.*`. Een nieuwe soort is een rij in `AlertKinds` op het nummer van de melding, met de teksten in `AlertTexts`.
- **Niet getest buiten de tests:** de mail "Nog steeds een storing" na 4 uur.

---

## 15. Testen

**Drie projecten** (`dotnet test` in de projectmap; stop eerst de app, want `DeskSlot.WebTests` verwijst naar het webproject):

| Project | Wat | Hoe |
|---|---|---|
| `DeskSlot.Tests` | De regels in Core, de opslag met een SQLite-database per test, de EWS- en TOPdesk-laag op een nagebootste HTTP-laag en met de voorbeeldantwoorden, de PDF's (teruggelezen met `PdfText`), de scripts (`DeployScriptTests`, `AdfsScriptTests`, `ReleaseScriptTests`, `SiteScriptTests` starten Windows PowerShell 5.1) en de documentatie | xUnit |
| `DeskSlot.WebTests` | De hele app in het geheugen (`WebApplicationFactory`, `AppFactory`), met een tijdelijke map voor database, `backup` en `keys` per testklasse (het pad als omgevingsvariabele; een test controleert dat de ontwikkeldatabase nooit wordt geraakt), echte HTTP-verzoeken, de rollen per eindpunt, CSRF, limieten en de belastingtest. Een nagebootste SSO-aanbieder (`FakeIdentityProvider`) en klok. De tests draaien na elkaar | xUnit |
| `DeskSlot.UiTests` | De schermen in Microsoft Edge met de bestanden uit `wwwroot` en een nagebootste server; elke test leidt af van `UiTest`, opent de browser met `Ui.NewContextAsync` en serveert HTML met het echte beleid (`Ui.Headers`); een luisteraar op `securitypolicyviolation` laat de test falen bij een schending (`CspGuardTests`) | Playwright |

**Nagebootste onderdelen:** `FakeCalendarService` en `FakeExchange` (even streng als Exchange: `SendItem` zonder ChangeKey faalt; per stap te laten falen, een time-out te geven of de app te laten stoppen), een nagebootste adreslijst, `FakeIdentityProvider`, `FakeEventLog`, `DevTopdesk`. **Echte, geanonimiseerde voorbeeldantwoorden** in `tests/DeskSlot.Tests/Samples/Ews` en `Samples/Topdesk`, met een test die op echte gegevens controleert; de verzonnen antwoorden staan daar vermeld.

**Bewaking van het ontwerp door tests** (een greep):

| Test | Bewaakt |
|---|---|
| `EndpointAccessTests`, `EndpointBehaviourTests` | Elk eindpunt heeft een rol; zonder sessie 401; zonder kopregel 403 |
| `RateLimitValuesTests` | De waarden van de limieten |
| `DataInventoryTests` | Elke tabel en kolom staat in het gegevensoverzicht |
| `AuditKeyTests`, `AuditDisplayTests`, `AuditSearchTests` | Elke auditsleutel heeft een tekst, een gebied en een vaste weergave |
| `DependencyGuardTests` | De pakketten en waar netwerkcode staat |
| `OfflineTests` | Geen externe verwijzing in `wwwroot` |
| `InlineStyleTests`, `HtmlSinkTests`, `HtmlBuildTests`, `BrowserDialogTests`, `TimeFieldTests` | Geen inline stijl, alleen veilige HTML, geen browservensters, geen tijdveld van de browser |
| `ColourTokenTests`, `AnnouncementTokenTests`, `TokenContrastTests` | Kleuren alleen in `tokens.css`, voldoende contrast voor elk gebruikt paar (WCAG 2.1) |
| `AssetVersionTests` | De versies achter scripts en stijlen |
| `VisibleTextReferenceTests`, `UserTermTests`, `TripleLetterTests` | Geen interne verwijzingen in zichtbare teksten, de term *gebruiker*, tikfouten |
| `DocumentationTests`, `HandbookTests` | Geen stuurtekens of losse HTML in Markdown; de handleidingen |
| `The_model_has_no_changes_without_a_migration` | Een migratie bij elke modelwijziging |

**Belastingtest** (`LoadTests`, `DatabaseSizeTests`, `LoadTesting.cs`): de echte app in het geheugen met een tijdelijk databasebestand zoals in productie (WAL), een vaste klok en gebruikers met elk een testnaam, allemaal vanaf één adres. Scenario A (een schaarse dienst, 10 plekken), B (één actieve afspraak per gebruiker per dienst), C (gemengd verkeer met een controle op de database), D (twee diensten van verschillende duur) en de databasegrootte (5 jaar aan gegevens). De controles gaan over correctheid; de tijden zijn pessimistisch (client en server op dezelfde machine). De kleine variant draait altijd; de grote op verzoek met `DESKSLOT_LOAD_USERS` en `Category=Belasting`, de stap voor begintijden met `DESKSLOT_LOAD_STEP`. Ook op verzoek: `AuditLogSizeTests` (250.000 regels). De test toetst niet IIS, het netwerk of de ZTNA-firewall.

**Schermafbeeldingen en de site** (`tools/Screenshots`, alleen ontwikkeling): de echte app in het eigen proces (`WebApplicationFactory` met `UseKestrel` op `127.0.0.1`), Development, een tijdelijke map, geen achtergrondtaken, een vaste klok en de voorbeeldgegevens uit `ShowcaseData`; de afbeeldingen naar `artifacts/screenshots` en voor de handleidingen D en E naar `docs/images` (uitsneden hooguit 1366×1100, `Shots.HandbookCrops`); stopt bij een CSP-schending (`CspWatch`). Met `--videos` ook de video's en ondertitels voor de site, met `--serve` de site op `http://localhost:8080/`. `ShowcaseDataTests` en `SiteTests` controleren dat alleen voorbeeldgegevens worden gebruikt en dat de site uit `SiteContent.cs` komt.

**Niet automatisch te testen:** een echte SSO-aanbieder, Exchange en TOPdesk (alleen nagebootst of met voorbeeldantwoorden), IIS en Windows Server, het netwerk en de ZTNA-firewall, en schermlezers. Die onderdelen worden in een testomgeving met de hand getest; de uitrol-checklist staat in TECHNISCHE-NASLAG 8.6c.

---

## 16. Nog niet gebouwd

| Onderwerp | Stand |
|---|---|
| Blokkades uit de agenda van de balie lezen en de dagelijkse afstemming met de agenda | Gepland; het rapport Conflicten en de dagen houden er geen rekening mee |
| Microsoft Graph voor Exchange Online | Gepland als aparte koppeling achter `ICalendarService` en `IMailService`; nu alleen EWS on-premises |
| `FastConnect` voor EWS en SSO | Alleen TOPdesk en de TLS-stap van de testen gebruiken het |
| Een taalbestand en andere talen | Gepland; de teksten staan per onderdeel op één plek |
| Capaciteitsgroepen (meer tafels met eigen plekken) | Idee; nu delen alle diensten de plekken |
| Lokale accounts in het portaal (aanmaken, blokkeren, rol, TOTP) | Gepland; nu alleen `--create-admin`. De kolom `TotpSecret` is ongebruikt |
| Een lokaal account met de rol Baliemedewerker via het portaal | Gepland |
| Verplaatsen door de balie | Alleen op verzoek |
| Een tweede identiteit aan een gebruiker koppelen, gebruikers samenvoegen | Gepland bij een wissel van aanbieder |
| Een tweede factor voor SSO-gebruikers met rechten | Open |
| Lokale login uitzetten | De app weigert het; de lokale login blijft noodtoegang |
| Een diagnosepagina voor claims buiten Development | Gepland, alleen uitdrukkelijk en tijdelijk aan te zetten |
| Vertrouwde proxy's (`UseForwardedHeaders`) | Niet gebouwd; de app vertrouwt geen kopregels van buitenaf |
| Een statuspagina met alle taken en een regel over de status in het dagrapport | Gepland |
| "Nog niet ingepland" in *Bezetting en voortgang* | Gepland met TOPdesk |
| Een logo in de mails of op de gebruikerspagina, SVG | Niet gebouwd |
| Een wijzig-link met een token | Niet gebouwd; de link is een gewone link achter SSO. `Reservations.TokenHash` bestaat nog en wordt niet gebruikt |
| SQL Server naast SQLite | Alleen als een organisatie erom vraagt |
| Een begeleide eerste start (installatiewizard) | Idee |
| Toegankelijkheidstests met axe-core en een schermlezer | Gepland als laatste |
| Een export per persoon, verwijderen per persoon vóór de termijn, vastleggen wie gegevens inzag | Genoemd in het gegevensoverzicht als wat de app nog niet kan |


---

## Bijlage A. Alle eindpunten

Gemaakt uit de tabel van `EndpointAccessTests` (de rol per eindpunt) en de limieten uit `RateLimits.cs`. *Openbaar*: zonder aanmelding. *Gebruiker*: een SSO-sessie of in Development een testgebruiker. *Beheersessie*: elke beheer- of baliesessie. *Balie*: de policy `Desk`. *Beheerder*: de policy `Admin`. Elk eindpunt in de groep `/api` buiten `/api/desk` en `/api/admin` valt daarnaast onder `user-api-per-user` en `user-api-per-address`; `/sso/login` en `/signin-oidc` onder `sso-login-per-address` (13.3). `/api/dev/login` en `/dev/claims` bestaan alleen in Development. `/signin-oidc` is geen eindpunt: de handler van OpenID Connect handelt het af.

Aantal eindpunten: 143. Het verzoek van `POST /api/admin/users/search` heeft ook het veld `role` (5.5).

| Methode | Adres | Wie | Eigen limiet | Paragraaf |
|---|---|---|---|---|
| `GET` | `/api/admin/access` | Beheerder | – | 5.5 |
| `PUT` | `/api/admin/access` | Beheerder | – | 5.5 |
| `POST` | `/api/admin/access/check` | Beheerder | – | 6.1 |
| `POST` | `/api/admin/access/people/search` | Beheerder | – | 6.2 |
| `PUT` | `/api/admin/access/separator` | Beheerder | – | 6.1 |
| `GET` | `/api/admin/access/values` | Beheerder | – | 6.1 |
| `GET` | `/api/admin/announcement` | Beheerder | – | 12.2 |
| `PUT` | `/api/admin/announcement` | Beheerder | – | 12.2 |
| `POST` | `/api/admin/auditlog/export` | Beheerder | `auditlog-export-per-admin` | 10.8 |
| `POST` | `/api/admin/auditlog/search` | Beheerder | – | 10.8 |
| `GET` | `/api/admin/backup` | Beheerder | – | 11.4 |
| `PUT` | `/api/admin/backup` | Beheerder | – | 11.4 |
| `POST` | `/api/admin/backup/run` | Beheerder | `backup-run-per-admin` | 11.4 |
| `POST` | `/api/admin/bookings/export` | Beheerder | `bookings-export-per-admin` | 10.7 |
| `POST` | `/api/admin/bookings/search` | Beheerder | – | 10.7 |
| `GET` | `/api/admin/calendar` | Beheerder | – | 7.2 |
| `PUT` | `/api/admin/calendar` | Beheerder | – | 7.2 |
| `GET` | `/api/admin/calendar/alerts` | Beheerder | – | 14.7 |
| `PUT` | `/api/admin/calendar/alerts` | Beheerder | – | 14.7 |
| `POST` | `/api/admin/calendar/alerts/test` | Beheerder | `alert-test-per-admin` | 14.7 |
| `GET` | `/api/admin/calendar/cancellation` | Beheerder | – | 10.3 |
| `PUT` | `/api/admin/calendar/cancellation` | Beheerder | – | 10.3 |
| `POST` | `/api/admin/calendar/cancellation/preview` | Beheerder | `cancellation-preview-per-admin` | 10.3 |
| `GET` | `/api/admin/calendar/dayreport` | Beheerder | – | 10.5 |
| `PUT` | `/api/admin/calendar/dayreport` | Beheerder | – | 10.5 |
| `POST` | `/api/admin/calendar/dayreport/preview` | Beheerder | `dayreport-preview-per-admin` | 10.5 |
| `GET` | `/api/admin/calendar/invitation` | Beheerder | – | 10.2 |
| `PUT` | `/api/admin/calendar/invitation` | Beheerder | – | 10.2 |
| `POST` | `/api/admin/calendar/invitation/preview` | Beheerder | `invitation-preview-per-admin` | 10.2 |
| `POST` | `/api/admin/calendar/preview` | Beheerder | `appointment-preview-per-admin` | 7.5 |
| `GET` | `/api/admin/calendar/preview/{id}` | Beheerder | – | 7.5 |
| `GET` | `/api/admin/calendar/reminders` | Beheerder | – | 7.7 |
| `PUT` | `/api/admin/calendar/reminders` | Beheerder | – | 7.7 |
| `POST` | `/api/admin/calendar/reminders/preview` | Beheerder | `reminder-preview-per-admin` | 7.7 |
| `POST` | `/api/admin/calendar/reminders/retry/{id}` | Beheerder | `reminder-retry-per-admin` | 7.7 |
| `POST` | `/api/admin/calendar/reminders/test` | Beheerder | `reminder-test-per-admin` | 7.7 |
| `POST` | `/api/admin/calendar/retry/{id}` | Beheerder | `calendar-retry-per-admin` | 7.2 |
| `GET` | `/api/admin/calendar/status` | Beheerder | – | 7.2 |
| `POST` | `/api/admin/calendar/test` | Beheerder | `calendar-test-per-admin` | 7.2 |
| `GET` | `/api/admin/campaigns` | Beheerder | – | 9.1 |
| `POST` | `/api/admin/campaigns` | Beheerder | `campaign-save-per-admin` | 9.1 |
| `GET` | `/api/admin/campaigns/{id}` | Beheerder | – | 9.1 |
| `PUT` | `/api/admin/campaigns/{id}` | Beheerder | `campaign-save-per-admin` | 9.1 |
| `POST` | `/api/admin/campaigns/{id}/delete` | Beheerder | `campaign-save-per-admin` | 9.4 |
| `POST` | `/api/admin/campaigns/{id}/end` | Beheerder | `campaign-send-per-admin` | 9.2 |
| `POST` | `/api/admin/campaigns/{id}/ended/check` | Beheerder | `campaign-save-per-admin` | 9.4 |
| `POST` | `/api/admin/campaigns/{id}/ended/delete` | Beheerder | `campaign-delete-per-admin` | 9.4 |
| `POST` | `/api/admin/campaigns/{id}/mailpreview` | Beheerder | `campaign-mail-preview-per-admin` | 9.2 |
| `POST` | `/api/admin/campaigns/{id}/newpeople` | Beheerder | `campaign-preview-per-admin` | 9.1 |
| `POST` | `/api/admin/campaigns/{id}/newpeople/add` | Beheerder | `campaign-send-per-admin` | 9.2 |
| `POST` | `/api/admin/campaigns/{id}/participants` | Beheerder | – | 9.3 |
| `POST` | `/api/admin/campaigns/{id}/participants/export` | Beheerder | `campaign-export-per-admin` | 9.3 |
| `POST` | `/api/admin/campaigns/{id}/pause` | Beheerder | `campaign-send-per-admin` | 9.2 |
| `GET` | `/api/admin/campaigns/{id}/preview` | Beheerder | – | 9.1 |
| `POST` | `/api/admin/campaigns/{id}/preview` | Beheerder | `campaign-preview-per-admin` | 9.1 |
| `POST` | `/api/admin/campaigns/{id}/resume` | Beheerder | `campaign-send-per-admin` | 9.2 |
| `GET` | `/api/admin/campaigns/{id}/sending` | Beheerder | – | 9.2 |
| `POST` | `/api/admin/campaigns/{id}/start` | Beheerder | `campaign-send-per-admin` | 9.2 |
| `POST` | `/api/admin/campaigns/{id}/testmail` | Beheerder | `campaign-test-per-admin` | 9.2 |
| `PUT` | `/api/admin/campaigns/{id}/texts` | Beheerder | `campaign-save-per-admin` | 9.2 |
| `GET` | `/api/admin/logo` | Beheerder | – | 10.6 |
| `POST` | `/api/admin/logo` | Beheerder | `logo-per-admin` | 10.6 |
| `GET` | `/api/admin/logo/image` | Beheerder | – | 10.6 |
| `POST` | `/api/admin/logo/remove` | Beheerder | `logo-per-admin` | 10.6 |
| `GET` | `/api/admin/overbooked` | Beheerder | – | 4.3 |
| `GET` | `/api/admin/privacy` | Beheerder | – | 10.9 |
| `GET` | `/api/admin/retention` | Beheerder | – | 11.3 |
| `PUT` | `/api/admin/retention` | Beheerder | – | 11.3 |
| `GET` | `/api/admin/retention/preview` | Beheerder | `retention-preview-per-admin` | 11.3 |
| `POST` | `/api/admin/retention/run` | Beheerder | `retention-run-per-admin` | 11.3 |
| `GET` | `/api/admin/rules` | Beheerder | – | 4.3 |
| `PUT` | `/api/admin/rules` | Beheerder | – | 4.3 |
| `POST` | `/api/admin/rules/check` | Beheerder | – | 4.3 |
| `GET` | `/api/admin/services` | Beheerder | – | 4.1 |
| `POST` | `/api/admin/services` | Beheerder | – | 4.1 |
| `POST` | `/api/admin/services/order` | Beheerder | – | 4.1 |
| `PUT` | `/api/admin/services/{id}` | Beheerder | – | 4.1 |
| `GET` | `/api/admin/services/{id}/copy` | Beheerder | – | 4.1 |
| `POST` | `/api/admin/services/{id}/delete` | Beheerder | `service-delete-per-admin` | 4.1 |
| `POST` | `/api/admin/services/{id}/delete/check` | Beheerder | `service-delete-check-per-admin` | 4.1 |
| `GET` | `/api/admin/services/{id}/personal` | Beheerder | – | 6.2 |
| `POST` | `/api/admin/services/{id}/personal` | Beheerder | – | 6.2 |
| `PUT` | `/api/admin/services/{id}/personal/{pid}` | Beheerder | – | 6.2 |
| `POST` | `/api/admin/services/{id}/personal/{pid}/delete` | Beheerder | – | 6.2 |
| `GET` | `/api/admin/settings` | Beheerder | – | 12.3 |
| `PUT` | `/api/admin/settings` | Beheerder | – | 12.3 |
| `GET` | `/api/admin/sso` | Beheerder | – | 5.6 |
| `PUT` | `/api/admin/sso` | Beheerder | – | 5.6 |
| `POST` | `/api/admin/sso/secret/clear` | Beheerder | – | 5.6 |
| `POST` | `/api/admin/sso/test` | Beheerder | `sso-test-per-admin` | 5.6 |
| `GET` | `/api/admin/start-page` | Beheerder | – | 12.2 |
| `PUT` | `/api/admin/start-page` | Beheerder | – | 12.2 |
| `POST` | `/api/admin/start-page/default` | Beheerder | – | 12.2 |
| `POST` | `/api/admin/start-page/preview` | Beheerder | – | 12.2 |
| `POST` | `/api/admin/start-page/restore/{number}` | Beheerder | – | 12.2 |
| `GET` | `/api/admin/topdesk` | Beheerder | – | 8.1 |
| `PUT` | `/api/admin/topdesk` | Beheerder | – | 8.1 |
| `PUT` | `/api/admin/topdesk/filter` | Beheerder | – | 8.3 |
| `POST` | `/api/admin/topdesk/password/clear` | Beheerder | – | 8.1 |
| `GET` | `/api/admin/topdesk/templates` | Beheerder | `topdesk-templates-per-admin` | 8.3 |
| `POST` | `/api/admin/topdesk/test` | Beheerder | `topdesk-test-per-admin` | 8.2 |
| `POST` | `/api/admin/topdesk/usertest` | Beheerder | `topdesk-usertest-per-admin` | 8.3 |
| `POST` | `/api/admin/users/search` | Beheerder | – | 5.5 |
| `POST` | `/api/admin/users/{id}/block` | Beheerder | – | 5.5 |
| `PUT` | `/api/admin/users/{id}/role` | Beheerder | – | 5.5 |
| `POST` | `/api/admin/users/{id}/unblock` | Beheerder | – | 5.5 |
| `GET` | `/api/announcement` | Openbaar | `announcement-per-address` | 12.2 |
| `POST` | `/api/auth/login` | Openbaar | `login-*` (4) | 5.2 |
| `POST` | `/api/auth/logout` | Openbaar | – | 5.7 |
| `GET` | `/api/auth/me` | Beheersessie | – | 5.1 |
| `POST` | `/api/auth/password` | Beheersessie | `password-per-user` | 5.2 |
| `GET` | `/api/availability` | Gebruiker | `lookup-per-user` | 4.4 |
| `POST` | `/api/book` | Gebruiker | `booking-per-user` | 4.5 |
| `POST` | `/api/csp-report` | Openbaar | `csp-report-*` (2) | 13.1 |
| `POST` | `/api/desk/attendance` | Balie | `attendance-per-user` | 10.2 |
| `POST` | `/api/desk/attendance/all` | Balie | `attendance-per-user` | 10.2 |
| `POST` | `/api/desk/cancel` | Balie | `desk-cancel-per-user` | 10.3 |
| `POST` | `/api/desk/cancel/all` | Balie | `desk-cancel-all-per-user` | 10.3 |
| `POST` | `/api/desk/cancel/retry` | Balie | `desk-cancel-per-user` | 10.3 |
| `GET` | `/api/desk/day` | Balie | – | 10.1 |
| `POST` | `/api/desk/day/mail` | Balie | `dayreport-mail-per-user` | 10.5 |
| `POST` | `/api/desk/day/pdf` | Balie | `report-pdf-per-user` | 10.1 |
| `POST` | `/api/desk/invite` | Balie | `invite-per-user` | 10.2 |
| `GET` | `/api/desk/reports` | Balie | – | 10.4 |
| `POST` | `/api/desk/reports/conflicts` | Balie | `reports-per-user` | 10.4 |
| `POST` | `/api/desk/reports/noshow` | Balie | `reports-per-user` | 10.4 |
| `POST` | `/api/desk/reports/progress` | Balie | `reports-per-user` | 10.4 |
| `POST` | `/api/desk/reports/week` | Balie | `reports-per-user` | 10.4 |
| `GET` | `/api/dev/login` | Openbaar | – | 5.1 |
| `POST` | `/api/hold` | Gebruiker | `hold-per-user` | 4.5 |
| `GET` | `/api/me` | Gebruiker | – | 4.6 |
| `GET` | `/api/my-reservations` | Gebruiker | – | 4.6 |
| `GET` | `/api/organization` | Openbaar | – | 12.3 |
| `POST` | `/api/reservations/{id}/cancel` | Gebruiker | `booking-per-user` | 4.5 |
| `GET` | `/api/services` | Gebruiker | – | 4.6 |
| `GET` | `/api/sign-in-options` | Openbaar | – | 5.4 |
| `GET` | `/api/slots` | Gebruiker | `lookup-per-user` | 4.4 |
| `POST` | `/api/sso/logout` | Openbaar | – | 5.7 |
| `GET` | `/api/start-page` | Gebruiker | – | 4.6 |
| `GET` | `/dev/claims` | Openbaar | – | 5.3 |
| `GET` | `/favicon.svg` | Openbaar | `favicon-per-address` | 12.3 |
| `GET` | `/health` | Openbaar | `health-per-address` | 14.5 |
| `GET` | `/sso/login` | Openbaar | – | 5.3 |
| `GET` | `/sso/refused` | Openbaar | – | 5.3 |
