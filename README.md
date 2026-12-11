# DeskSlot

**Stand:** 10 december 2026

> **In English.** DeskSlot is a booking system for an IT service desk: during large replacement campaigns (for example hundreds of laptops and phones), users book a time slot at the desk themselves, and the appointment lands in the desk's Exchange calendar. It has a management portal for services, capacity, attendance, reports and invitation campaigns, and runs on Windows Server with IIS and SQLite, without internet access. The documentation and the screens are in Dutch for now. Tested: single sign-on with ADFS (OpenID Connect) and Exchange on-premises via EWS, on Windows Server 2025. Not tested: Entra ID. Not built: Exchange Online (Microsoft Graph). There has been no independent security review or penetration test yet.

## Wat het doet

- **Gebruikers** melden zich aan met SSO, kiezen op een startpagina met tegels een dienst, een dag en een tijd, en krijgen een uitnodiging in hun agenda. Wijzigen en annuleren kan zelf.
- **De balie** ziet de afspraken van de dag, legt de aanwezigheid vast, annuleert als het nodig is en drukt de PDF *Afspraken per dag* en andere rapporten af.
- **Beheerders** richten diensten, plekken, openingstijden en toegang in, koppelen SSO, Exchange en TOPdesk, en sturen uitnodigingscampagnes.
- De app draait op Windows Server met IIS en een SQLite-database, zonder internet.

## Documentatie

| Voor wie | Lees |
|---|---|
| Beheerders die installeren | [Handleiding installatie](docs/HANDLEIDING-INSTALLATIE.md) (A), [Netwerkbenodigheden](docs/NETWERKBENODIGHEDEN.md) (B) en [Handleiding inrichting en overdracht](docs/HANDLEIDING-INRICHTING-EN-OVERDRACHT.md) (C) |
| Het dagelijks werk | [Handleiding functioneel beheer](docs/HANDLEIDING-FUNCTIONEEL-BEHEER.md) (D) en [Handleiding balie](docs/HANDLEIDING-BALIE.md) (E) |
| De ADFS-beheerder | [Instructies ADFS](docs/INSTRUCTIES-ADFS.md) |
| De functionaris gegevensbescherming | [Gegevensoverzicht](docs/GEGEVENSOVERZICHT.md) |
| Wie de beveiliging beoordeelt | [Reviewgids](docs/REVIEWGIDS.md) en [SECURITY.md](SECURITY.md) |
| Ontwikkelaars | [Functioneel ontwerp](docs/FO-DeskSlot.md), [Technisch ontwerp](docs/TO-DeskSlot.md), [Technische naslag](docs/TECHNISCHE-NASLAG.md), [Onderhoud en beveiliging](docs/ONDERHOUD-EN-BEVEILIGING.md) en [THIRD-PARTY.md](THIRD-PARTY.md) |

De meeste documenten hebben ook een PDF-versie; de Technische naslag en Onderhoud en beveiliging niet.

## Snel starten voor ontwikkelaars

Je hebt de .NET SDK 10 nodig (zie de [Technische naslag](docs/TECHNISCHE-NASLAG.md), kopje 1). In de projectmap:

1. **Tests.** Stop eerst een draaiende app (Ctrl+C), anders geeft `dotnet test` de fout "file is locked". Je moet drie regels `Passed!` zien.
   ```
   dotnet test
   ```
2. **Een beheerder maken.** Het wachtwoord wordt gevraagd (minstens 14 tekens) en moet je bij de eerste login wijzigen.
   ```
   dotnet run --project src/DeskSlot.Web -- --create-admin jouwnaam
   ```
3. **Starten.**
   ```
   dotnet run --project src/DeskSlot.Web
   ```
   Open http://localhost:5080 (de gebruikerspagina) of http://localhost:5080/admin/ (het beheer). De app luistert ook op https://localhost:5443, nodig voor SSO; vertrouw dan eenmalig het ontwikkelcertificaat met `dotnet dev-certs https --trust`.
4. **Een dienst aanzetten.** Een nieuwe database krijgt zes voorbeelddiensten die nog niet actief zijn. Zet er een op **Actief** op de pagina **Diensten** van het beheer voordat je een afspraak probeert.

Meer, zoals testgebruikers zonder SSO, een migratie toevoegen en de PDF's maken: [Technische naslag](docs/TECHNISCHE-NASLAG.md), kopje 7 en 9.

## Commando's

Commando's start je in `src\DeskSlot.Web` met `dotnet run -- <commando>` (op de server: `DeskSlot.Web.exe <commando>` in de map van de app). Zonder commando start de app.

| Commando | Wat het doet |
|---|---|
| `--create-admin <gebruikersnaam>` | Maakt een lokale beheerder aan of zet het wachtwoord opnieuw (een bestaand account met een andere rol wordt beheerder, met auditregel); het wachtwoord wordt gevraagd en moet bij de eerste login gewijzigd worden. |
| `--reset-ip-restriction` | Heft de IP-beperking voor lokaal inloggen op en zet lokale login aan, als je jezelf hebt buitengesloten. |
| `--set-ip-restriction <ranges>` | Stelt de IP-beperking voor lokaal inloggen in (bijv. 192.0.2.0/24; meerdere gescheiden door komma's), met dezelfde controle als de pagina Instellingen en een auditregel; voor de eerste inrichting (uitrolscript). |
| `--show-ip-restriction` | Toont de IP-beperking en of de pagina Instellingen waarschuwt dat er geen beperking is; wijzigt niets (afsluitcode 0 = beperking ingesteld, 2 = geen beperking). |
| `--help, -h` | Toont deze lijst met commando's. |

Een onbekend argument (bijvoorbeeld een typefout) start de app niet: je krijgt "Onbekend argument" met deze lijst, en afsluitcode 1. Een test houdt deze tabel gelijk aan `DeskSlot.Core/CommandLine.cs`.

**Jezelf buitengesloten?** Sluit een IP-range je eigen adres uit, dan zet `--reset-ip-restriction` op de server de beperking terug en lokale login aan, met een auditregel. Het werkt ook als de app draait (lokaal dan met `dotnet run --no-build -- …`) en toont welk databasebestand het gebruikt. Voluit, met de rechten die je nodig hebt: [Technische naslag](docs/TECHNISCHE-NASLAG.md), kopje 8.5.

## Nog niet gebouwd

Onder meer: lokale accounts beheren in het portaal (met TOTP), verplaatsen door de balie, blokkades uit de agenda van de balie, Exchange Online via Microsoft Graph en een andere schermtaal. De volledige lijst staat in het [functioneel ontwerp](docs/FO-DeskSlot.md), hoofdstuk 16.

## Licentie

De app valt onder de Apache License 2.0: zie [LICENSE](LICENSE). De naam van de rechthebbende en de onderdelen van derden staan in [NOTICE](NOTICE) en [THIRD-PARTY.md](THIRD-PARTY.md). Hoe je een beveiligingslek meldt, staat in [SECURITY.md](SECURITY.md).

Bijdragen (pull requests) worden voorlopig niet aangenomen; een melding van een lek wel, via [SECURITY.md](SECURITY.md).
