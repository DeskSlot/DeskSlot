# Onderdelen van derden (THIRD-PARTY)

Overzicht van alle onderdelen die DeskSlot gebruikt maar niet zelf schrijft, met exacte versie, licentie, doel en bron.

**Stand:** 10 december 2026. De versies hieronder zijn die van de lockbestanden; per onderdeel staat waar en wanneer de licentie is gecontroleerd. Geen bekende lekken (`dotnet list DeskSlot.slnx package --vulnerable --include-transitive`).

**Bijwerken:** bij elke nieuwe bibliotheek of versiewijziging, in dezelfde wijziging. Hoe je controleert: zie [docs/ONDERHOUD-EN-BEVEILIGING.md](docs/ONDERHOUD-EN-BEVEILIGING.md).

> **Vaste versies.** Alle pakketten worden met een exacte versie aangevraagd (geen jokertekens), en per project legt `packages.lock.json` (in Git) alle gebruikte versies vast, ook de indirecte. De kolom *Versie* toont daarom één getal: aangevraagd en gebruikt zijn gelijk; *(exact)* betekent dat het projectbestand de versie met haken vastzet (`[6.2.4]`), zodat ook een update van een ander pakket hem niet kan verhogen. Een versie verandert alleen bewust (zie [docs/ONDERHOUD-EN-BEVEILIGING.md](docs/ONDERHOUD-EN-BEVEILIGING.md), 1.3).

---

## 1. Meegeleverd in de applicatie

Deze onderdelen komen mee als de app op de server wordt gezet. Hun licentieteksten moeten bij een uitrol beschikbaar blijven (MIT, BSD en Apache vragen dat de licentie- en copyrightvermelding wordt meegegeven).

### 1.1 NuGet-pakketten, rechtstreeks aangevraagd

| Naam | Versie | Licentie | Doel | Bron |
|---|---|---|---|---|
| HtmlSanitizer | 9.2.1039 | MIT | Opschonen van de opgemaakte startpaginatekst op de server (`RichText.cs`) | [nuget.org](https://www.nuget.org/packages/HtmlSanitizer/9.2.1039), [github.com/mganss/HtmlSanitizer](https://github.com/mganss/HtmlSanitizer) |
| AngleSharp | 1.11.1 | MIT | HTML inlezen en bewerken, voor HtmlSanitizer (dat minstens 1.7.2 vraagt, zonder bovengrens); rechtstreeks aangevraagd in `DeskSlot.Core`, zodat de nieuwere versie bewust is gekozen | [nuget.org](https://www.nuget.org/packages/AngleSharp/1.11.1) |
| AngleSharp.Css | 1.6.0 | MIT | CSS inlezen (door HtmlSanitizer gebruikt om stijlen te weren); HtmlSanitizer vraagt minstens 1.0.2, AngleSharp.Css 1.6.0 vraagt AngleSharp 1.11.0 tot 2.0; rechtstreeks aangevraagd | [nuget.org](https://www.nuget.org/packages/AngleSharp.Css/1.6.0) |
| Microsoft.EntityFrameworkCore.Sqlite | 10.0.16 | MIT | Database-toegang (EF Core) met SQLite | [nuget.org](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Sqlite/10.0.16) |
| PDFsharp-MigraDoc | 6.2.4 (exact) | MIT | Het PDF-rapport "Afspraken per dag" opbouwen (tabellen, kop- en voettekst, paginanummers), in `DeskSlot.Data/Reports/DayReportPdf.cs` | [nuget.org](https://www.nuget.org/packages/PDFsharp-MigraDoc/6.2.4), [github.com/empira/PDFsharp](https://github.com/empira/PDFsharp/tree/v6.2.4) |
| PDFsharp | 6.2.4 (exact) | MIT | De PDF zelf schrijven (onder MigraDoc); ook rechtstreeks aangevraagd, zodat de versie nooit meeschuift | [nuget.org](https://www.nuget.org/packages/PDFsharp/6.2.4) |
| System.Security.Cryptography.Pkcs | 10.0.16 | MIT | Komt eigenlijk mee met PDFsharp (dat 8.0.1 vraagt); rechtstreeks aangevraagd omdat 8.0.1 bekende lekken heeft (CVE-2026-70162, CVE-2026-84008; opgelost in 10.0.13; nu 10.0.16). De app gebruikt het niet zelf (geen digitale handtekeningen) | [nuget.org](https://www.nuget.org/packages/System.Security.Cryptography.Pkcs/10.0.16) |
| Microsoft.AspNetCore.Authentication.OpenIdConnect | 10.0.16 | MIT | Aanmelden met OpenID Connect bij elke aanbieder (ADFS, Entra ID, Keycloak, ...), in `DeskSlot.Web` (`Sso.cs`). Hoort bij ASP.NET Core, maar zit niet in het gedeelde framework en is daarom een NuGet-pakket | [nuget.org](https://www.nuget.org/packages/Microsoft.AspNetCore.Authentication.OpenIdConnect/10.0.16) |
| Microsoft.IdentityModel.Protocols.OpenIdConnect | 8.25.0 | MIT | Het discovery-document en de berichten van OpenID Connect lezen en controleren. Komt mee met OpenIdConnect (dat 8.19.2 of hoger vraagt); rechtstreeks aangevraagd, zodat alle IdentityModel-pakketten op 8.25.0 staan | [nuget.org](https://www.nuget.org/packages/Microsoft.IdentityModel.Protocols.OpenIdConnect/8.25.0) |
| Microsoft.Bcl.Cryptography | 10.0.16 | MIT | Cryptografische hulpfuncties van .NET (voor oudere frameworks; onder .NET 10 levert het framework ze grotendeels zelf). Komt mee met Microsoft.IdentityModel.Tokens (dat 10.0.2 vraagt); rechtstreeks aangevraagd in `DeskSlot.Web` omdat 10.0.2 een bekend lek heeft (CVE-2026-128145; opgelost in 10.0.16) | [nuget.org](https://www.nuget.org/packages/Microsoft.Bcl.Cryptography/10.0.16) |
| DocumentFormat.OpenXml | 3.5.1 (exact) | MIT | De export naar Excel (.xlsx) van de tab *Overzicht en export*, in `DeskSlot.Data/Reports/XlsxWriter.cs`. Gekozen boven ClosedXML (MIT, maar met meer indirecte pakketten, onder andere voor lettertypen), EPPlus (sinds versie 5 een niet-vrije licentie: niet toegestaan), NPOI (Apache-2.0, groot, met veel indirecte pakketten) en MiniExcel (Apache-2.0, één onderhouder): van Microsoft zelf, actief onderhouden, alleen pakketten van Microsoft eronder, offline en zonder eigen netwerkcode. Exact vastgezet (`[3.5.1]`); een andere versie alleen bewust | [nuget.org](https://www.nuget.org/packages/DocumentFormat.OpenXml/3.5.1), [github.com/dotnet/Open-XML-SDK](https://github.com/dotnet/Open-XML-SDK) |

**PDFsharp en MigraDoc: licentie en herziening.** Vanaf versie **6.5.0** staan PDFsharp en MigraDoc onder een dubbele licentie: **AGPL-3.0 of een betaalde licentie** (volgens [docs.pdfsharp.net/General/License/License.html](https://docs.pdfsharp.net/General/License/License.html): "Version 6.5.0 and later"). Versie **6.2.4** is de laatste onder **MIT**; de app gebruikt daarom exact die versie. Gecontroleerd op 21 oktober 2026, op drie plekken: het veld *licenseExpression* in de catalogus van nuget.org (MIT voor `PDFsharp` en `PDFsharp-MigraDoc` 6.2.4, AGPL-3.0-only voor 6.5.0), de `.nuspec` in de pakketten zelf (`<license type="expression">MIT</license>`) en het bestand `LICENSE` bij de tag `v6.2.4` op GitHub (MIT License, © empira Software GmbH).
- **Vastgezet:** de projectbestanden vragen `[6.2.4]` (exact, geen bereik), het lockbestand legt 6.2.4 vast, en de test `Pdfsharp_stays_at_the_last_mit_version` (`DependencyGuardTests`) faalt zodra een projectbestand of lockbestand een andere versie noemt. Een voorstel van Dependabot of `dotnet list package --outdated` (6.5.0 of 7.x) is daarom **geen gewone update**: niet overnemen zonder nieuw licentiebesluit.
- **Nadeel:** er komen geen nieuwe MIT-versies, dus ook geen beveiligingsupdates van de maker. Het risico is klein: de app maakt alleen PDF's uit eigen gegevens en leest geen PDF's van buiten.
- **Herzieningspunt:** opnieuw beoordelen bij de eerste echte uitrol en daarna **jaarlijks**, en altijd bij een bekend lek in 6.2.4. Mogelijke uitkomsten: 6.2.4 houden, een betaalde licentie voor 6.5 of nieuwer, of een andere bibliotheek.
- **Grootte:** in de bouwuitvoer samen 2,0 MB (12 bestanden; het grootst `PdfSharp.dll` 776 KB, `PdfSharp.WPFonts.dll` 412 KB en `MigraDoc.DocumentObjectModel.dll` 327 KB), plus 282 KB voor `System.Security.Cryptography.Pkcs.dll`; het ingebedde lettertype (1.6) maakt `DeskSlot.Data.dll` ongeveer 0,8 MB groter. De pakketten leveren ook onderdelen die de app niet gebruikt (barcodes, grafieken, RTF, voorbeeldcode, de Segoe WP-lettertypen in `PdfSharp.WPFonts.dll`); die worden nergens aangeroepen.

### 1.2 NuGet-pakketten, indirect (komen mee met de pakketten hierboven)

| Naam | Versie | Licentie | Doel | Komt mee met | Bron |
|---|---|---|---|---|---|
| Microsoft.EntityFrameworkCore | 10.0.16 | MIT | Kern van EF Core | EF Core Sqlite | [nuget.org](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore/10.0.16) |
| Microsoft.EntityFrameworkCore.Abstractions | 10.0.16 | MIT | EF Core | EF Core Sqlite | [nuget.org](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Abstractions/10.0.16) |
| Microsoft.EntityFrameworkCore.Analyzers | 10.0.16 | MIT | Codecontroles tijdens bouwen (o.a. de waarschuwing EF1003) | EF Core Sqlite | [nuget.org](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Analyzers/10.0.16) |
| Microsoft.EntityFrameworkCore.Relational | 10.0.16 | MIT | EF Core voor relationele databases | EF Core Sqlite | [nuget.org](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Relational/10.0.16) |
| Microsoft.EntityFrameworkCore.Sqlite.Core | 10.0.16 | MIT | EF Core-koppeling met SQLite | EF Core Sqlite | [nuget.org](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Sqlite.Core/10.0.16) |
| Microsoft.Data.Sqlite.Core | 10.0.16 | MIT | SQLite-verbinding voor .NET | EF Core Sqlite | [nuget.org](https://www.nuget.org/packages/Microsoft.Data.Sqlite.Core/10.0.16) |
| Microsoft.Extensions.DependencyModel | 10.0.16 | MIT | Hulpbibliotheek van .NET | EF Core | [nuget.org](https://www.nuget.org/packages/Microsoft.Extensions.DependencyModel/10.0.16) |
| SQLitePCLRaw.bundle_e_sqlite3 | 2.1.14 | Apache-2.0 | Brengt de SQLite-database-engine mee | Microsoft.Data.Sqlite | [nuget.org](https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3/2.1.14) |
| SQLitePCLRaw.core | 2.1.14 | Apache-2.0 | Koppeling .NET ↔ SQLite | Microsoft.Data.Sqlite | [nuget.org](https://www.nuget.org/packages/SQLitePCLRaw.core/2.1.14) |
| SQLitePCLRaw.lib.e_sqlite3 | 2.1.14 | Apache-2.0 | De SQLite-engine zelf (zie 1.4) | Microsoft.Data.Sqlite | [nuget.org](https://www.nuget.org/packages/SQLitePCLRaw.lib.e_sqlite3/2.1.14) |
| SQLitePCLRaw.provider.e_sqlite3 | 2.1.14 | Apache-2.0 | Koppeling .NET ↔ SQLite | Microsoft.Data.Sqlite | [nuget.org](https://www.nuget.org/packages/SQLitePCLRaw.provider.e_sqlite3/2.1.14) |
| Microsoft.IdentityModel.Protocols | 8.25.0 | MIT | Ophalen en bewaren van de metadata van de aanbieder | OpenIdConnect | [nuget.org](https://www.nuget.org/packages/Microsoft.IdentityModel.Protocols/8.25.0) |
| Microsoft.IdentityModel.Tokens | 8.25.0 | MIT | Handtekening en geldigheid van het id_token controleren | OpenIdConnect | [nuget.org](https://www.nuget.org/packages/Microsoft.IdentityModel.Tokens/8.25.0) |
| Microsoft.IdentityModel.JsonWebTokens | 8.25.0 | MIT | JSON Web Tokens lezen | OpenIdConnect | [nuget.org](https://www.nuget.org/packages/Microsoft.IdentityModel.JsonWebTokens/8.25.0) |
| System.IdentityModel.Tokens.Jwt | 8.25.0 | MIT | Oudere JWT-klassen (door de OpenID Connect-bibliotheek meegebracht) | OpenIdConnect | [nuget.org](https://www.nuget.org/packages/System.IdentityModel.Tokens.Jwt/8.25.0) |
| Microsoft.IdentityModel.Logging | 8.25.0 | MIT | Meldingen van IdentityModel; persoonsgegevens verborgen (`ShowPII` uit, de standaard) | OpenIdConnect | [nuget.org](https://www.nuget.org/packages/Microsoft.IdentityModel.Logging/8.25.0) |
| Microsoft.IdentityModel.Abstractions | 8.25.0 | MIT | Gedeelde definities van IdentityModel | OpenIdConnect | [nuget.org](https://www.nuget.org/packages/Microsoft.IdentityModel.Abstractions/8.25.0) |
| DocumentFormat.OpenXml.Framework | 3.5.1 | MIT | De basis van de Open XML SDK (pakketten, delen, de schrijver `OpenXmlWriter`) | DocumentFormat.OpenXml | [nuget.org](https://www.nuget.org/packages/DocumentFormat.OpenXml.Framework/3.5.1) |
| System.IO.Packaging | 10.0.2 | MIT | Het zip-pakket (Open Packaging Conventions) waarin een .xlsx-bestand bestaat | DocumentFormat.OpenXml.Framework | [nuget.org](https://www.nuget.org/packages/System.IO.Packaging/10.0.2) |

De webapp (`DeskSlot.Web`) vraagt voor de app zelf `Microsoft.AspNetCore.Authentication.OpenIdConnect` aan (en ook `Microsoft.IdentityModel.Protocols.OpenIdConnect`, om de versie van IdentityModel bewust te kiezen; daarnaast `Microsoft.EntityFrameworkCore.Design` alleen voor ontwikkeling, zie 2); de rest van ASP.NET Core komt uit de .NET-runtime (zie 3). De OpenID Connect-bibliotheek vraagt `Microsoft.IdentityModel.Protocols.OpenIdConnect` aan als "8.19.2 of hoger"; vraagt de app 8.25.0 zelf aan en legt het lockbestand die vast. Alle negen pakketten zijn van Microsoft; licentie per pakket en versie gecontroleerd op 16 oktober 2026, in de catalogus van nuget.org (veld *licenseExpression*).

**Pakketten die het framework levert:** `DeskSlot.Data` verwijst naar het ASP.NET Core-framework (`FrameworkReference`), dat de pakketten `Microsoft.Extensions.Caching.*`, `Configuration.Abstractions`, `DependencyInjection(.Abstractions)`, `Logging(.Abstractions)`, `Options` en `Primitives` zelf levert (sectie 3); ze staan daarom niet in de lockbestanden en niet in deze tabel. `Microsoft.Extensions.DependencyModel` staat er wel: EF Core vraagt die versie zelf aan, en het bestand zit ook in de publicatie.

### 1.3 Meegeleverde frontend-bestanden

| Naam | Versie | Licentie | Doel | Bron en vingerafdruk |
|---|---|---|---|---|
| Quill (rich-text-editor) | 2.0.3 | BSD-3-Clause | Editor voor de toelichting op de tab *Startpagina* in het beheer | npm-pakket [`quill@2.0.3`](https://www.npmjs.com/package/quill/v/2.0.3) (gepubliceerd 30-11-2024), broncode [github.com/slab/quill](https://github.com/slab/quill). Pakket-vingerafdruk (npm, gecontroleerd bij downloaden): `sha512-xEYQBqfYx/sfb33VJiKnSJp8ehloavImQ2A6564GAbqG55PGw1dAWUn1MUbQB62t0azawUS2CZZhWCjO8gRvTw==`. In de repository: `src/DeskSlot.Web/wwwroot/lib/quill/quill.js` (uit `dist/quill.js`), SHA-256 `f6157c72ac9b3f51cdead426335688a027b12405d9d6a4daadd38a676b2d7ff2`, en `LICENSE`, SHA-256 `395c12b616d6f58238b4be39284d4d9221b58dd6e1f1e34d9ab537e34abbb022`. |

Alleen `quill.js` en `LICENSE` zijn meegeleverd; de stijlbestanden van Quill bewust niet (daarin staan losse kleuren). Er wordt niets via een CDN geladen.

**Bekende melding bij Quill 2.0.3:** GHSA-v3m3-f69x-jf25 / CVE-2025-15056 (XSS in `getSemanticHTML()` van de blots *formula* en *video*, ernst Low, geen patch). Niet van toepassing in deze app: de editor staat formula en video niet toe, de app leest `root.innerHTML` en roept `getSemanticHTML()` niet aan, en de server schoont alle opgemaakte tekst op (`RichText`). Opnieuw bekijken bij een nieuwe versie van Quill, en als de editor ooit formula, video of `getSemanticHTML()` gaat gebruiken.

Controleren of het bestand nog onveranderd is: de SHA-256 hierboven hoort bij het bestand zoals het in Git staat. Met `core.autocrlf=true` (gangbaar op Windows) zet Git bij het uitpakken de regeleinden om, en geeft `Get-FileHash` op de werkkopie een andere uitkomst zonder dat er iets veranderd is. Gebruik daarom de controle uit docs/ONDERHOUD-EN-BEVEILIGING.md, 1.4.

### 1.4 SQLite (database-engine)

| Naam | Versie | Licentie | Doel | Bron |
|---|---|---|---|---|
| SQLite | 3.54.0 (gemeten met `sqlite3_libversion()` uit `e_sqlite3.dll` in deze stand) | Publiek domein | Database (`data/app.db`) | [sqlite.org](https://www.sqlite.org/copyright.html); meegeleverd via `SQLitePCLRaw.lib.e_sqlite3` 2.1.14 (gelezen uit `e_sqlite3.dll`) |

### 1.5 Eigen werk (geen derden)

| Naam | Versie | Licentie | Doel | Bron |
|---|---|---|---|---|
| Iconenbibliotheek (26 tegel-iconen) | zoals in Git | Eigen werk van dit project; **geen licentie van een derde** | Iconen op de tegels | `src/DeskSlot.Web/wwwroot/js/icons.js` en `src/DeskSlot.Core/IconLibrary.cs`. Eenvoudige lijn-SVG's (64×64, lijndikte 3) die Claude voor dit project heeft getekend, zonder gebruik van een externe iconenset; in stap A2a in Git gezet. Er zit dus geen werk van een derde in en er geldt geen licentie of naamsvermelding van een derde. |

### 1.6 Meegeleverd lettertype

| Naam | Versie | Licentie | Doel | Bron en vingerafdruk |
|---|---|---|---|---|
| Liberation Sans (gewoon en vet) | 2.1.5 | SIL Open Font License 1.1 (OFL-1.1) | Het lettertype van het PDF-rapport, ingebed in `DeskSlot.Data.dll`, zodat de PDF op Windows Server, in Development en in de tests hetzelfde uitvalt zonder dat er iets geïnstalleerd hoeft te worden. Even breed als Arial. Alleen in de PDF; de schermen gebruiken systeemlettertypen | Release 2.1.5 van [github.com/liberationfonts/liberation-fonts](https://github.com/liberationfonts/liberation-fonts) (bestand `liberation-fonts-ttf-2.1.5.tar.gz`). In de repository: `src/DeskSlot.Data/Reports/Fonts/LiberationSans-Regular.ttf` (401 KB), SHA-256 `76d04c18ea243f426b7de1f3ad208e927008f961dc5945e5aad352d0dfde8ee8`; `LiberationSans-Bold.ttf` (405 KB), SHA-256 `788abee4c806d660e8aee46689dd8540cd4bb98da03dcc9d171ce3efd99a9173`; en de licentietekst `LICENSE-LiberationSans.txt`, SHA-256 `93fed46019c38bbe566b479d22148e2e8a1e85ada614accb0211c37b2c61c19b` (zoals in Git; met `core.autocrlf=true` kan de werkkopie van dit tekstbestand een andere uitkomst geven, zie 1.3) |

De OFL staat toe het lettertype mee te leveren en in documenten in te bedden; de licentietekst moet erbij blijven: `LICENSE-LiberationSans.txt` staat naast de bestanden in de repository en komt bij het bouwen en publiceren in de programmamap als `licenses\LICENSE-LiberationSans.txt`. In de PDF staat alleen een deel van het lettertype (de gebruikte tekens).

---

## 2. Alleen voor tests en ontwikkelhulpmiddelen (niet meegeleverd in de applicatie)

| Naam | Versie | Licentie | Doel | Bron |
|---|---|---|---|---|
| Microsoft.NET.Test.Sdk | 17.14.2 | MIT | Testinfrastructuur (`dotnet test`) | [nuget.org](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/17.14.2) |
| xunit | 2.9.3 | Apache-2.0 | Testframework | [nuget.org](https://www.nuget.org/packages/xunit/2.9.3) |
| xunit.runner.visualstudio | 2.8.2 | Apache-2.0 | Laat `dotnet test` de xUnit-tests draaien | [nuget.org](https://www.nuget.org/packages/xunit.runner.visualstudio/2.8.2) |
| Microsoft.Playwright | 1.64.1 | MIT | Schermtests in een browser (`DeskSlot.UiTests`) en het afdrukken van de PDF-versies van de documenten (`tools/MakePdf`, vast op 1.64.1), en de schermafbeeldingen met voorbeeldgegevens (`tools/Screenshots`) | [nuget.org](https://www.nuget.org/packages/Microsoft.Playwright/1.64.1), [github.com/microsoft/playwright-dotnet](https://github.com/microsoft/playwright-dotnet) |
| Microsoft.CodeCoverage | 17.14.2 | MIT | Indirect (Test.Sdk) | [nuget.org](https://www.nuget.org/packages/Microsoft.CodeCoverage/17.14.2) |
| Microsoft.TestPlatform.ObjectModel | 17.14.2 | MIT | Indirect (Test.Sdk) | [nuget.org](https://www.nuget.org/packages/Microsoft.TestPlatform.ObjectModel/17.14.2) |
| Microsoft.TestPlatform.TestHost | 17.14.2 | MIT | Indirect (Test.Sdk) | [nuget.org](https://www.nuget.org/packages/Microsoft.TestPlatform.TestHost/17.14.2) |
| xunit.abstractions | 2.0.3 | Apache-2.0 (zie 4) | Indirect (xunit) | [nuget.org](https://www.nuget.org/packages/xunit.abstractions/2.0.3) |
| xunit.analyzers | 1.18.0 | Apache-2.0 | Indirect (xunit) | [nuget.org](https://www.nuget.org/packages/xunit.analyzers/1.18.0) |
| xunit.assert | 2.9.3 | Apache-2.0 | Indirect (xunit) | [nuget.org](https://www.nuget.org/packages/xunit.assert/2.9.3) |
| xunit.core | 2.9.3 | Apache-2.0 | Indirect (xunit) | [nuget.org](https://www.nuget.org/packages/xunit.core/2.9.3) |
| xunit.extensibility.core | 2.9.3 | Apache-2.0 | Indirect (xunit) | [nuget.org](https://www.nuget.org/packages/xunit.extensibility.core/2.9.3) |
| xunit.extensibility.execution | 2.9.3 | Apache-2.0 | Indirect (xunit) | [nuget.org](https://www.nuget.org/packages/xunit.extensibility.execution/2.9.3) |
| Newtonsoft.Json | 13.0.3 | MIT | Indirect (Test.Sdk) | [nuget.org](https://www.nuget.org/packages/Newtonsoft.Json/13.0.3) |
| Microsoft.AspNetCore.Mvc.Testing | 10.0.16 | MIT | Start de hele webapp in het geheugen voor tests (`WebApplicationFactory`), in `DeskSlot.WebTests` en `tools/Screenshots` (de app op een poort van 127.0.0.1 voor de schermafbeeldingen) | [nuget.org](https://www.nuget.org/packages/Microsoft.AspNetCore.Mvc.Testing/10.0.16) |
| Microsoft.AspNetCore.TestHost | 10.0.16 | MIT | Indirect (Mvc.Testing): de testserver in het geheugen, zonder netwerk | [nuget.org](https://www.nuget.org/packages/Microsoft.AspNetCore.TestHost/10.0.16) |
| Microsoft.Extensions.* (Caching.Abstractions, Caching.Memory, Configuration, Configuration.Abstractions, Configuration.Binder, Configuration.CommandLine, Configuration.EnvironmentVariables, Configuration.FileExtensions, Configuration.Json, Configuration.UserSecrets, DependencyInjection, DependencyInjection.Abstractions, Diagnostics, Diagnostics.Abstractions, FileProviders.Abstractions, FileProviders.Physical, FileSystemGlobbing, Hosting, Hosting.Abstractions, Logging, Logging.Abstractions, Logging.Configuration, Logging.Console, Logging.Debug, Logging.EventLog, Logging.EventSource, Options, Options.ConfigurationExtensions, Primitives) | 10.0.16 (alle 29) | MIT (elk afzonderlijk gecontroleerd) | Indirect (Mvc.Testing, via Microsoft.Extensions.Hosting). Alleen in `DeskSlot.WebTests` | [nuget.org](https://www.nuget.org/packages/Microsoft.Extensions.Hosting/10.0.16) (per pakket dezelfde vorm van adres) |
| System.Diagnostics.EventLog | 10.0.16 | MIT | Indirect (Mvc.Testing, via Logging.EventLog). Alleen in `DeskSlot.WebTests` | [nuget.org](https://www.nuget.org/packages/System.Diagnostics.EventLog/10.0.16) |
| Microsoft.Bcl.AsyncInterfaces | 6.0.0 | MIT | Indirect (Playwright) | [nuget.org](https://www.nuget.org/packages/Microsoft.Bcl.AsyncInterfaces/6.0.0) |
| System.ComponentModel.Annotations | 5.0.0 | MIT | Indirect (Playwright) | [nuget.org](https://www.nuget.org/packages/System.ComponentModel.Annotations/5.0.0) |
| Markdig | 1.6.0 | BSD-2-Clause | Markdown omzetten naar HTML voor de PDF-versies van de documenten (`tools/MakePdf`) | [nuget.org](https://www.nuget.org/packages/Markdig/1.6.0), [github.com/xoofx/markdig](https://github.com/xoofx/markdig) |
| Microsoft.EntityFrameworkCore.Design | 10.0.16 | MIT | Migraties maken met `dotnet ef` (in `DeskSlot.Web`, `PrivateAssets="all"`). **Alleen ontwikkeling, niet in de publicatie** (gecontroleerd met `dotnet publish`) | [nuget.org](https://www.nuget.org/packages/Microsoft.EntityFrameworkCore.Design/10.0.16) |
| dotnet-ef (lokale tool, `dotnet-tools.json`) | 10.0.16 | MIT | Het commando `dotnet ef` voor migraties. **Alleen ontwikkeling, niet in de publicatie** | [nuget.org](https://www.nuget.org/packages/dotnet-ef/10.0.16) |
| Humanizer.Core | 2.14.1 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Humanizer.Core/2.14.1) |
| Microsoft.Build.Framework | 18.0.2 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Microsoft.Build.Framework/18.0.2) |
| Microsoft.CodeAnalysis.Analyzers | 3.11.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Microsoft.CodeAnalysis.Analyzers/3.11.0) |
| Microsoft.CodeAnalysis.Common | 5.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Microsoft.CodeAnalysis.Common/5.0.0) |
| Microsoft.CodeAnalysis.CSharp | 5.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp/5.0.0) |
| Microsoft.CodeAnalysis.CSharp.Workspaces | 5.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Microsoft.CodeAnalysis.CSharp.Workspaces/5.0.0) |
| Microsoft.CodeAnalysis.Workspaces.Common | 5.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Microsoft.CodeAnalysis.Workspaces.Common/5.0.0) |
| Microsoft.CodeAnalysis.Workspaces.MSBuild | 5.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Microsoft.CodeAnalysis.Workspaces.MSBuild/5.0.0) |
| Microsoft.VisualStudio.SolutionPersistence | 1.0.52 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Microsoft.VisualStudio.SolutionPersistence/1.0.52) |
| Mono.TextTemplating | 3.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Mono.TextTemplating/3.0.0) |
| Newtonsoft.Json | 13.0.4 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/Newtonsoft.Json/13.0.4) |
| System.CodeDom | 6.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/System.CodeDom/6.0.0) |
| System.Composition | 9.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/System.Composition/9.0.0) |
| System.Composition.AttributedModel | 9.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/System.Composition.AttributedModel/9.0.0) |
| System.Composition.Convention | 9.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/System.Composition.Convention/9.0.0) |
| System.Composition.Hosting | 9.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/System.Composition.Hosting/9.0.0) |
| System.Composition.Runtime | 9.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/System.Composition.Runtime/9.0.0) |
| System.Composition.TypedParts | 9.0.0 | MIT | Indirect (EF Core Design). Alleen ontwikkeling, niet in de publicatie | [nuget.org](https://www.nuget.org/packages/System.Composition.TypedParts/9.0.0) |

`tools/MakePdf` is een los hulpprogramma voor ontwikkeling: het staat niet in `DeskSlot.slnx`, wordt door geen ander project gebruikt en komt dus niet in `dotnet publish` of op de server. Het gebruikt Microsoft Edge zoals die op Windows staat (geen browser-download). Hetzelfde geldt voor `tools/Screenshots`: geen nieuwe pakketten, alleen `Microsoft.Playwright` 1.64.1 en `Microsoft.AspNetCore.Mvc.Testing` 10.0.16 die er al waren, met een eigen lockbestand; gecontroleerd met `dotnet list tools/Screenshots package --vulnerable --include-transitive`.

**Migraties (EF Core Design en dotnet-ef):** `Microsoft.EntityFrameworkCore.Design` staat in `DeskSlot.Web` met `PrivateAssets="all"`; het pakket is bij nuget.org gemarkeerd als *developmentDependency*. Het en de 18 indirecte pakketten die het meebrengt komen niet in de bouwuitvoer van `dotnet publish` (gecontroleerd: geen Design-, CodeAnalysis-, Humanizer-, TextTemplating- of Composition-bestanden in de publicatiemap). `dotnet-ef` is een lokale tool (manifest `dotnet-tools.json` in de projectmap; ophalen met `dotnet tool restore`). Licenties gecontroleerd op 10 oktober 2026, in de catalogus van nuget.org (veld *licenseExpression*).

Het testproject `DeskSlot.Tests` gebruikt via `DeskSlot.Data` ook alle pakketten uit 1.1 en 1.2.

**Web-testproject `DeskSlot.WebTests`:** vraagt `Microsoft.AspNetCore.Mvc.Testing` 10.0.16 aan, plus dezelfde testpakketten als `DeskSlot.Tests` (Test.Sdk 17.14.2, xunit 2.9.3, runner 2.8.2). Via het webproject gebruikt het ook alle pakketten uit 1.1 en 1.2. Mvc.Testing brengt `Microsoft.AspNetCore.TestHost`, 29 pakketten `Microsoft.Extensions.*` en `System.Diagnostics.EventLog` mee, alle 10.0.16 en MIT (licentie per pakket gecontroleerd op 10 oktober 2026, in de catalogus van nuget.org, veld *licenseExpression*). Deze pakketten komen **niet** in de app of de publicatie: alleen het testproject verwijst ernaar, en het lockbestand van `DeskSlot.Web` is ongewijzigd. Geen bekende kwetsbaarheden (`--vulnerable --include-transitive`).

**ASP.NET Core-framework in `DeskSlot.Data` en `DeskSlot.Tests`:** beide projecten verwijzen met een `FrameworkReference` naar `Microsoft.AspNetCore.App`, voor Data Protection (de sleutels in `data\keys`, DPAPI) en, in de tests, het formaat van de login-cookie. Dat is de ASP.NET Core-runtime uit sectie 3, **geen NuGet-pakket**: er komt niets bij in de lockbestanden (gecontroleerd: `dotnet restore --locked-mode` en `dotnet publish -r win-x64 -p:RestoreLockedMode=true` slagen, de lockbestanden zijn ongewijzigd).

---

## 3. Runtime en tools

| Naam | Versie (in deze ontwikkel-VM) | Licentie | Doel | Bron |
|---|---|---|---|---|
| .NET SDK | 10.0.405 (een beveiligingsupdate van NuGet: package source mapping kon worden omzeild; deze repository heeft geen `nuget.config`) | Windows-installatie: *Microsoft .NET Library*-licentievoorwaarden (`C:\Program Files\dotnet\LICENSE.txt`; staat installeren, gebruiken en meeleveren van de onderdelen in eigen programma's toe). De broncode van .NET is MIT. | Bouwen en testen | [dotnet.microsoft.com](https://dotnet.microsoft.com/download), broncode [github.com/dotnet](https://github.com/dotnet) |
| .NET runtime (Microsoft.NETCore.App) en ASP.NET Core runtime (Microsoft.AspNetCore.App) | 10.0.16 (een beveiligingsupdate; op de server minstens de versie waarmee het pakket is getest) | Idem | Draait de app; ASP.NET Core is de webserver-laag | Idem; op de server via de *ASP.NET Core Hosting Bundle* |
| Playwright-driver (in het NuGet-pakket) | 1.64.1 | Apache-2.0 | Bestuurt de browser bij schermtests | [github.com/microsoft/playwright](https://github.com/microsoft/playwright) |
| Node.js (in het Playwright-pakket, alleen voor de driver) | 24.22.1 | MIT (met vermeldingen van derden in Node.js zelf; `LICENSE` in het pakket gecontroleerd op 9 november 2026) | Draait de Playwright-driver | [github.com/nodejs/node](https://github.com/nodejs/node/blob/v24.22.1/LICENSE) |
| Onderdelen van Windows voor het uitrolscript (`tools/Deploy`) | Die van de server: Windows PowerShell 5.1, `Microsoft.Web.Administration.dll` (IIS, `%windir%\System32\inetsrv`), `appcmd.exe`, `icacls.exe`, `robocopy.exe`, `curl.exe` | Onderdeel van Windows (licentie van Windows Server) | Inrichten, controleren en bijwerken van de installatie in IIS | Meegeleverd met Windows; niets extra geïnstalleerd, niets meegeleverd in het pakket |
| GitHub CLI (`gh`) | De versie die de gebruiker met `winget install GitHub.cli` installeert (niet vastgelegd; nog niet geïnstalleerd in deze VM) | MIT (gecontroleerd op 31 oktober 2026: `LICENSE` in [github.com/cli/cli](https://github.com/cli/cli), "Copyright (c) 2019 GitHub Inc.") | Alleen op de ontwikkel-pc: een geteste versie als GitHub Release neerzetten en oude releases opruimen (`tools/Release/New-Release.ps1`). Maakt verbinding met GitHub; komt nooit in de app, het pakket of op de server; de gebruiker meldt zich zelf aan met `gh auth login`, er staat nergens een token | [cli.github.com](https://cli.github.com) |
| ffmpeg, de build van Playwright (`ffmpeg-win64.exe` in `%LOCALAPPDATA%\ms-playwright\ffmpeg-1013`) | `n7.0.1-playwright-build-1013` (SHA-256 van `ffmpeg-win64.exe`: `7CCD7BBFF94976033F130C802C5AA40801F640D0E7DFB7DE12984E88133F329B`) | LGPL-2.1 of later (FFmpeg zonder `--enable-gpl`; het bestand `COPYING.LGPLv2.1` staat naast het programma). Statisch erin: libvpx (BSD, 3 clausules) en zlib (zlib-licentie) | **Alleen op de ontwikkel-pc**: Playwright gebruikt het om de video's van de site op te nemen, en `tools/Screenshots` codeert ze daarna opnieuw (VP9) en leest hun duur. Komt nooit in de app, het pakket, de repository of op de server; de video's zelf staan niet in Git. Eenmalig geïnstalleerd met `pwsh tools\Screenshots\bin\Debug\net10.0\playwright.ps1 install ffmpeg` (dat haalt het één keer bij Microsoft) | [github.com/microsoft/playwright](https://github.com/microsoft/playwright), [ffmpeg.org/legal.html](https://ffmpeg.org/legal.html) |
| Browser voor schermtests | Chromium via `playwright install` (nog niet geïnstalleerd in deze VM), of Microsoft Edge van Windows | Niet gecontroleerd (zie 4) | Alleen schermtests | Wordt niet in de repository opgeslagen |

Ontwikkeltools die niet in de repository of de app terechtkomen (Visual Studio Code met de C#-extensie, Git, DB Browser for SQLite) staan in [docs/TECHNISCHE-NASLAG.md](docs/TECHNISCHE-NASLAG.md) en niet in deze lijst.

---

## 4. Hoe de licenties zijn gecontroleerd

- **NuGet-pakketten:** per pakket en per exacte versie de licentie-metadata die de maker bij [nuget.org](https://www.nuget.org) publiceert (het veld *licenseExpression* van de catalogus). Bij elk pakket in dit overzicht stond daar een SPDX-licentie (MIT of Apache-2.0), met één uitzondering:
  - **xunit.abstractions 2.0.3 is niet versie-exact geverifieerd.** Dit oude pakket (2016) geeft alleen een licentie-URL naar het actuele bestand in de xunit-repository, niet naar de tekst van toen. Dat bestand is Apache-2.0, en de rest van xUnit 2.9.3 ook; de licentie is dus vrijwel zeker Apache-2.0, maar niet vastgelegd voor precies deze versie. Het pakket wordt alleen bij tests gebruikt.
- **Quill:** licentie in de npm-metadata van versie 2.0.3, het `LICENSE`-bestand in het pakket en het `LICENSE`-bestand bij de tag `v2.0.3` op GitHub (alle drie BSD-3-Clause).
- **PDFsharp en MigraDoc 6.2.4:** drie bronnen, zie de toelichting onder 1.1. **System.Security.Cryptography.Pkcs 10.0.13, 10.0.14, 10.0.15 en 10.0.16:** *licenseExpression* MIT; de lekken in 8.0.1 volgens de GitHub-advisories GHSA-2fmv-rv2c-59x7 en GHSA-846f-f764-76mx (opgelost in 8.0.2, 9.0.21 en 10.0.13). **Microsoft.Bcl.Cryptography 10.0.16:** *licenseExpression* MIT; het lek in 10.0.2 volgens de GitHub-advisory GHSA-jhxf-6qff-p2jg (CVE-2026-128145, denial of service bij het valideren van JSON of CBOR; opgelost in 10.0.16).
- **Liberation Sans 2.1.5:** het bestand `LICENSE` in het releasebestand van de makers (SIL Open Font License 1.1).
- **SQLite:** [sqlite.org/copyright.html](https://www.sqlite.org/copyright.html) (publiek domein).
- **.NET:** het licentiebestand van de installatie in deze VM (`C:\Program Files\dotnet\LICENSE.txt`) en `ThirdPartyNotices.txt` daarnaast.
- **GitHub CLI:** het `LICENSE`-bestand in de repository van de maker (MIT); de versie wordt niet vastgelegd, omdat het alleen een hulpmiddel op de ontwikkel-pc is en niets meegeleverd wordt.
- **ffmpeg van Playwright:** gecontroleerd aan de build zelf, omdat de bouwbeschrijving (`browser_patches/ffmpeg`) niet meer in de huidige repository van Playwright staat. `ffmpeg-win64.exe -L` meldt *GNU Lesser General Public License version 2.1 or later*; de configuratie (`-version`) heeft geen `--enable-gpl` en geen `--enable-nonfree`, maar `--disable-everything` met alleen `--enable-libvpx`, de VP9-encoder en -decoder (`libvpx_vp9`), de muxers `webm` en `image2`, de demuxers `matroska` en `image2pipe`, de PNG-encoder, de MJPEG-decoder en de protocollen `file` en `pipe`. Naast het programma staat `COPYING.LGPLv2.1`. libvpx: het `LICENSE`-bestand bij de bron (chromium.googlesource.com/webm/libvpx), BSD met 3 clausules. Let op: de opdracht noemde VP8; deze build kent alleen VP9.
- **Playwright en Node.js:** de `LICENSE`-bestanden in de GitHub-repositories van de makers (voor Node.js bij de tag van de meegeleverde versie). De licentie van Chromium is niet apart gecontroleerd, omdat het niet in deze VM staat en niet wordt meegeleverd.

---

## 5. Maakt het onderdeel zelf verbinding naar buiten?

De app mag in productie geen internet nodig hebben. Per onderdeel dat meegaat in de app:

| Onderdeel | Verbinding naar buiten? | Hoe gecontroleerd |
|---|---|---|
| HtmlSanitizer + AngleSharp | Nee. AngleSharp kan alleen iets ophalen als een "loader" expliciet wordt aangezet; HtmlSanitizer zet alleen de CSS-lezer aan (`WithCss`), geen loader. | Zoeken in `HtmlSanitizer.dll` 9.2.1039 naar `WithDefaultLoader`/`WithRequester`/`DefaultHttpRequester`: niet gevonden. |
| EF Core, Microsoft.Data.Sqlite, SQLitePCLRaw, SQLite | Nee. Lokaal databasebestand. | Geen netwerkcode in de app gebruikt; servertest hieronder. |
| ASP.NET Core / .NET runtime | Nee, geen telemetrie in de draaiende app. (Telemetrie zit alleen in de .NET-SDK, die niet op de server komt; zie docs/ONDERHOUD-EN-BEVEILIGING.md, 1.6.) Data Protection bewaart de sleutels in een lokale map en versleutelt ze met DPAPI van Windows; geen netwerk. | Servertest hieronder; sleutelopslag getest onder IIS. |
| Quill 2.0.3 (`quill.js`) | Nee, in onze opzet. Het bestand bevat drie adressen, maar die worden niet gebruikt: `https://quilljs.com` is voorbeeldtekst in een invulveld van de thema's Snow/Bubble (wij gebruiken geen thema), en `//www.youtube.com/embed/` en `//player.vimeo.com/video/` horen bij het omzetten van video-adressen (het video-formaat staat uit; de server verwijdert iframes). Geen `fetch`, `XMLHttpRequest`, `WebSocket` of dynamische `import()`; `Quill.import()` is een interne functie. | Zoekopdracht in `quill.js`; vastgelegd als uitzonderingen in `OfflineTests`. |
| Microsoft.AspNetCore.Authentication.OpenIdConnect + Microsoft.IdentityModel.* | Ja, maar alleen naar de **ingestelde aanbieder** (`Oidc:Authority`, in een organisatie de interne ADFS of de eigen tenant van Entra ID): het discovery-document (`/.well-known/openid-configuration`), de sleutels (`jwks_uri`) en het token-eindpunt (met het clientgeheim). De browser gaat voor het aanmelden zelf naar de aanbieder. Geen telemetrie, geen andere adressen. Staat de aanmelding uit (geen instellingen, of buiten Development in deze stap), dan wordt het onderdeel niet geregistreerd en maakt het geen verbinding. Met `RequireHttpsMetadata` (standaard aan) alleen over https. | Instellingen in `Sso.cs`; de webtests geven het discovery-document rechtstreeks en vangen het token-verzoek af (`SsoTests`), zonder netwerk. Tegen een echte aanbieder (ADFS) alleen in een testomgeving. |
| PDFsharp, MigraDoc en System.Security.Cryptography.Pkcs | Nee, in onze opzet. De PDF wordt in het geheugen gemaakt en als antwoord verstuurd; er wordt niets opgehaald. `PdfSharp.Cryptography.dll` en `PdfSharp.Quality.dll` bevatten `HttpClient`: het eerste voor een tijdstempelserver bij digitale handtekeningen, het tweede in testhulpmiddelen van de maker. De app gebruikt geen van beide (geen handtekeningen). | Zoeken in de DLL-bestanden van 6.2.4 naar `HttpClient`, `WebRequest`, `Socket`, `WebClient` en `Dns`: alleen in die twee bestanden; de code van de app roept ze niet aan (`DependencyGuardTests`: alleen de EWS-client en de verbindingstests maken netwerkverbindingen). |
| DocumentFormat.OpenXml, DocumentFormat.OpenXml.Framework en System.IO.Packaging | Nee. Het Excel-bestand wordt in het geheugen gemaakt en als antwoord verstuurd; er wordt niets opgehaald of gelezen van buiten. `System.IO.Packaging.dll` bevat een klasse voor `pack://`-adressen (`PackWebRequest`), die de app niet gebruikt. | Zoeken in de DLL-bestanden van 3.5.1 en 10.0.2 (net10.0) naar `HttpClient`, `WebRequest` en `WebClient`: alleen `WebRequest` in `System.IO.Packaging.dll`; de code van de app roept het niet aan (`DependencyGuardTests`: alleen de EWS-client en de verbindingstests maken netwerkverbindingen). |
| Liberation Sans | Nee. Een lettertypebestand, ingebed in de app; PDFsharp krijgt het via een eigen font resolver en leest geen systeemlettertypen. | `ReportFontResolver` in `DayReportPdf.cs`; de test `The_font_is_the_embedded_liberation_sans`. |
| Eigen schermen (`wwwroot`) en iconen | Nee. Systeemlettertypen, geen webfonts, geen CDN; iconen zijn inline SVG. | `OfflineTests` en de zoekopdracht uit docs/ONDERHOUD-EN-BEVEILIGING.md (1.7). |

**Praktijkproef:** de gepubliceerde app (`dotnet publish`, Release) gestart; met Microsoft Edge (Playwright) de gebruikerspagina en het beheer met de editor geopend en het voorbeeld getoond. Alle 23 verzoeken van de browser gingen naar de app zelf; het serverproces had geen verbindingen met andere adressen dan de eigen computer. Dit is een momentopname zonder ADFS, Exchange en TOPdesk; die koppelingen bestaan nog niet en mogen alleen naar de **interne** servers gaan.

Het **uitrolscript** (`tools/Deploy/Install-DeskSlot.ps1`) maakt geen verbinding naar buiten: alleen een https-verzoek naar de eigen site op `127.0.0.1` (`curl.exe --resolve`, om de binding te controleren), een opzoeking van de accountnaam van de app pool in het domein, en de controle van de certificaatketen met de intrekkingsadressen uit het certificaat (bij een certificaat van de interne CA intern). Het publicatiescript draait op de ontwikkel-pc `dotnet test` en `dotnet publish` (die NuGet kunnen gebruiken, met de vaste versies uit de lockbestanden).

`Microsoft.AspNetCore.Mvc.Testing` en `Microsoft.AspNetCore.TestHost` (alleen tests) maken geen verbinding naar buiten: de testserver draait in het geheugen van het testproces, zonder netwerkpoort; de tests gebruiken een tijdelijke database op de eigen schijf. `tools/Screenshots` start de app met Kestrel op een vrije poort van `127.0.0.1` (alleen bereikbaar vanaf de eigen pc), met een tijdelijke database die daarna wordt verwijderd; de browser van Playwright praat alleen met dat adres.

**De lijst met onderdelen naar GitHub** (`tools/Dependencies/Submit-DependencySnapshot.ps1`, alleen ontwikkel-pc) stuurt met de bestaande `gh` één verzoek naar de *dependency submission API* van GitHub (`POST /repos/<eigenaar>/<repository>/dependency-graph/snapshots`), zodat Dependabot ook de indirecte pakketten en Quill kent. In het verzoek staan alleen de namen en versies van de pakketten (als purl), de paden van de lockbestanden en van `quill.js`, de commit van `main` en een vaste naam van de lijst; geen gegevens van de organisatie (een test controleert de vorm van elk adres). De beheerder van de repository draait het zelf; met `-WhatIf` verstuurt het niets. Er komt geen nieuwe bibliotheek bij (`gh` staat in sectie 3).

**ffmpeg van Playwright** (alleen ontwikkel-pc) maakt geen verbinding naar buiten: de build heeft alleen de protocollen `file` en `pipe` (gezien in de configuratie, `-version`), dus ook geen http. Alleen het eenmalig installeren met `playwright.ps1 install ffmpeg` haalt het bestand op. **De site van DeskSlot** (`site/`) laadt niets van buiten: systeemlettertypen, eigen CSS en één eigen script, afbeeldingen en video's op de site zelf; alleen gewone links naar GitHub en deskslot.nl (`SiteTests`). `tools/Screenshots -- --serve` toont de site alleen op `localhost` van de eigen pc.

Alleen voor ontwikkelen en testen (niet op de server): de .NET-SDK (telemetrie, NuGet), `dotnet restore` (nuget.org), `dotnet tool restore` (haalt `dotnet-ef` van nuget.org) en Playwright (`playwright install` downloadt een browser) gebruiken wel internet. `tools/MakePdf` maakt geen verbinding naar buiten: Markdig bevat geen netwerkcode (gecontroleerd: geen `HttpClient`, `WebRequest` of `Socket` in `Markdig.dll` 1.4.0), en Playwright start alleen de lokale Edge, die een lokaal HTML-document afdrukt; de kleuren komen uit `tokens.css` en het lettertype is een systeemlettertype.
