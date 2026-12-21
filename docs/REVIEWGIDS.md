# Reviewgids

**Stand:** 8 december 2026

Voor een onafhankelijke lezer: waar het systeem zijn grenzen heeft en hoe je die naloopt. "TO 5.2" is een paragraaf van het technisch ontwerp.

## 1. Wat de app doet

Gebruikers boeken een tijd aan de balie van een Servicedesk; balie en beheerders werken in `/admin/`. Eén ASP.NET Core-proces onder IIS op een intern netwerk, met één SQLite-bestand. Op het spel: persoonsgegevens (TO 10.9), het SSO-clientgeheim en het TOPdesk-wachtwoord (versleuteld in de database), en mail vanuit de balie-postbus.

## 2. Ingangen

| Ingang | Wie en hoe |
|---|---|
| `/` en `/api/…` | Gebruikers na SSO (cookie `sp_user`, TO 5.4) |
| `/admin/`, `/api/desk/…`, `/api/admin/…` | Balie en beheer: lokaal account of SSO met een rol uit de app (TO 5.5) |
| `/sso/login`, `/signin-oidc` | Iedereen; alleen een lokaal terugkeeradres (`OidcRules.IsLocalReturnUrl`) |
| `/health`, `GET /api/announcement`, `GET /favicon.svg`, `POST /api/csp-report` | Iedereen, zonder aanmelding, elk met een limiet per adres |
| `/api/dev/login`, `/dev/claims` | Alleen in Development; daarbuiten bestaan ze niet (webtest) |
| Naar buiten | Alleen de SSO-aanbieder, Exchange (`EwsClient`, Negotiate) en TOPdesk (`TopdeskClient`); vastgelegd in `DependencyGuardTests`, geen internet (`OfflineTests`) |
| Op de server | De commando's in `CommandLine.cs`; de mappen `data` (met `backup` en `keys`) en `logs`, alleen voor de app-poolidentiteit, Administrators en SYSTEM (TO 14.1); het uitrolscript `tools/Deploy` |

## 3. Waar rechten worden afgedwongen

- **Rollen per eindpunt:** de tabel in `EndpointAccessTests` is de volledige lijst (TO Bijlage A); een eindpunt zonder rol laat de test falen. `EndpointBehaviourTests`: 401 zonder sessie, 403 zonder CSRF-kopregel. Policies `Admin` en `Desk` (`AuthPolicies`, `AdminAccess`).
- **Lokale sessie:** 8 uur, 30 minuten inactiviteit, IP-beperking en de beveiligingsstempel (TO 5.2, *Lokale accounts*).
- **SSO-rechten:** de rol uit de app, nooit uit het token; alleen vanaf de IP-ranges, binnen de sessieduur en zonder te lange inactiviteit (TO 5.5).
- **Verzoeken:** CSRF (`CsrfProtection`), limieten (`RateLimits.cs`, TO 13.3), CSP zonder `unsafe-inline` en de andere koppen (`ContentSecurity`, `SecurityHeaders`).
- **Diensten:** toegang op één plek, `BookingService.IsBookableAsync` met `AccessEvaluator` (TO 6). TOPdesk filtert alleen welke tegels relevant zijn (`AssetMatch`) en geeft of neemt geen toegang.

## 4. Geheimen en gegevens

Geheimen staan alleen versleuteld in de database; de bescherming is de rechten op de datamap (TO 5.8, *Sleutels en geheimen*). Nooit in het log of de auditlog: wachtwoorden, geheimen, tokens, claimwaarden en ruwe foutteksten. Opschonen na de bewaartermijn: TO 11.3; elke kolom met persoonsgegevens staat in het gegevensoverzicht (`DataInventoryTests`).

## 5. Bewuste keuzes en bekende beperkingen

**Bewust zo:**

- **Eén IP-adres voor iedereen** achter de ZTNA-firewall: beheer alleen vanaf vaste beheerservers in de IP-beperking, nooit het adres van de firewall; `X-Forwarded-For` wordt nooit vertrouwd; de auditlog toont verder het adres van de firewall (TO 5.5, *Rollen, rechten en de IP-beperking*). In de echte omgeving te controleren vóór de uitrol.
- **Limieten** per adres gelden voor iedereen samen (één script kan de SSO-aanmelding een minuut dichtzetten; vóór de aanmelding is er geen persoon), en ze staan in het geheugen, leeg na een recycle; de blokkade na vijf foute wachtwoorden staat in de database (TO 13.3, *Limieten*).
- **Afmelden** wist alleen de cookie; een gekopieerde cookie geldt tot de inactiviteit of de absolute duur (TO 5.7, *Afmelden*).
- **Adressen van koppelingen** (EWS, SSO, TOPdesk) hebben geen lijst met toegestane hosts; alleen beheerders stellen ze in. ***Nu mailen*** gaat naar een getypt adres binnen de toegestane domeinen.
- **Een mail kan twee keer uitgaan:** na een herstel de herinneringen, de campagnemails en het dagrapport van de dag zelf die na de back-up al waren verstuurd, en een mail na een crash (TO 14.4, *Herstel*).
- **Onderdelen:** PDFsharp en MigraDoc vast op 6.2.4, de laatste MIT-versie, jaarlijks herzien; Quill 2.0.3 heeft een gemeld XSS-lek in `getSemanticHTML()`, dat de app niet gebruikt (THIRD-PARTY.md).
- **Toegangsregels** worden vóór het boekslot gecontroleerd: een regel die precies tegelijk wijzigt, kan een boeking nog net laten doorgaan.
- **Het pakket** wordt na de controlesom nog twee keer geopend; wie schrijfrechten op de pakketmap heeft, kan het daartussen vervangen.
- **Wintertijd:** een lokale tijd die twee keer voorkomt, krijgt de standaardtijd; opnieuw bekijken bij andere tijdzones of openingstijden in het weekend.
- **Uitzonderingen** met een getypt adres koppelen op het e-mailadres uit de aanbieder; opnieuw bekijken bij Entra ID.

**Gebouwd als vangnet:** een mislukte SSO-aanmelding toont een vaste zin met het tijdstip, de technische melding staat alleen in het log (`OidcTexts.LogFailed`); een nieuw lokaal account mag geen `:` of haakjes in zijn naam hebben (het lijkt anders op een SSO-naam in de auditlog); `-Verify` controleert alle beveiligingskoppen met hun waarde, de afgedwongen CSP en het ontbreken van `Server` en `X-Powered-By` (de `POST` zonder eigen kopregel blijft met de hand).

## 6. Waar een aanvaller het eerst zou kijken

| Plek | Verdediging |
|---|---|
| Opgemaakte tekst van beheerders | `RichText` (HtmlSanitizer): alleen `p`, `br`, `strong`, `em`, `u`, `ul`, `ol`, `li`, `h2`, `a`, `aside`, attribuut `href`, schema's `https` en `mailto`; bij opslaan en tonen. Mails: eerst opschonen, dan invulplaatsen als tekstknopen (`AppointmentHtml`) |
| HTML in `admin.js` en `app.js` | `esc()` voor elke waarde en `localUrl()` voor elk adres in `href` of `src`; `HtmlSinkTests` (wat in de pagina wordt geschreven) en `HtmlBuildTests` (elke `${…}` in opgebouwde HTML, drie uitzonderingen met reden); de CSP blokkeert inline script |
| Voorbeeldweergave van een mail | Eigen adres met alleen `ContentSecurity.PreviewPolicy` (`default-src 'none'`, `sandbox`) in een `iframe` met `sandbox`; alleen voor de aanvrager. Verlopen, onbekend of van een ander: één vaste pagina met hetzelfde beleid (404), die niet zegt of het voorbeeld bestond |
| Antwoorden van Exchange en TOPdesk | XML zonder DTD, hooguit 1 MB; JSON hooguit 1 MB en diepte 32; geen doorverwijzingen of proxy; certificaatcontrole aan |
| Een gewijzigd adres van aanbieder, Exchange of TOPdesk | Alleen https; SSO pas aan na een geslaagde test; een ander adres van aanbieder of TOPdesk wist het geheim, een ander EWS-adres zet de koppeling uit; met *Alleen Kerberos* aan (standaard) geen NTLM naar een vreemde host; auditregel |
| Export naar CSV en Excel | Apostrof vóór `=`, `+`, `-`, `@`, tab of regeleinde; in Excel *quote prefix* (`CsvWriter`, `XlsxWriter`) |
| Logo | Type uit de eerste bytes (PNG, JPEG), hooguit 512 KB, een proef-PDF; geen SVG (`LogoRules`) |
| Lokaal inloggen | Eerst de IP-beperking, dan de limieten; PBKDF2 met grenzen vóór het rekenen, blokkade na 5, een slot per account, één melding voor alle fouten (TO 5.2) |
| Noodcommando's | Vragen administratorrechten; elke wijziging een auditregel; `--set-ip-restriction` weigert "geen beperking" |

## 7. Zelf nalopen

- **Zonder ADFS en Exchange:** `dotnet run` in `src/DeskSlot.Web` (Development, `https://localhost:5443`); een beheerder met `dotnet run -- --create-admin <naam>`; een gebruiker via `/api/dev/login?sam=user1` (met `&organization=`, `&department=` en `&assets=Laptop:2021-03-01` voor de nagebootste TOPdesk).
- **Tests en pakketten:** `dotnet test` met de app gestopt; `dotnet list DeskSlot.slnx package --vulnerable --include-transitive`. **Lezen:** TO 5, 13 en Bijlage A, het gegevensoverzicht en `docs/ONDERHOUD-EN-BEVEILIGING.md`.

## 8. Wat niet is gedaan

Geen pentest of betaalde review; de beveiligingsronden deed dezelfde partij die de code bouwde. Niet getest: Entra ID, een tweede forest, een gMSA, IIS over vele uren, een verzendlimiet van Exchange, een 429 van TOPdesk, andere browsers dan Edge.
