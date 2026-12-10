# Instructies ADFS: inrichten voor DeskSlot

Voor: de beheerder van Microsoft ADFS (Active Directory Federation Services).
Doel: het reserveringssysteem laten aanmelden via ADFS met **OpenID Connect**, alles via de beheerconsole (GUI).

> **Status:** de stappen zijn gebaseerd op de documentatie van Microsoft voor ADFS op Windows Server 2016, 2019, 2022 en 2025. Met PowerShell en het script `Configure-AdfsDeskSlot.ps1` (sectie 10) getest op ADFS op Windows Server Core: de Application Group met de gesplitste claimregels en scopes, aanmelden en afmelden (ook de terugkeer naar de applicatie, stap 3b), een nieuw geheim en verwijderen. De stappen in de console hieronder zijn niet één voor één nagelopen. De stappen zijn niet nagelopen bij een andere organisatie of door een andere ADFS-beheerder; bij twijfel geldt wat de ADFS-beheerder in een testomgeving ziet. Entra ID is niet getest. Menunamen staan in het Engels; bij een Nederlandstalige server kunnen ze afwijken. Probeer het eerst in een testomgeving of met een test-applicatiegroep en pas dan toe in productie. **Liever PowerShell dan de console?** Sectie 10 doet dezelfde stappen in PowerShell: met het script `tools\Adfs\Configure-AdfsDeskSlot.ps1` (uitvoeren, of eerst een leesbaar script laten maken), en daaronder dezelfde stappen met de hand als achtergrond; de console blijft de hoofdroute.

---

## 0. Waarom ziet dit er anders uit dan wat je kent?

Vóór Windows Server 2016 werden applicaties in ADFS gekoppeld via **Relying Party Trusts** (SAML of WS-Federation). Voor OpenID Connect gebruikt ADFS sinds 2016 **Application Groups**. Dat is een ander onderdeel in de console, met eigen begrippen:

| Begrip | Betekenis |
|---|---|
| Application Group | Een verzameling die bij elkaar hoort: de webapplicatie (de "client") en de API/het doel (de "Web API"). |
| Client Identifier | De gebruikersnaam van de applicatie bij ADFS (een GUID of vaste tekst). |
| Shared secret | Het wachtwoord van de applicatie (client secret). |
| Redirect URI | Het adres waar ADFS de gebruiker na het aanmelden naartoe terugstuurt. |
| Web API / Identifier | Het "doel" waarvoor het token wordt uitgegeven; hier horen de claim-regels bij. |
| Scope | Welke gegevens de applicatie mag opvragen (`openid`, `email`, `profile`, `allatclaims`). |

Je bent dus **niet** op zoek naar "Relying Party Trusts". Gebruik **Application Groups**.

---

## 1. Dit heb je nodig voordat je begint

Vraag deze gegevens aan de applicatiebeheerder en noteer ze:

- **Adres van de applicatie**, bijvoorbeeld `https://deskslot.voorbeeld.nl`. Nodig voor de redirect URI (stap 3).
- **Naam van de applicatie**, bijvoorbeeld `DeskSlot`. De naam in de console.

Rollen (baliemedewerker, beheerder) regelt de applicatie zelf; daarvoor heb je in ADFS niets nodig (stap 6).

Zelf controleren:
- **ADFS-versie:** Windows Server 2016 of nieuwer (OpenID Connect bestaat niet in 2012 R2).
- **Het OpenID-eindpunt staat aan** (standaard wel). Open dit adres in een browser; je moet een JSON-tekst met adressen zien:

  ```
  https://<adfs-adres>/adfs/.well-known/openid-configuration
  ```

- **Het certificaat van de applicatie-server:** de server waarop het reserveringssysteem draait, moet het certificaat van ADFS vertrouwen (interne CA). Binnen het domein is dat meestal al zo.
- **Tijd:** de klok van ADFS en de applicatieserver mogen een paar minuten verschillen, niet meer.

---

## 2. Claimtypen toevoegen (eenmalig)

De applicatie ontvangt gegevens als "claims". Voor upn, e-mail en naam gebruik je de standaardtypen van ADFS (*UPN*, *E-Mail Address* en *Name*; in het id_token heten die `upn`, `email` en `unique_name`). Voor de andere gegevens maak je eigen claimtypen.

**Je begint met niets.** Een beheerder die deze applicatie voor het eerst aansluit, heeft in ADFS nog niets van deze applicatie: geen claimtypen, geen Application Group en geen regels. Alles hieronder maak je zelf.

**De namespace is een vrije keuze.** `http://schemas.voorbeeld.nl/claims` is een voorbeeld. Kies een eigen namespace van de organisatie (bijvoorbeeld op basis van jullie eigen domeinnaam); het adres wordt nooit opgevraagd, het is alleen een unieke naam. Voer op de tab **SSO** van de applicatie exact dezelfde namen in (stap 7).


1. Open **AD FS Management**.
2. Ga naar **Service** → **Claim Descriptions**.
3. Klik rechts op **Add Claim Description…**
4. Voer per regel in (voorbeeldnamen; gebruik een eigen namespace van de organisatie):

   | Display name | Claim identifier |
   |---|---|
   | DeskSlot samaccountname | `http://schemas.voorbeeld.nl/claims/samaccountname` |
   | DeskSlot company | `http://schemas.voorbeeld.nl/claims/company` |
   | DeskSlot department | `http://schemas.voorbeeld.nl/claims/department` |
   | DeskSlot givenName | `http://schemas.voorbeeld.nl/claims/givenname` |
   | DeskSlot objectGUID | `http://schemas.voorbeeld.nl/claims/objectguid` |
   | DeskSlot ConsistencyGuid (optioneel) | `http://schemas.voorbeeld.nl/claims/consistencyguid` |

5. Laat beide vinkjes ("Publish this claim description in federation metadata…") **uit**.
6. Klik **OK**.

> **Een claimbeschrijving is optioneel.** Eigen claimtypen die nooit als *Claim Description* zijn geregistreerd, geeft ADFS gewoon in het id_token uit. Een claimbeschrijving is dus niet nodig om de claim uit te geven; ze is alleen nodig om de claim in de federatiemetadata te publiceren en voor overzichtelijk beheer. Dit is met één ADFS-versie getest, niet met elke; maak ze bij twijfel gewoon aan.

De applicatie kent **geen vaste claimnamen**: de applicatiebeheerder stelt in welke claim de app gebruikt als sleutel, e-mail, naam en organisatie (op de tab **SSO** in het beheer; `docs/TECHNISCHE-NASLAG.md`, 8.8). Geef de gekozen namen daarom door (stap 7). De eigen claims komen in het id_token met hun volledige identifier als naam.

---

## 3. Application Group aanmaken

1. In **AD FS Management**: **Application Groups** → rechts **Add Application Group…**
2. **Welcome**:
   - Name: `DeskSlot`
   - Template: **Server application accessing a web API**
   - Klik **Next**.
3. **Server application**:
   - Name: `DeskSlot webapplicatie` (vrij)
   - **Client Identifier:** kopieer de gegenereerde waarde en bewaar hem. Je mag er ook zelf een vaste tekst van maken, bijvoorbeeld `deskslot`.
   - **Redirect URI:** `https://deskslot.voorbeeld.nl/signin-oidc` en klik **Add**.
     (Dit pad is de standaard van ASP.NET Core. De applicatiebeheerder bevestigt het pad.)
   - **Next**.
4. **Configure Application Credentials**:
   - Vink **Generate a shared secret** aan.
   - **Kopieer het secret nu.** Daarna is het nooit meer zichtbaar. Je kunt wel een nieuw secret genereren (stap 9).
   - **Next**.
5. **Configure Web API**:
   - Name: `DeskSlot API`
   - **Identifier:** voeg de **Client Identifier** uit stap 3 toe (exact dezelfde waarde) en klik **Add**.
   - Een tweede identifier met het adres van de applicatie is in de test niet gebruikt en is waarschijnlijk niet nodig.
   - **Next**.
6. **Apply Access Control Policy**:
   - Kies een beleid. Voor het reserveringssysteem is dat **Permit everyone** (alle gebruikers mogen aanmelden; welke organisaties toegang krijgen, stelt de applicatie zelf in). Wil je MFA afdwingen, kies dan het beleid dat daarbij hoort.
   - **Next**.
7. **Configure Application Permissions**:
   - Zorg dat de **Server application** is aangevinkt onder Client application en de **DeskSlot API** onder Web API.
   - Vink bij **Permitted scopes** aan: `openid`, `profile`, `email` en `allatclaims`.
   - **Next**, controleer de samenvatting, klik **Next** en **Close**.

> **Let op:** zonder de scope `allatclaims` komen de claims uit stap 4 niet in het inlogtoken en ziet de applicatie dus alleen de basisgegevens.

### 3b. Afmelden: het terugkeeradres na afmelden registreren

Bij **Afmelden** beëindigt de applicatie haar eigen sessie en stuurt ze de browser naar ADFS om ook daar af te melden (OpenID Connect, het `end_session_endpoint`). Daarna stuurt ADFS de browser terug naar een **vast adres: de startpagina van de applicatie**, met een slash aan het eind, bijvoorbeeld `https://deskslot.voorbeeld.nl/`. De applicatie toont dat adres op de tab **SSO** (Terugkeeradres na afmelden), met een kopieerknop.

Wat er bij ADFS moet gebeuren, en waar het vandaan komt:

| Stap | Bron |
|---|---|
| ADFS adverteert `end_session_endpoint` (`https://<adfs-adres>/adfs/oauth2/logout`) in het discovery-document. Bij ADFS 2016 pas met update KB4038801; bij ADFS 2019 en nieuwer standaard. | Microsoft-documentatie *Single log-out for OpenID Connect with AD FS*; getest |
| Het terugkeeradres na afmelden moet bij de **servertoepassing** geregistreerd zijn als **Redirect URI**, naast `…/signin-oidc`. Exact gelijk, ook de slash aan het eind. | Microsoft-documentatie (dezelfde pagina: "The post_logout_redirect_uri should be a valid uri registered with AD FS using the RedirectUris parameter"); getest |
| ADFS gebruikt het meegestuurde id_token (`id_token_hint`) om te bepalen of en waarheen hij terugstuurt. De applicatie stuurt het mee. | Microsoft-documentatie; getest (met id_token) |
| Een `LogoutUri` (waarmee ADFS andere toepassingen afmeldt) is voor deze applicatie **niet** nodig. | Keuze van de applicatie; de applicatie heeft geen eigen afmeldadres voor ADFS |

**In de console (niet nagelopen):** open de Application Group → dubbelklik op de **Server application** → bij **Redirect URI** het adres `https://deskslot.voorbeeld.nl/` toevoegen met **Add** → **OK**.

**In PowerShell** (op de ADFS-server, als ADFS-beheerder; uit de Microsoft-documentatie van `Get-AdfsServerApplication` en `Set-AdfsServerApplication`; `Get-AdfsServerApplication` en `Set-AdfsServerApplication -RedirectUri` zijn getest). Let op: `Set-AdfsServerApplication -RedirectUri` **vervangt de hele lijst**; neem daarom de bestaande adressen mee. Vervang de naam door die van de server application (stap 3):

```
$naam = "DeskSlot webapplicatie"
(Get-AdfsServerApplication -Name $naam).RedirectUri
$lijst = @((Get-AdfsServerApplication -Name $naam).RedirectUri) + "https://deskslot.voorbeeld.nl/"
Set-AdfsServerApplication -TargetName $naam -RedirectUri $lijst
(Get-AdfsServerApplication -Name $naam).RedirectUri
```

De eerste regel toont de lijst vooraf, de laatste de lijst erna: daar moeten `…/signin-oidc` en het nieuwe adres in staan. Op de ontwikkel-pc is het adres `https://localhost:5443/`.

> **Automatisch aanmelden met Windows:** gebruikt de browser binnen het netwerk Windows-verificatie (Kerberos) bij ADFS, dan meldt ADFS na het afmelden bij een nieuwe aanmelding mogelijk weer automatisch aan, zonder wachtwoord. Dat bepaalt ADFS (het verificatiebeleid), niet de applicatie. Dat gebeurt ook buiten het domein, met de gegevens die Edge na de Windows-prompt onthoudt; zie stap 8a.

> **Andere toepassingen:** de applicatie beëindigt alleen haar eigen sessie. Of ADFS andere toepassingen waar de gebruiker is aangemeld ook afmeldt (via hun eigen `LogoutUri`), is de zaak van ADFS.

---

## 4. Claimregels instellen (de gegevens die de applicatie ontvangt)

De regels staan bij de **Web API**, niet bij de Server application. Ze zijn **gesplitst**: één kernregel en aparte regels voor de optionele attributen. **Waarom:** een attribuut dat bij een account leeg is (zoals de ConsistencyGuid, die bij veel accounts leeg is) mag de andere claims nooit tegenhouden. Met één regel per optioneel attribuut ontbreekt dan alleen die ene claim; sleutel, e-mail en naam komen altijd. Elke regel is ook los te controleren en uit te zetten.

Dezelfde regels als tekst (om te plakken, of voor PowerShell) staan in `docs/TECHNISCHE-NASLAG.md`, 8.8.

1. **Application Groups** → dubbelklik op `DeskSlot`.
2. Selecteer **DeskSlot API** en klik **Edit…** → tab **Issuance Transform Rules**.
3. **Kernregel:** **Add Rule…** → template **Send LDAP Attributes as Claims** → naam `Kern: upn, e-mail, naam en samaccountname`, attribute store **Active Directory**:

   | LDAP Attribute | Outgoing Claim Type |
   |---|---|
   | User-Principal-Name | UPN |
   | E-Mail-Addresses | E-Mail Address |
   | Display-Name | Name |
   | SAM-Account-Name | DeskSlot samaccountname |

4. **Aparte regels, elk met hetzelfde template en één attribuut:** `Company` → DeskSlot company; `Department` → DeskSlot department; `Given-Name` → DeskSlot givenName (de voornaam, alleen voor de aanhef "Beste Jan," in de e-mails; optioneel).
5. **objectGUID en (optioneel) ConsistencyGuid:** **Add Rule…** → template **Send Claims Using a Custom Rule**, per attribuut een eigen regel:

   ```
   c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
    => issue(store = "Active Directory", types = ("http://schemas.voorbeeld.nl/claims/objectguid"), query = ";objectGUID;{0}", param = c.Value);
   ```

   ```
   c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
    => issue(store = "Active Directory", types = ("http://schemas.voorbeeld.nl/claims/consistencyguid"), query = ";mS-DS-ConsistencyGuid;{0}", param = c.Value);
   ```

   ADFS geeft de objectGUID door als base64 van de 16 ruwe bytes (gecontroleerd: gelijk aan `[Convert]::ToBase64String((Get-ADUser <gebruiker>).ObjectGUID.ToByteArray())`).
6. **Doorgeven:** twee regels met het template **Pass Through or Filter an Incoming Claim**: *Windows account name* en *Primary SID*, elk met **Pass through all claim values**. In het id_token heten ze `winaccountname` en `primarysid` (ADFS zet de SID ook in `sid`).
7. **Apply** en **OK**.

> **Wat de applicatie gebruikt:** de sleutel (voor deze omgeving objectGUID), e-mail, weergavenaam en bedrijf (`company`), en als de applicatiebeheerder hem instelt de voornaam (`givenName`, alleen voor de aanhef in de e-mails). De weergavenaam (`displayName`) is wat de balie ziet; houd hem leesbaar. `department`, `upn`, de Windows-accountnaam, de SID en de ConsistencyGuid zijn in de test meegegeven om de sleutel te kiezen; bij het echte aansluiten geeft ADFS alleen door wat de app gebruikt. **Geen telefoonnummers** en geen andere persoonsgegevens.

**Controleer bij je testgebruikers `mail` en `company`.**
- **Zonder e-mailadres** (`mail` leeg) wordt niemand aangemeld zolang `Oidc:RequireEmail` aan staat (de standaard): de gebruiker ziet "Aanmelden is niet gelukt: er is geen e-mailadres bekend voor je account".
- **Zonder `company`** krijgt de gebruiker geen organisatie. Staat er in de applicatie een lijst met toegestane organisaties (tabblad Gebruikers), dan wordt zo'n gebruiker geweigerd ("Je organisatie heeft op dit moment geen toegang tot deze dienst"). Zonder lijst wordt hij wel aangemeld.

**`sub` is bij ADFS pairwise:** ADFS geeft de standaardclaim `sub` per applicatie een eigen waarde (44 tekens). Hij past dus niet bij andere systemen en wordt niet als sleutel gebruikt. Je hoeft voor `sub` niets in te stellen.

---

## 5. Meerdere forests

ADFS verwerkt gebruikers uit andere forests via het **Active Directory**-onderdeel (Claims Provider Trust) zolang er een forest trust of externe trust is waar ADFS gebruik van kan maken.
- Het ADFS-serviceaccount moet in elk forest de attributen uit stap 4 kunnen **lezen** (standaard voor "Authenticated Users" in AD; controleer dit bij beperkte rechten).
- De sleutel moet over alle forests uniek en stabiel zijn: daarom objectGUID, niet de vierlettercode of `DOMEIN\naam` (die zijn alleen binnen één forest uniek). Nog niet getest met een tweede forest. Controleer ook `company` en `mail`: die moeten in elk forest gevuld zijn.
- Gebruik je voor een ander forest een eigen Claims Provider Trust (bijvoorbeeld via SAML), dan moet je de regels uit stap 4 daar ook doorvoeren. Voor een gewone forest trust is dat niet nodig.

---

## 6. Rollen en blokkeren: in de applicatie, niet in ADFS

ADFS regelt alleen de **identiteit**: wie iemand is. Of iemand baliemedewerker of beheerder is, en of iemand geblokkeerd is, beheert de beheerder in de applicatie zelf, op het tabblad **Gebruikers**. Daarvoor is in ADFS niets nodig: geen AD-groepen en geen claimregels voor `Role` of `groupsid`. Stuurt ADFS toch een rolclaim mee, dan negeert de applicatie die. De eerste beheerder is een lokaal account in de applicatie. Details: TO 5.5.

---

## 7. Gegevens teruggeven aan de applicatiebeheerder

Geef deze gegevens door. Het **secret** nooit per gewone e-mail, chat of in een document dat in Git komt; gebruik een wachtwoordkluis of een beveiligd bericht.

| Gegeven | Waarde |
|---|---|
| Metadata-adres | `https://<adfs-adres>/adfs/.well-known/openid-configuration` |
| Client Identifier | (uit stap 3) |
| Client secret | (uit stap 3, via een veilig kanaal) |
| Redirect URI | (zoals ingesteld) |
| Terugkeeradres na afmelden | (zoals ingesteld in stap 3b) |
| Gebruikte claimnamen | De identifiers uit stap 2 (ook `…/givenname` voor de voornaam) en de standaardnamen `upn`, `email` en `unique_name`, zodat de applicatiebeheerder ze op de tab SSO kan instellen |

De applicatiebeheerder zet deze op de tab **SSO** in het beheerportaal (`docs/TECHNISCHE-NASLAG.md`, 8.8); het geheim wordt daar versleuteld bewaard en nooit in een bestand gezet.

---

## 8. Testen

1. Open het metadata-adres in een browser (stap 1). Dat moet werken vanaf de applicatieserver.
2. Start de applicatie, kies **Aanmelden met SSO** (op de gebruikerspagina, of op `/admin/` voor het beheer) en kijk of je naar ADFS gaat en weer terugkomt.
3. Gebruik de ontwikkelpagina **`/dev/claims`** (op de ontwikkel-pc, in Development) en later de **diagnosepagina** van de applicatie om te zien welke claims binnenkomen. Plak tokens **niet** in publieke decodeer-sites.
4. Test minimaal: een gewone gebruiker; een gebruiker die de beheerder in de applicatie een rol geeft (Baliemedewerker of Beheerder, tabblad Gebruikers); een geblokkeerde gebruiker; en een gebruiker uit elk ander forest.
5. Fouten bekijk je in **Event Viewer** → **Applications and Services Logs** → **AD FS** → **Admin** op de ADFS-server.

### Veelvoorkomende problemen

| Symptoom | Waarschijnlijke oorzaak |
|---|---|
| Foutmelding dat de redirect URI niet klopt | Het adres bij stap 3 komt niet exact overeen (https, hoofdletters, slash aan het eind, poort). |
| Aanmelden werkt, maar naam of organisatie ontbreekt | De scope `allatclaims` ontbreekt (stap 3.7), of de regel staat niet op de **Web API** (stap 4). |
| "Aanmelden is niet gelukt" | ADFS stuurt de sleutel niet mee (de objectGUID-regel uit stap 4.5 ontbreekt of staat niet op de Web API), of de gebruiker heeft geen e-mailadres (`mail` leeg) terwijl `Oidc:RequireEmail` aan staat. De tekst op de pagina zegt welke van de twee; de auditlog van de applicatie noemt de claim. |
| "Je organisatie heeft op dit moment geen toegang tot deze dienst" | In de applicatie staat een lijst met toegestane organisaties en de `company` van de gebruiker staat er niet in, of is leeg. Controleer `company` in AD of de lijst op het tabblad Gebruikers. |
| "Je account heeft op dit moment geen toegang tot deze dienst" | De beheerder heeft de gebruiker in de applicatie geblokkeerd (tabblad Gebruikers). |
| Certificaatfout bij het ophalen van de metadata | De applicatieserver vertrouwt de interne CA van ADFS niet. |
| Foutmelding over tijd of geldigheid van het token | De klokken lopen te ver uiteen. |
| Na wijzigen van regels verandert er niets | Gebruiker moet opnieuw aanmelden; in de browser eventueel cookies wissen. |
| Na **Afmelden** blijft de browser op een pagina van ADFS ("u bent afgemeld") in plaats van terug te gaan naar de applicatie | Het terugkeeradres na afmelden staat niet (exact) bij de Redirect URI's van de servertoepassing (stap 3b), of ADFS kreeg geen id_token mee (de applicatie bewaart het niet als het groter is dan 4096 tekens; zie het log van de applicatie). |
| Na **Afmelden** meldt een nieuwe aanmelding zonder wachtwoord aan | Windows-verificatie (Kerberos) bij ADFS meldt automatisch aan, of de applicatie meldde alleen zichzelf af: kijk naar de melding op de startpagina en naar stap g van **Verbinding testen** op de tab SSO. Met aanmelden zonder wachtwoord (geïntegreerde Windows-aanmelding) is dit verwacht, ook buiten het domein (Edge onthoudt de gegevens van de Windows-prompt tot alle vensters dicht zijn); op een gedeeld apparaat dus na gebruik de browser sluiten, of de Edge-regel weglaten. Zie stap 8a |
| Na de Edge-regel krijgt een pc buiten het domein (of een apparaat alleen in Entra ID) een Windows-prompt, en Annuleren geeft 401 | Geen Kerberos-ticket voor ADFS: ADFS probeert toch Windows-aanmelding (stap 8a, bijwerking). Inloggen met `DOMEIN\gebruiker` werkt; anders de regel weglaten en het keuzescherm gebruiken |
| Met *Aanmelden op de gebruikerspagina* op **Automatisch** vraagt ADFS toch om een wachtwoord | Een van de vier voorwaarden in stap 8a ontbreekt; vaak staat de huidige Edge (`Edg/`) niet in `WIASupportedUserAgents`, of je test in een InPrivate-venster. |

---

## 8a. Aanmelden zonder wachtwoord (geïntegreerde Windows-aanmelding)

Op de tab **SSO** van de applicatie kan *Aanmelden op de gebruikerspagina* op **Automatisch** staan: de gebruikerspagina stuurt de browser dan meteen naar ADFS, zonder keuzescherm. Of ADFS daarna **zonder wachtwoord** aanmeldt (met Kerberos: geïntegreerde Windows-aanmelding, WIA), bepalen ADFS en de browser, niet de applicatie.

> **Let op: dit is een wijziging aan ADFS zelf.** De instellingen hieronder gelden voor **alle** toepassingen achter die ADFS, niet alleen voor deze applicatie. Ze horen dus bij de ADFS-beheerder.

**De vier voorwaarden**

1. De **ADFS-hostnaam** staat in de zone **Lokaal intranet** van de browser (Internetopties, of met groepsbeleid: *Site to Zone Assignment List*). Alleen de ADFS-hostnaam hoeft erin; de hostnaam van de applicatie niet (niet apart getest).
2. De gebruiker werkt met een **domeinaccount** op een pc in het domein.
3. Het globale verificatiebeleid van ADFS heeft **`WindowsAuthentication`** in `PrimaryIntranetAuthenticationProvider`.
4. De browser staat in de lijst **`WIASupportedUserAgents`** van ADFS.

**Welke browser meldt zich?** Open in de browser de ontwikkelhulpmiddelen (F12), tab **Console**, en typ `navigator.userAgent`. De huidige Edge meldt zich met **`Edg/`** (zonder de laatste e). De standaardlijst van een oudere ADFS-installatie heeft voor Edge alleen `=~Windows\s*NT.*Edge`, en die past niet op `Edg/`. Staat er `Edg/`, dan moet de regel `=~Windows\s*NT.*Edg` erbij. (Zonder deze regel vraagt ADFS om een wachtwoord. Microsoft noemt in zijn documentatie `=~Windows\s*NT.*Edg.*`; als patroon is dat hetzelfde.)

**Lezen en aanvullen** (in PowerShell als administrator op de ADFS-server):

Voorwaarde 3, lezen:

```
(Get-AdfsGlobalAuthenticationPolicy).PrimaryIntranetAuthenticationProvider
```

Verwacht: `WindowsAuthentication` staat in de lijst. In de test stond het er al; aanvullen is niet getest.

Voorwaarde 4, lezen en **aanvullen, niet vervangen**:

```
$ua = (Get-AdfsProperties).WIASupportedUserAgents
$ua | Set-Content .\wia-voor.txt
$ua
$edg = '=~Windows\s*NT.*Edg'
if ($ua -notcontains $edg) {
  Set-AdfsProperties -WIASupportedUserAgents ($ua + $edg)
}
(Get-AdfsProperties).WIASupportedUserAgents
Restart-Service adfssrv
```

- `Set-AdfsProperties -WIASupportedUserAgents` **vervangt de hele lijst**. Daarom staat er `$ua + $edg`: de bestaande regels plus de nieuwe. `wia-voor.txt` bewaart de oude lijst.
- Verwacht: de laatste lijst bevat de oude regels en `=~Windows\s*NT.*Edg`.
- Herstart daarna de dienst **`adfssrv` op elke ADFS-server** (het werkt pas na de herstart). Met meer dan één ADFS-server is dit niet getest; bij een farm met de interne database (WID) doe je `Set-AdfsProperties` op de primaire server.
- **Bijwerking op apparaten zonder Kerberos-ticket voor ADFS.** Staat de Edge-regel erbij, dan probeert ADFS bij elke Edge geïntegreerde Windows-aanmelding, ook op een pc die geen Kerberos-ticket voor ADFS kan krijgen: een pc buiten het domein, of een apparaat dat alleen in Entra ID zit en geen domeincontroller bereikt. Edge toont daar dan een **Windows-prompt** (een venster van Windows om naam en wachtwoord) in plaats van het aanmeldformulier van ADFS.
  - Inloggen in die prompt met `DOMEIN\gebruiker` en het wachtwoord werkt.
  - **Annuleren** geeft een foutpagina met **401**, ook met `WindowsIntegratedFallbackEnabled` op `True` in `Get-AdfsGlobalAuthenticationPolicy`; het formulier komt niet terug.
  - **Test dit daarom vóór de wijziging** met de apparaten die gebruikers echt gebruiken (ook thuis, op een apparaat buiten het domein of alleen in Entra ID). Hebben die geen Kerberos-ticket voor ADFS, weeg dan af of de prompt aanvaardbaar is, of laat de regel weg en gebruik op de tab SSO het **keuzescherm**.
- **Afmelden en opnieuw aanmelden.** Met aanmelden zonder wachtwoord beëindigt **Afmelden** wel de sessie van de app en van ADFS, maar **Aanmelden met SSO** meldt daarna direct weer aan, zonder iets te vragen:
  - op een pc in het domein met het Kerberos-ticket van de Windows-sessie;
  - op een pc buiten het domein met de naam en het wachtwoord die Edge na de Windows-prompt onthoudt, tot alle Edge-vensters dicht zijn.
  - Op een gedeeld apparaat dus na gebruik de browser sluiten, of de Edge-regel weglaten.
- **Chrome en Firefox** kunnen een eigen regel nodig hebben (bijvoorbeeld `Mozilla/5.0`, die bijna elke browser raakt, ook op apparaten buiten het domein). Dat is een keuze van de ADFS-beheerder en is niet getest. Firefox vraagt daarnaast een eigen instelling in de browser.

**Testen**

- Test **niet in een InPrivate- of gastvenster**: Edge en Chrome zetten geïntegreerde Windows-aanmelding daar standaard uit (beleid `AmbientAuthenticationInPrivateModesEnabled`), dus ADFS vraagt dan altijd om een wachtwoord. Gebruik een gewoon venster.
- Maak vóór een proef de tickets leeg met `klist purge`. Kijk na het aanmelden met `klist`: staat er een ticket voor `HTTP/<adfs-hostnaam>`, dan is Kerberos gebruikt.
- Na **Afmelden** toont de gebruikerspagina bewust altijd het keuzescherm, ook met **Automatisch**: een afmeldcookie houdt dat vast tot de volgende aanmelding. Test je in hetzelfde venster, klik dan **Aanmelden met SSO** of wis de cookies van de applicatie.
- Aanmelden met SSO werkt alleen via **https**.

---

## 9. Beheer en onderhoud

- **Het secret vernieuwen** (bijvoorbeeld jaarlijks of bij verdenking van lekken): open de Application Group → dubbelklik op de Server application → tab **Credentials** (of vergelijkbaar) → genereer een nieuw secret en geef het door. Houd rekening met een korte onderbreking tot het nieuwe secret in de applicatie staat.
- Een nieuw secret maken met PowerShell is getest; de console blijft de hoofdroute. Vervang `<naam>` door de naam van de server application (stap 3). Het nieuwe secret staat eenmalig in de uitvoer; zet het nooit in een bestand, script of document:

  ```
  Set-AdfsServerApplication -TargetName "<naam>" -ResetClientSecret
  ```

- **Een gelekt geheim vervang je altijd meteen**, ook als het "maar even" in een chat, e-mail, ticket of bestand stond: maak een nieuw geheim (hierboven, of met `Set-AdfsServerApplication -TargetIdentifier <client-ID> -ResetClientSecret`), voer het in op de tab SSO en verwijder het gelekte bericht waar dat kan. Het oude geheim werkt daarna niet meer.

- **Certificaten van ADFS** worden bij vernieuwing automatisch via de metadata opgehaald. Bij een vervanging van het tokenondertekeningscertificaat hoeft de applicatie niet te worden aangepast.
- **Een wijziging van het adres van de applicatie:** pas de Redirect URI aan (stap 3) en het terugkeeradres na afmelden (stap 3b).
- **Applicatie uitzetten:** haal in de Application Group de toestemming weg of verwijder de groep. Gebruikers kunnen dan niet meer aanmelden.
- **Verwijderen of opnieuw aanmaken** van de Application Group verandert de Client Identifier en het secret als die automatisch zijn gegenereerd. Geef ze dan weer door.

---

## 10. Alles in PowerShell (alternatief voor de console)

Deze sectie doet **dezelfde stappen** als de console-route (stap 2, 3, 3b en 4) volledig in PowerShell, op de ADFS-server, in PowerShell **als ADFS-beheerder**. De console blijft de hoofdroute; gebruik de route die past bij jullie werkwijze, niet beide door elkaar voor dezelfde groep.

### 10.0 Met het script (aanbevolen voor de PowerShell-route)

`tools\Adfs\Configure-AdfsDeskSlot.ps1` (met `DeskSlot.Adfs.psm1` ernaast; in het uitrolpakket naast de zip, en in de zip onder `tools\Adfs`) doet de stappen 10.1 tot en met 10.6 voor je. **Getest** op een ADFS-server met Server Core; wat wel en niet, staat onder "Getest". Twee keuzes:

| Keuze | Wat het doet |
|---|---|
| `-Modus Uitvoeren` | Maakt de configuratie aan: claimbeschrijvingen (optioneel), Application Group, servertoepassing met redirect-URI's en clientgeheim, Web API met toegangsbeleid en de acht claimregels, toestemming met de scopes. |
| `-Modus Genereren` | Schrijft alleen een leesbaar `.ps1`-bestand met **dezelfde stappen en commando's**, met per stap uitleg (wat, waarom, wat je verwacht te zien). Voor wie geen script wil draaien dat hij niet kent: lees het, pas het aan en draai of plak het zelf. Het bestand bevat geen geheim. |
| `-Modus Genereren -Kort` | Schrijft een **kort** `.ps1`-bestand (ongeveer 85 regels plus de claimregels) met alleen de opdrachten die iets aanmaken, in de volgorde van Uitvoeren op een lege ADFS: de waarden bovenaan met uitleg, dan claimbeschrijvingen, Application Group, server application (het clientgeheim eenmalig op het scherm), Web API met de claimregels, de rechten, wat je doorgeeft, en onderaan een uitgecommentarieerd opruimblok. Voor een ADFS-beheerder die het script zelf leest en goedkeurt. **Zonder controles:** het kijkt niet of de groep, het client-ID of de namen al bestaan, en kent geen `-WhatIf` en geen vragen; gebruik het alleen voor een groep die nog niet bestaat. Uit dezelfde bron als de andere twee keuzes. |

Zonder `-Modus` vraagt het script de keuze. Beide keuzes gebruiken één stappenlijst (er is geen tweede kopie van de commando's).

**Waar draaien:** op de ADFS-server (ook Server Core), in **Windows PowerShell als ADFS-beheerder**, of in een sessie ernaartoe (`Enter-PSSession -ComputerName <adfs-server>`). **Een sessie openen:** gebruik de **computernaam** van de ADFS-server (`Enter-PSSession -ComputerName <computernaam-van-de-adfs-server>`), niet de naam van de federatieservice: die geeft Kerberos-fout `0x80090322`, omdat de servicenaam (SPN) van de federatieservice op het serviceaccount van ADFS staat en niet op de computer. Open de sessie vanaf een pc in het domein, bijvoorbeeld de webserver; vanaf een pc buiten het domein lukt `New-PSSession` niet zonder een vermelding in TrustedHosts. Zet de twee bestanden in één map, bijvoorbeeld `C:\Install\Adfs`, en draai daar:

```
Set-Location C:\Install\Adfs
Get-ChildItem | Unblock-File
powershell -ExecutionPolicy Bypass -File .\Configure-AdfsDeskSlot.ps1 -Controleren -HostNaam deskslot.example.nl
powershell -ExecutionPolicy Bypass -File .\Configure-AdfsDeskSlot.ps1 -Modus Genereren -HostNaam deskslot.example.nl -UitvoerBestand .\adfs-deskslot.ps1
powershell -ExecutionPolicy Bypass -File .\Configure-AdfsDeskSlot.ps1 -Modus Genereren -Kort -HostNaam deskslot.example.nl -UitvoerBestand .\adfs-deskslot-kort.ps1
powershell -ExecutionPolicy Bypass -File .\Configure-AdfsDeskSlot.ps1 -Modus Uitvoeren -HostNaam deskslot.example.nl -WhatIf
powershell -ExecutionPolicy Bypass -File .\Configure-AdfsDeskSlot.ps1 -Modus Uitvoeren -HostNaam deskslot.example.nl
```

**Invoer** (alles behalve de hostnaam heeft een standaard): `-HostNaam` (zonder `https://` en zonder pad; geen IP-adres), `-ClientId` (standaard `deskslot-web`), `-GroepId` (standaard `<client-ID>-groep`), `-GroepNaam`, `-ServerNaam` en `-ApiNaam` (standaard afgeleid van het client-ID, zoals `DeskSlot webapplicatie (<client-ID>)` en `DeskSlot API (<client-ID>)`, omdat ADFS een unieke naam per client eist; met vaste namen botste een tweede installatie met de eerste, MSIS7605), `-Namespace` (zonder slash aan het eind; standaard afgeleid van de hostnaam, `deskslot.example.nl` geeft `http://schemas.example.nl/claims`), `-Autoriteit` (alleen om door te geven; standaard afgeleid van ADFS), `-Scopes`, `-Beleid` en `-ExtraRedirectUri` (bijvoorbeeld van een ontwikkel-pc). Een client-ID dat al door een andere toepassing buiten de eigen groep wordt gebruikt, stopt het script zonder wijziging. Hetzelfde geldt voor een naam van een nieuwe servertoepassing of Web API die al bij een andere client in gebruik is: de controle vooraf (ook met `-Controleren`) noemt de naam en de oplossing (`-ServerNaam` of `-ApiNaam`), vóór er iets wordt aangemaakt.

**Bestaande zaken blijven staan.** Per onderdeel kijkt het script eerst of het bestaat. Bestaat het en klopt het: "Bestaat al, niet aangeraakt". Bestaat het met andere waarden: alleen een "Afwijking", niets gewijzigd. Een andere naam is alleen een afwijking als je die naam zelf opgaf (`-GroepNaam`, `-ServerNaam`, `-ApiNaam`); anders meldt het script alleen de naam die in ADFS staat. Redirect-URI's: alleen ontbrekende worden toegevoegd, bestaande nooit verwijderd. Claimregels van een bestaande Web API worden niet overschreven: het script toont welke regels (op `@RuleName`) ontbreken.

**Schakelaars**

| Schakelaar | Betekenis |
|---|---|
| `-WhatIf` | Alleen tonen wat er zou gebeuren; leest wel, wijzigt niets. |
| `-Controleren` | Alleen lezen: de stand per onderdeel (de tabel van 10.6) en wat er zou gebeuren. |
| `-GeenClaimBeschrijvingen` | De claimbeschrijvingen overslaan (ze zijn optioneel, stap 2). |
| `-RegelsToevoegen` | Bij een bestaande Web API de ontbrekende regels **achter** de bestaande zetten, na bevestiging en nadat de oude regels zijn bewaard in `adfs-regels-<client-ID>-<datum>.txt` naast het script. In het gegenereerde bestand staat dit als gemarkeerd blok dat standaard uit staat (`$regelsToevoegen = $false`). |
| `-NieuwGeheim` | Een nieuw clientgeheim voor een bestaande servertoepassing (het oude werkt daarna niet meer); altijd met een aparte bevestiging. Gebruik dit ook als een geheim is gelekt (stap 9). In het gegenereerde bestand standaard uit (`$nieuwGeheim = $false`). |
| `-Verwijderen` | Verwijdert alleen de eigen groep (toestemming, Web API, servertoepassing, groep) en de claimbeschrijvingen van dit script die geen andere toepassing meer gebruikt (10.8); met bevestiging. Werkt ook met `-Modus Genereren` (dan een verwijderscript). |
| `-JaOpAlles` | Niet per wijziging vragen. Een nieuw geheim vraagt dan nog steeds, tenzij ook `-NieuwGeheim` is gegeven. |
| `-Kort` | Alleen met `-Modus Genereren`: het korte bestand hierboven. Zonder `-Modus Genereren`, of met `-Verwijderen`, stopt het script met een melding (het korte bestand heeft het opruimblok al onderaan). |

Zonder `-JaOpAlles` vraagt het script bij elke wijziging `[J]a / [N]ee / [A]lles`.

**Het clientgeheim** wordt alleen gemaakt bij het nieuw aanmaken van de servertoepassing (of met `-NieuwGeheim`). Het verschijnt **eenmalig** op het scherm, met de waarschuwing dat het nergens wordt bewaard: zet het direct in de wachtwoordkluis, nooit in een chat, e-mail, bestand of ticket. Het staat niet in het logbestand van het script (`%TEMP%\deskslot-adfs-<datum>.log`), niet in het gegenereerde bestand, en het script schrijft het rechtstreeks naar de console, zodat het ook niet in een transcript van PowerShell komt (getest met `Start-Transcript`); draai het toch niet met een transcript aan. In een sessie op afstand (`Enter-PSSession`) of in de ISE is die console niet zichtbaar; dan toont het script het geheim via het scherm van de sessie, met een waarschuwing, en mag er zeker geen transcript lopen.

**Bij een fout** zegt het script in gewone taal in welke stap en bij welk commando het misging, wat het betekent (bijvoorbeeld bij MSIS7605: de naam is al in gebruik, kies een andere met `-ServerNaam` of `-ApiNaam`), wat er vóór de fout al wel is aangemaakt of verwijderd, en dat opnieuw draaien veilig is. De ruwe foutmelding van ADFS of PowerShell staat alleen in het logbestand. Het gegenereerde bestand doet hetzelfde.

**Aan het eind** een samenvatting: wat is aangemaakt, wat bestond al, de afwijkingen, en wat je doorgeeft (hostnaam, client-ID, autoriteit, redirect-URI en terugkeeradres, en de claimnamen voor de tab SSO met jullie namespace ingevuld, zoals 10.7). Afsluitcode 0 = gelukt, 1 = gestopt.

**Getest** met nagebootste ADFS-opdrachten onder Windows PowerShell 5.1 in `dotnet test` (`tools\Adfs\tests\Adfs.Tests.ps1`): de claimregels (geen `$`, acht regels, `param = c.Value`), de invoercontrole, "alles bestaat al" (geen enkele schrijvende opdracht), alleen de ontbrekende stappen, redirect-URI's, claimregels met en zonder `-RegelsToevoegen`, het geheim (eenmalig op het scherm, niet in bestand, log of transcript), dezelfde stappen voor beide keuzes, `-WhatIf`, `-Controleren`, `-Verwijderen`, bezette namen en de foutmeldingen. De nagebootste opdrachten hebben dezelfde parametersets als de echte (Microsoft-documentatie), zodat een verkeerde of ontbrekende parameter of een aanroep via de pijplijn in de test faalt.

**Getest** op een ADFS-server met Server Core: `-Controleren`, uitvoeren, opnieuw uitvoeren (alles "bestaat al"), een ontbrekende regel aanvullen met `-RegelsToevoegen` (met back-upbestand), `-NieuwGeheim` (`Set-AdfsServerApplication -ResetClientSecret` geeft het nieuwe geheim terug; het geheim staat niet in het log) en de eigenschapsnamen van de echte ADFS-objecten. Ook getest: `-WhatIf`, genereren (en het gegenereerde bestand uitvoeren), `-Verwijderen` (de toestemming wordt ingetrokken met `-TargetClientRoleIdentifier` en `-TargetServerRoleIdentifier`, niet via de pijplijn), de controle op een bezette naam (MSIS7605), en het geheim in een sessie op afstand (`Enter-PSSession`). **Niet getest:** de PowerShell ISE, en een fout van ADFS midden in een stap (de vertaling in gewone taal met `Show-Failure`; alleen met nagebootste opdrachten getest).

**Het korte bestand (`-Kort`)** is getest met dezelfde nagebootste opdrachten: het parseert, het geeft precies dezelfde wijzigende opdrachten met dezelfde waarden, in dezelfde volgorde en met dezelfde eindstand als Uitvoeren op een lege ADFS, de claimregels zijn na invullen gelijk aan die van de lange versie en bevatten geen `$`, er staat geen geheim in (het geheim eenmalig op het scherm, niet in een transcript), elk onderdeel heeft uitleg, het blijft binnen 100 regels buiten de claimregels, en het opruimblok haalt alles weer weg. **Getest** in een sessie op afstand op een ADFS-server met Server Core: maken, de foutmelding zonder `-Modus Genereren`, uitvoeren, controleren met `Get-Adfs…` en `-Controleren`, en het opruimblok. In een sessie op afstand worden letters met een accent verkeerd getoond; daarom bevat de uitvoer van het script naar het scherm geen letters met een accent ("eenmalig" in plaats van "één keer", "voor" in plaats van "vóór").

De rest van sectie 10 beschrijft dezelfde stappen met de hand: als achtergrond, om het gegenereerde bestand te begrijpen, en om de uitkomst te controleren. Wil je het handwerk niet zelf uit deze blokken samenstellen, laat het script dan een kort bestand maken met `-Modus Genereren -Kort` (10.0): dezelfde opdrachten, met jullie waarden ingevuld. De commando's van het script zijn de bron; staat hieronder iets anders, dan geldt het script.

**Bronnen** (Microsoft-documentatie): de [ADFS-module](https://learn.microsoft.com/powershell/module/adfs/) met de opdrachten hieronder (elke opdracht is gelinkt bij de stap), [The Role of the Claim Rule Language](https://learn.microsoft.com/windows-server/identity/ad-fs/technical-reference/the-role-of-the-claim-rule-language) voor de taal van de claimregels, en [AD FS OpenID Connect/OAuth Flows and Application Scenarios](https://learn.microsoft.com/windows-server/identity/ad-fs/overview/ad-fs-openid-connect-oauth-flows-scenarios) voor de opzet met een Application Group.

> **Wat is getest en wat niet.** **Getest** (ADFS op Windows Server Core, alleen PowerShell): 10.1 tot en met 10.4, 10.6 en 10.7, met daarna aanmelden en afmelden met SSO vanaf een IIS-server, met de verbindingstest en het terugkeeradres (zie ook de waarschuwingen in 10.1 en 10.3); verder dezelfde opdrachten in TECHNISCHE-NASLAG 8.8, `Set-AdfsServerApplication -RedirectUri` (stap 3b) en `-ResetClientSecret` (stap 9). **Niet getest** (alleen uit de Microsoft-documentatie): het bijwerken met `Set-AdfsWebApiApplication` (10.5), alles in 10.8 (verwijderen, ook de controle of een claimtype nog wordt gebruikt), en de vorm met `$app` in 10.3, stap 3. Elke stap zegt het nog eens.

### 10.1 Eén blok met de waarden

Vul dit blok in en plak het als eerste in hetzelfde PowerShell-venster; alle opdrachten hieronder gebruiken alleen deze variabelen. De waarden hieronder zijn **voorbeelden**; gebruik jullie eigen namen, de eigen hostnaam van de applicatie en een eigen namespace voor de claimtypen. Het clientgeheim staat **niet** in dit blok.

```
$groepNaam   = "DeskSlot"      # naam van de Application Group (zichtbaar in de console)
$groepId     = "deskslot-web-groep"                # ApplicationGroupIdentifier (uniek)
$serverNaam  = "DeskSlot webapplicatie"            # naam van de server application
$apiNaam     = "DeskSlot API"                      # naam van de Web API
$clientId    = "deskslot-web"                      # Client Identifier (ook de identifier van de Web API, zie stap 3.5); uniek in ADFS
$hostnaam    = "deskslot.voorbeeld.nl"             # de vaste hostnaam van de applicatie
$redirectUri = "https://$hostnaam/signin-oidc"         # redirect URI (stap 3)
$terugkeer   = "https://$hostnaam/"                    # terugkeeradres na afmelden, met de slash (stap 3b)
$beleid      = "Permit everyone"                       # toegangsbeleid (stap 3.6)
$scopes      = "openid", "profile", "email", "allatclaims"   # toegestane scopes (stap 3.7)
$ns          = "http://schemas.voorbeeld.nl/claims"    # eigen namespace van de organisatie (vrije keuze, wordt nooit opgevraagd); dezelfde namen op de tab SSO
$adfs        = "https://adfs.voorbeeld.nl/adfs"        # autoriteit voor de applicatie (alleen om door te geven, stap 7)
```

- **Het client-ID en de identifier van de Web API moeten uniek zijn in ADFS.** Bestaat er al een toepassing met dezelfde identifier (bijvoorbeeld een eerdere opzet of een proef), kies dan een andere, of verwijder eerst bewust de oude (10.8). Controle vooraf: 10.3, stap 1.
- **De namespace (`$ns`) is een vrije keuze** (stap 2): een unieke naam van de organisatie, geen adres dat iets ophaalt. Voer op de tab SSO exact dezelfde claimnamen in (10.7).
- **Je begint met niets**: een beheerder die deze applicatie voor het eerst aansluit, heeft in ADFS nog niets van deze applicatie; alles hieronder maak je zelf.

De eigen claimtypen (stap 2) en de claimregels (stap 4), als tekst. Plak ook dit blok.

> **Let op bij het plakken.** Elke voorwaarde `c:[…]` en elke `=> issue(…)` staat op **één regel**, ook als die lang is; in de PDF breken ze om, maar in de Markdown-bron niet. Kopieer de regels uit de Markdown-bron (of uit dit document in een editor zonder regelafbreking), **niet** via een document of PDF met automatische regelafbreking: dan krijg je harde regeleinden mee en klopt de regel niet meer. `@"` moet het **laatste teken op zijn regel** zijn (de eerste regel eindigt op `@"`), en `"@` staat **vooraan op een eigen regel, zonder inspringing**. Gebruik `@"` met dubbele aanhalingstekens: alleen dan vult PowerShell `$ns` in. De ADFS-regeltaal zelf kent geen `$` (`param = c.Value`, zonder `$`); een `$` in de regels geeft bij `Add-AdfsWebApiApplication` de fout `POLICY0002 … Error token: $`.

```
$claimTypen = @(
    @{ Naam = "DeskSlot samaccountname"; Type = "$ns/samaccountname" },
    @{ Naam = "DeskSlot company";        Type = "$ns/company" },
    @{ Naam = "DeskSlot department";     Type = "$ns/department" },
    @{ Naam = "DeskSlot givenName";      Type = "$ns/givenname" },
    @{ Naam = "DeskSlot objectGUID";     Type = "$ns/objectguid" },
    @{ Naam = "DeskSlot ConsistencyGuid (optioneel)"; Type = "$ns/consistencyguid" }
)

$regels = @"
@RuleName = "Kern: upn, e-mail, naam en samaccountname"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("http://schemas.xmlsoap.org/ws/2005/05/identity/claims/upn", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/emailaddress", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims/name", "$ns/samaccountname"), query = ";userPrincipalName,mail,displayName,sAMAccountName;{0}", param = c.Value);

@RuleName = "Organisatie (company)"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("$ns/company"), query = ";company;{0}", param = c.Value);

@RuleName = "Afdeling (department)"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("$ns/department"), query = ";department;{0}", param = c.Value);

@RuleName = "Voornaam (givenName)"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("$ns/givenname"), query = ";givenName;{0}", param = c.Value);

@RuleName = "objectGUID"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("$ns/objectguid"), query = ";objectGUID;{0}", param = c.Value);

@RuleName = "ConsistencyGuid (optioneel)"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(store = "Active Directory", types = ("$ns/consistencyguid"), query = ";mS-DS-ConsistencyGuid;{0}", param = c.Value);

@RuleName = "Windows-accountnaam doorgeven"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/windowsaccountname", Issuer == "AD AUTHORITY"]
 => issue(claim = c);

@RuleName = "Primaire SID doorgeven"
c:[Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/primarysid", Issuer == "AD AUTHORITY"]
 => issue(claim = c);
"@
```

Controleer de regels vóór je ze gebruikt (verandert niets):

```
$regels -match '\$'                                  # moet False geven: geen $ meer in de regels
([regex]::Matches($regels,'@RuleName')).Count        # moet 8 geven: acht regels
```

Geeft de eerste regel `True`, dan is `$ns` niet ingevuld (bijvoorbeeld omdat `$ns` nog niet bestond, `@"` niet het laatste teken op zijn regel was, of de here-string enkele aanhalingstekens `@'` had) of staat er een `$` in een regel. Plak het blok dan opnieuw. Geeft de tweede regel niet 8, dan is er bij het plakken iets weggevallen of afgebroken.

Dit zijn dezelfde regels als in stap 4 en in TECHNISCHE-NASLAG 8.8 (getest), alleen met `$ns` in plaats van de vaste namespace. **Waarom gesplitst:** zie stap 4. Gebruikt de applicatie bij het echte aansluiten minder gegevens (de app bewaart zo weinig mogelijk persoonsgegevens), haal dan de regels weg die niet nodig zijn (bijvoorbeeld afdeling, de SID's en de ConsistencyGuid), en ook de bijbehorende claimtypen uit `$claimTypen`. Tip: alle opdrachten die iets wijzigen kennen `-WhatIf` (Microsoft-documentatie); draai een stap eerst met `-WhatIf` om te zien wat hij zou doen.

### 10.2 (a) Claimtypen toevoegen (stap 2)

**Optioneel** (stap 2): een claimbeschrijving is niet nodig om de claim uit te geven, alleen voor publicatie in de metadata en netjes beheer (met één ADFS-versie getest, niet met elke). Opdrachten: [Get-AdfsClaimDescription](https://learn.microsoft.com/powershell/module/adfs/get-adfsclaimdescription) en [Add-AdfsClaimDescription](https://learn.microsoft.com/powershell/module/adfs/add-adfsclaimdescription); getest. Een claimtype dat al bestaat (met hetzelfde type) slaat de opdracht over; `-IsAccepted $false -IsOffered $false` is hetzelfde als de twee uitgevinkte vakjes "Publish this claim description in federation metadata…" in de console.

```
foreach ($c in $claimTypen) {
    if (Get-AdfsClaimDescription | Where-Object { $_.ClaimType -eq $c.Type }) { "Bestaat al: $($c.Type)" }
    else { Add-AdfsClaimDescription -Name $c.Naam -ClaimType $c.Type -IsAccepted $false -IsOffered $false; "Toegevoegd: $($c.Type)" }
}
```

Je moet per claimtype "Bestaat al" of "Toegevoegd" zien. Voor een beheerder die vanaf nul begint, is "Toegevoegd" bij alle zes normaal. Controle: `Get-AdfsClaimDescription | Where-Object { $_.ClaimType -like "$ns/*" } | Format-Table Name, ClaimType`.

### 10.3 (b) De Application Group, de server application en de Web API (stap 3)

Opdrachten: [Get-AdfsApplicationGroup](https://learn.microsoft.com/powershell/module/adfs/get-adfsapplicationgroup), [New-AdfsApplicationGroup](https://learn.microsoft.com/powershell/module/adfs/new-adfsapplicationgroup), [Get-AdfsServerApplication](https://learn.microsoft.com/powershell/module/adfs/get-adfsserverapplication), [Add-AdfsServerApplication](https://learn.microsoft.com/powershell/module/adfs/add-adfsserverapplication), [Get-AdfsWebApiApplication](https://learn.microsoft.com/powershell/module/adfs/get-adfswebapiapplication), [Add-AdfsWebApiApplication](https://learn.microsoft.com/powershell/module/adfs/add-adfswebapiapplication), [Get-AdfsApplicationPermission](https://learn.microsoft.com/powershell/module/adfs/get-adfsapplicationpermission) en [Grant-AdfsApplicationPermission](https://learn.microsoft.com/powershell/module/adfs/grant-adfsapplicationpermission). Alles in 10.3 is **getest**, behalve de vorm met `$app` in stap 3.

**1. Controleer eerst of er al iets bestaat** (verandert niets):

```
Get-AdfsApplicationGroup -ApplicationGroupIdentifier $groepId -ErrorAction SilentlyContinue
Get-AdfsServerApplication -Identifier $clientId -ErrorAction SilentlyContinue
Get-AdfsWebApiApplication -Identifier $clientId -ErrorAction SilentlyContinue
Get-AdfsApplicationPermission -ClientRoleIdentifiers $clientId -ErrorAction SilentlyContinue
```

Geven alle vier niets terug, dan is er nog niets en volg je 2 tot en met 5. Geeft een van de vier wel iets terug, maak dat onderdeel dan **niet** opnieuw aan, maar werk het bij (10.4 voor de redirect URI's, 10.5 voor de regels) of kies een andere `$groepId` en `$clientId`. Gebruikt een **ander** systeem die identifiers al, kies dan altijd andere (zie 10.9).

**2. De Application Group:**

```
New-AdfsApplicationGroup -Name $groepNaam -ApplicationGroupIdentifier $groepId
```

**3. De server application met een gegenereerd clientgeheim**, met de redirect URI en meteen het terugkeeradres na afmelden (stap 3b):

```
$app = Add-AdfsServerApplication -Name $serverNaam -ApplicationGroupIdentifier $groepId -Identifier $clientId -RedirectUri $redirectUri, $terugkeer -GenerateClientSecret
$app.ClientSecret
```

> **Waarschuwing: het clientgeheim verschijnt eenmalig.** De eerste regel zet het resultaat in `$app` (dan staat het niet met de rest van de uitvoer op het scherm); de tweede toont alleen het geheim. ADFS toont het daarna nooit meer. Zet het **direct in de wachtwoordkluis** of een beveiligd bericht voor de applicatiebeheerder (stap 7), en **nooit** in een chat, e-mail, bestand, script, document, ticket, commitmelding of de repository; ook niet "even" om het door te sturen. Is het toch ergens terechtgekomen, vervang het dan meteen (10.9). Draai deze opdracht niet terwijl `Start-Transcript` aan staat. Het geheim staat niet in de opdracht zelf, dus ook niet in de geschiedenis van PowerShell. Daarna: `Remove-Variable app` en `Clear-Host`, en sluit het venster als je klaar bent. Getest is de opdracht zonder `$app =` (het geheim staat dan bij `ClientSecret` in de uitvoer); de vorm met `$app` is **niet getest**. Toont `$app.ClientSecret` niets, maak dan direct een nieuw geheim met `Set-AdfsServerApplication -TargetIdentifier $clientId -ResetClientSecret` (dat toont het nieuwe geheim).
>
> **Geheim kwijt, of vergeten te kopiëren?** Het oude geheim is niet terug te halen. Maak een nieuw (stap 9, getest): `Set-AdfsServerApplication -TargetIdentifier $clientId -ResetClientSecret` (getest met `-TargetName` en de naam van de server application; beide parameters staan in de Microsoft-documentatie). Het nieuwe geheim staat weer eenmalig in de uitvoer; voer het daarna in op de tab SSO.

**4. De Web API**, met **dezelfde identifier als de client** (dan is `aud` in het id_token de client-ID, die de applicatie controleert), het toegangsbeleid en de claimregels uit 10.1 (stap 3.5, 3.6 en 4):

```
Add-AdfsWebApiApplication -Name $apiNaam -ApplicationGroupIdentifier $groepId -Identifier $clientId -AccessControlPolicyName $beleid -IssuanceTransformRules $regels
```

**5. De toestemming met de toegestane scopes** (stap 3.7). `allatclaims` zorgt dat de claims uit de regels in het id_token komen:

```
Grant-AdfsApplicationPermission -ClientRoleIdentifier $clientId -ServerRoleIdentifier $clientId -ScopeNames $scopes
```

> **Fout `MSIS7625: ServerRoleIdentifier should be a valid Relying Party identifier`?** Dan bestaat de Web API niet, meestal omdat stap 4 is mislukt (bijvoorbeeld met `POLICY0002 … Error token: $` door een fout in `$regels`). Controleer eerst: `Get-AdfsWebApiApplication -Identifier $clientId` geeft niets terug. **Herstel zonder alles te verwijderen:** maak `$regels` opnieuw (10.1, met de controle erna), en voer alleen stap 4 (`Add-AdfsWebApiApplication`) en stap 5 (`Grant-AdfsApplicationPermission`) opnieuw uit. De Application Group en de server application (met het geheim) blijven staan. Zo getest.

### 10.4 (c) Het terugkeeradres na afmelden (stap 3b)

Bij een nieuwe registratie zit het terugkeeradres al in 10.3, stap 3. Bij een **bestaande** server application (of om een adres toe te voegen, bijvoorbeeld voor de ontwikkel-pc): `Set-AdfsServerApplication -RedirectUri` **vervangt de hele lijst**, dus neem de bestaande adressen mee. Opdrachten: [Get-AdfsServerApplication](https://learn.microsoft.com/powershell/module/adfs/get-adfsserverapplication) en [Set-AdfsServerApplication](https://learn.microsoft.com/powershell/module/adfs/set-adfsserverapplication); **getest** (met `-Name`/`-TargetName`; hieronder met de client-ID, wat volgens de documentatie hetzelfde doet):

```
$lijst = @((Get-AdfsServerApplication -Identifier $clientId).RedirectUri)
foreach ($u in $redirectUri, $terugkeer) { if ($lijst -notcontains $u) { $lijst += $u } }
Set-AdfsServerApplication -TargetIdentifier $clientId -RedirectUri $lijst
(Get-AdfsServerApplication -Identifier $clientId).RedirectUri
```

De laatste regel toont de lijst: daar moeten `…/signin-oidc` en het terugkeeradres (met slash) in staan, en alle adressen die er al waren.

### 10.5 (d) De claimregels (stap 4)

Bij een nieuwe registratie zijn de regels al meegegeven in 10.3, stap 4 (getest). **Regels bijwerken** van een bestaande Web API (bijvoorbeeld na het weghalen van een claim): `Set-AdfsWebApiApplication -IssuanceTransformRules` **vervangt alle regels** door de nieuwe tekst. Opdracht: [Set-AdfsWebApiApplication](https://learn.microsoft.com/powershell/module/adfs/set-adfswebapiapplication); **niet getest**. Bewaar vooraf de huidige regels in het venster, zodat je terug kunt:

```
$vorige = (Get-AdfsWebApiApplication -Identifier $clientId).IssuanceTransformRules
Set-AdfsWebApiApplication -TargetIdentifier $clientId -IssuanceTransformRules $regels
```

Terug naar de vorige regels: `Set-AdfsWebApiApplication -TargetIdentifier $clientId -IssuanceTransformRules $vorige`. De taal van de regels: [The Role of the Claim Rule Language](https://learn.microsoft.com/windows-server/identity/ad-fs/technical-reference/the-role-of-the-claim-rule-language). Een regel met `store = "Active Directory"` haalt attributen op met de Windows-accountnaam (`param = c.Value`); `issue(claim = c)` geeft een binnenkomende claim ongewijzigd door.

### 10.6 (e) Controleren

Alles hieronder verandert niets. **Niet getest** (de opdrachten en hun parameters komen uit de Microsoft-documentatie; welke eigenschappen precies worden getoond, kan per ADFS-versie verschillen, daarom `Format-List *` waar je alles wilt zien).

```
Get-AdfsApplicationGroup -ApplicationGroupIdentifier $groepId | Format-List *
Get-AdfsServerApplication -Identifier $clientId | Format-List Name, Identifier, ApplicationGroupIdentifier, RedirectUri
Get-AdfsWebApiApplication -Identifier $clientId | Format-List Name, Identifier, AccessControlPolicyName
(Get-AdfsWebApiApplication -Identifier $clientId).IssuanceTransformRules
Get-AdfsApplicationPermission -ClientRoleIdentifiers $clientId | Format-List *
Get-AdfsClaimDescription | Where-Object { $_.ClaimType -like "$ns/*" } | Format-Table Name, ClaimType
```

**Vergelijken met de console** (Application Groups → dubbelklik op de groep):

| In de console | In PowerShell |
|---|---|
| De groep met de naam `$groepNaam` | `Get-AdfsApplicationGroup`: dezelfde naam en identifier |
| Server application → **Client Identifier** en **Redirect URI** | `Get-AdfsServerApplication`: `Identifier` en `RedirectUri` (met `…/signin-oidc` en het terugkeeradres) |
| Web API → tab **Identifiers** | `Get-AdfsWebApiApplication`: `Identifier` gelijk aan `$clientId` |
| Web API → tab **Access control policy** | `AccessControlPolicyName`: `$beleid` |
| Web API → tab **Issuance Transform Rules** | `IssuanceTransformRules`: acht regels met dezelfde namen als `@RuleName` |
| Web API → tab **Client Permissions**: de server application met de scopes | `Get-AdfsApplicationPermission`: `$clientId` als client en server, met `openid`, `profile`, `email` en `allatclaims` |
| Service → **Claim Descriptions** | `Get-AdfsClaimDescription`: de eigen claimtypen onder `$ns` |

Daarna in de applicatie: tab **SSO** → **Verbinding testen**, aanmelden met SSO, en op de ontwikkel-pc `/dev/claims` (stap 8).

### 10.7 Gegevens doorgeven

Zoals stap 7: de autoriteit (`$adfs`; de applicatie leest `$adfs/.well-known/openid-configuration`), `$clientId`, het clientgeheim via een veilig kanaal, `$redirectUri` en `$terugkeer`, en de claimnamen. Op de tab **SSO** van de applicatie (zo getest; `<ns>` is jullie `$ns`):

| Veld op de tab SSO | Waarde |
|---|---|
| Sleutel | `<ns>/objectguid` |
| E-mail | `email` |
| Naam | `unique_name` |
| Organisatie | `<ns>/company` |
| Afdeling | `<ns>/department` |
| Gebruikersnaam (optioneel) | `<ns>/samaccountname` |
| Voornaam (optioneel, voor de aanhef in de e-mails) | `<ns>/givenname` |
| Scopes | `openid profile email allatclaims` |

### 10.8 Alles weer verwijderen

Opdrachten: [Revoke-AdfsApplicationPermission](https://learn.microsoft.com/powershell/module/adfs/revoke-adfsapplicationpermission), [Remove-AdfsWebApiApplication](https://learn.microsoft.com/powershell/module/adfs/remove-adfswebapiapplication), [Remove-AdfsServerApplication](https://learn.microsoft.com/powershell/module/adfs/remove-adfsserverapplication), [Remove-AdfsApplicationGroup](https://learn.microsoft.com/powershell/module/adfs/remove-adfsapplicationgroup) en [Remove-AdfsClaimDescription](https://learn.microsoft.com/powershell/module/adfs/remove-adfsclaimdescription). **Niet getest.** Gebruikers kunnen daarna niet meer met SSO aanmelden bij de applicatie; het lokale noodaccount blijft werken. Controleer eerst met 10.6 dat de variabelen naar **jullie** groep wijzen, en draai elke regel eerst met `-WhatIf`.

```
Revoke-AdfsApplicationPermission -TargetClientRoleIdentifier $clientId -TargetServerRoleIdentifier $clientId
Remove-AdfsWebApiApplication -TargetIdentifier $clientId
Remove-AdfsServerApplication -TargetIdentifier $clientId
Remove-AdfsApplicationGroup -TargetApplicationGroupIdentifier $groepId
```

De toestemming trek je in met beide identifiers en niet via de pijplijn (`Get-AdfsApplicationPermission … | Revoke-AdfsApplicationPermission` faalt; het script doet het zo). De Microsoft-documentatie zegt niet of het verwijderen van de groep ook de onderdelen erin verwijdert; daarom eerst de toestemming en de onderdelen apart, en de groep als laatste. Controle: de vier opdrachten van 10.3, stap 1, geven niets meer terug.

**Claimtypen alleen verwijderen als niets anders ze gebruikt.** Claimtypen gelden voor de hele ADFS-farm. Kijk eerst of een regel van een andere toepassing ze noemt (Web API's, relying party trusts en de acceptatieregels van claims provider trusts):

```
foreach ($c in $claimTypen) {
    $gebruik = @(Get-AdfsWebApiApplication | Where-Object { "$($_.IssuanceTransformRules)" -like "*$($c.Type)*" }) +
               @(Get-AdfsRelyingPartyTrust | Where-Object { "$($_.IssuanceTransformRules)" -like "*$($c.Type)*" }) +
               @(Get-AdfsClaimsProviderTrust | Where-Object { "$($_.AcceptanceTransformRules)" -like "*$($c.Type)*" })
    if ($gebruik.Count -gt 0) { "Blijft staan (gebruikt door $($gebruik.Name -join ', ')): $($c.Type)" }
    else { "Niet meer gebruikt: $($c.Type)" }
}
```

Verwijder alleen wat "Niet meer gebruikt" is, één voor één: `Remove-AdfsClaimDescription -TargetClaimType "<type>"`. Twijfel je, laat het claimtype dan staan; een ongebruikt claimtype doet niets.

### 10.9 Op een ADFS die door een ander team wordt beheerd

- **Overschrijf nooit bestaande Application Groups, toepassingen of claimregels.** `Set-AdfsWebApiApplication -IssuanceTransformRules` vervangt álle regels en `Set-AdfsServerApplication -RedirectUri` de hele lijst; gebruik ze alleen op de groep die je zelf hebt gemaakt, en bewaar vooraf de oude waarde (10.5, 10.4).
- Kies identifiers en namen die nog niet bestaan (10.3, stap 1) en die duidelijk bij deze applicatie horen; gebruik nooit `-AllowAllRegisteredClients` bij `Grant-AdfsApplicationPermission`.
- Verwijder of wijzig geen claimtypen die je niet zelf hebt toegevoegd; ze kunnen door andere toepassingen worden gebruikt (10.8).
- Draai elke wijzigende opdracht eerst met `-WhatIf`, spreek een moment af met de beheerder van ADFS, en geef het clientgeheim alleen via het afgesproken veilige kanaal door.
- **Een nieuw clientgeheim** (verloren, of gelekt in een chat, e-mail, bestand of ticket): `Set-AdfsServerApplication -TargetIdentifier $clientId -ResetClientSecret`. Het nieuwe geheim staat eenmalig in de uitvoer; zet het direct in de kluis en daarna op de tab SSO. Een gelekt geheim wordt **altijd** zo vervangen, ook als het lek klein lijkt (stap 9).
- Het toegangsbeleid (`$beleid`) en de keuze voor MFA bepaalt het ADFS-team (stap 3.6).
