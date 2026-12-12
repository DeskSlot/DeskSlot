# Handleiding inrichting en overdracht

**Stand:** 12 december 2026, versie 0.2.0. **Voor wie:** de applicatiebeheerder die de app na de installatie inricht, met de Exchange- en AD-beheerder voor hoofdstuk 4. **Duur:** ongeveer een dag, verspreid over de week (Exchange past rechten pas na een kwartier toe; de back-up loopt 's nachts).

**De naam van de app.** In deze handleiding heet de app **DeskSlot**.

**Voorwaarde:** de app is geïnstalleerd en je kunt inloggen op `https://<hostnaam>/admin/` (de [Handleiding installatie](HANDLEIDING-INSTALLATIE.md)).

**Wat je na afloop hebt:** een ingerichte app, gekoppeld aan SSO en Exchange, met back-up en bewaking, klaar om over te dragen aan de Servicedesk. Wat een functioneel beheerder daarna dagelijks doet, staat in de [Handleiding functioneel beheer](HANDLEIDING-FUNCTIONEEL-BEHEER.md); het werk aan de balie in de [Handleiding balie](HANDLEIDING-BALIE.md).

## Gegevens die je nodig hebt

| Plaatshouder | Wat | Voorbeeld | Jouw waarde |
|---|---|---|---|
| `<hostnaam>` | De vaste naam van de app | `deskslot.example.nl` | |
| `<DOMEIN>\<serviceaccount>` | Het serviceaccount van de app pool | `VOORBEELD\svc-deskslot` | |
| `<balie-postbus>` | Het adres van de gedeelde postbus van de balie | `balie@example.nl` | |
| `<ews-url>` | Het EWS-adres van Exchange | `https://mail.example.nl/EWS/Exchange.asmx` | |
| `<ews-hostnaam>` | De hostnaam uit dat adres | `mail.example.nl` | |
| `<ontvangstdomeinen>` | De e-maildomeinen van de gebruikers | `example.nl` | |
| `<beheernetwerk>` | De adressen van de vaste beheerwerkplekken of beheerservers van beheerders en balie | `192.0.2.0/24` | |
| `<topdesk-host>` | De naam van TOPdesk (alleen met de TOPdesk-koppeling) | `topdesk.example.nl` | |

## 1. De afvinklijst

Werk in deze volgorde: eerst de basis, dan SSO, dan Exchange, dan de rest. Elke rij staat verderop uitgelegd.

Het beheer heeft links een menu met de pagina's, in vier groepen (Dagelijks werk, Inrichting, Koppelingen, Beheer). Op een smal scherm staat het menu achter de knop **Menu**. Sommige pagina's hebben bovenaan tabbladen; een tabblad met instellingen heeft zijn eigen knop **Opslaan**, die alleen dat tabblad opslaat. **Uitloggen** staat rechtsboven. Boven een lijst staat een werkbalk met de knoppen voor de hele pagina (bijvoorbeeld **Nieuwe dienst** of **Exporteren naar Excel**); de knoppen die bij één regel horen, staan in die regel. Bij **Diensten** en **Gebruikers** open je een regel door op de naam te klikken: rechts verschijnt een paneel (op een smaller scherm in plaats van de lijst, met **Terug naar de lijst**).

De pagina **Overzicht en export** en de export naar Excel en CSV hebben een kolom **Gebruikersnaam**: de gebruikersnaam uit de aanmelding (bijvoorbeeld de korte aanmeldnaam uit Active Directory). In eerdere versies heette die kolom *Vierlettercode*. Sinds de kolom **Geannuleerd door** (na Status) staat **Keer niet verschenen** één kolom verder. Heb je een eigen Excel-sjabloon dat op de kolomkop of de plaats van een kolom zoekt, pas dat dan aan.

| Wat | Waar in de app | Aanbevolen | Klaar |
|---|---|---|---|
| Organisatienaam en tijdzone | Instellingen, tabblad Algemeen | Jullie naam; *Europe/Amsterdam* | ☐ |
| Webadres van de app | Instellingen, tabblad Algemeen | `https://<hostnaam>/`, dezelfde naam als bij SSO | ☐ |
| IP-beperking | Instellingen, tabblad Algemeen | Alleen `<beheernetwerk>` | ☐ |
| Regels: openingstijden, plekken, pauzes, stap voor begintijden | Regels en capaciteit | Volgens de balie; stap 15 minuten | ☐ |
| Boekingsvenster en voorbereidingstijd | Regels en capaciteit | 1 dag tot 9 weken vooruit; 0 tot 30 minuten | ☐ |
| Gesloten dagen en afwijkingen | Regels en capaciteit | Feestdagen | ☐ |
| Diensten met toegang en tekst | Diensten | Eén dienst per soort en ronde | ☐ |
| Startpagina en mededeling | Startpagina, tabbladen Teksten en Mededeling | Een korte uitleg | ☐ |
| Logo voor de PDF's | Instellingen, tabblad Logo | PNG van de organisatie | ☐ |
| SSO | SSO | Getest en aan | ☐ |
| Rollen en toegestane organisaties | Gebruikers (paneel per gebruiker; tabblad Toegang) | Minstens twee beheerders met SSO | ☐ |
| Rechten in Exchange | Exchange Management Shell | Full Access en Send As op alleen de balie-postbus | ☐ |
| Agendakoppeling | Agenda en e-mail, tabblad Verbinding | Getest en aan | ☐ |
| TOPdesk (als jullie het gebruiken) | TOPdesk, tabbladen Verbinding en Filter; Diensten, tabblad Middelen | Getest; eerst Test een gebruiker, dan het filter aan | ☐ |
| Herinneringen, opnieuw uitnodigen, annuleren door de balie, dagrapport | Agenda en e-mail, tabbladen Herinneringen, Opnieuw uitnodigen, Annuleren door de balie en Dagrapport | Testmail gelukt | ☐ |
| Back-up | Instellingen, tabblad Back-up | Aan, 01:30 | ☐ |
| Bewaartermijn | Instellingen, tabblad Bewaartermijn | 12 maanden; eerst Voorbeeld | ☐ |
| Gegevensoverzicht naar de FG | Gegevensoverzicht | Afgedrukt | ☐ |
| Eén werkproces | Op de server, controle | *Maximum Worker Processes* 1, geen overlappende recycle | ☐ |
| Overdracht | Hoofdstuk 6 | Alles afgevinkt | ☐ |

## 2. De basis

**Wie:** applicatiebeheerder.

1. Pagina **Instellingen**, tabblad **Algemeen**: vul de **organisatienaam**, de **tijdzone** en het **webadres van de app** `https://<hostnaam>/` in en sla op. Het webadres is de link in de afspraak en in alle e-mails. Gebruik dezelfde hostnaam als de binding in IIS en de redirect-URI bij de SSO-aanbieder.
   Verwacht: geen melding onder het webadres. Staat er dat het webadres niet de naam is waarop je het beheer gebruikt, open het beheer dan via `https://<hostnaam>/admin/` of verbeter het webadres.
2. Op hetzelfde tabblad: **Toegestane IP-adressen en ranges voor lokaal inloggen en beheer**. Zet hier alleen `<beheernetwerk>`. Komen gebruikers via een ZTNA-firewall of een proxy, dan ziet de app voor hen allemaal het adres van die firewall of proxy. Laat beheerders en baliemedewerkers daarom werken via vaste beheerwerkplekken of beheerservers die rechtstreeks bij de server komen, en zet alleen die adressen in de IP-beperking, nooit het adres van de firewall of proxy.
   **Let op:** sluit je je eigen adres uit, dan waarschuwt de app eerst. Ben je toch buitengesloten: zie "Gaat het mis?" in hoofdstuk 8 van de installatiehandleiding.
3. Pagina **Regels en capaciteit**: openingstijden, pauzes, het aantal plekken aan de balie, de marge tussen afspraken, de stap voor begintijden (standaard 15 minuten; zie de [Handleiding functioneel beheer](HANDLEIDING-FUNCTIONEEL-BEHEER.md), kopje "De stap voor begintijden kiezen"), het boekingsvenster (minimaal dagen vooruit, maximaal weken vooruit), de minimale voorbereidingstijd, gesloten dagen en afwijkingen (een ander aantal plekken op een dag of dagdeel, met een reden). Sla op.
   Verwacht: geen melding. Een kort venster (minder dan 7 dagen) vraagt een bevestiging.
4. Pagina **Diensten**: in het blok *Niet actief* staan al zes voorbeelddiensten (laptop, telefoon, monitor en tablet); gebruikers zien ze niet. Pas ze aan en zet ze op **Actief**, of verwijder ze. Maak met **Nieuwe dienst** (in de werkbalk) per soort (bijvoorbeeld *Laptop vervangen*) een dienst, met een ondertitel per ronde (bijvoorbeeld het jaar). In het paneel staan drie tabbladen: **Algemeen** (naam, duur, instructies, icoon, planning), **Toegang** (wie de dienst mag boeken, op organisatie en afdeling; persoonlijke uitzonderingen maak je per persoon en die worden direct opgeslagen) en **Afspraaktekst** (zo nodig de **tekst van de afspraak**). Zet **Actief** aan als alles klopt. **Opslaan** onderaan het paneel bewaart de hele dienst, van alle drie de tabbladen.
5. Pagina **Startpagina**, tabblad **Teksten**: de titel en de uitleg boven de tegels. Op het tabblad **Mededeling** zet je een balk op de gebruikerspagina (standaard uit).
6. Pagina **Instellingen**, tabblad **Logo**: kies een PNG of JPEG (hooguit 512 KB). Het logo komt rechtsboven op elke PDF.

## 3. SSO en de eerste beheerders

**Wie:** applicatiebeheerder.

1. Pagina **SSO**: is SSO nog niet aan, volg dan hoofdstuk 9 van de [Handleiding installatie](HANDLEIDING-INSTALLATIE.md).
2. Pagina **SSO**, tabblad **Claims**: controleer de claims en klik **Opslaan** op dat tabblad.
   - *Naam* moet de leesbare weergavenaam zijn (in Active Directory `displayName`). Die naam ziet de balie in de lijst van een dag, de PDF en de rapporten.
   - *Voornaam* is optioneel. Met een voornaam begint een e-mail met "Beste Jan,". Zonder voornaam gebruikt de app het deel na de komma van de naam ("Vries, Jan de" wordt "Beste Jan de,"), of de hele naam. Vraag de ADFS-beheerder de regel *Voornaam (givenName)* (zie de [ADFS-handleiding](INSTRUCTIES-ADFS.md), kopje "Claimregels instellen (de gegevens die de applicatie ontvangt)") en vul de claim in die je terugkrijgt, bijvoorbeeld `<ns>/givenname`.

   Verwacht: na een nieuwe aanmelding staat de voornaam in het paneel van de gebruiker (pagina **Gebruikers**). De voorbeeldweergave van de afspraak begint met "Beste Jan,".
   **Gaat het mis?** Geen voornaam in het paneel: meld je opnieuw aan (de gegevens komen alleen bij een aanmelding binnen). Blijft het leeg, vraag de ADFS-beheerder of de regel bij de Web API staat en of `givenName` in Active Directory gevuld is.
3. Laat de toekomstige beheerders en baliemedewerkers één keer inloggen met SSO. Daarna staan ze op de pagina **Gebruikers**.
4. Geef op de pagina **Gebruikers** de rollen: klik op de naam en kies in het paneel de **Rol**, met **Rol opslaan**.

| Rol | Wat mag die |
|---|---|
| Gebruiker | Een eigen afspraak maken, wijzigen en annuleren. Iedereen die met SSO inlogt, is dat |
| Baliemedewerker | Ook: de afspraken van een dag zien, aanwezigheid vastleggen, opnieuw uitnodigen, PDF's en rapporten maken |
| Beheerder | Alles, ook diensten, regels, instellingen, gebruikers en de koppelingen |

5. Geef **minstens twee** collega's de rol Beheerder, zodat het beheer niet van één persoon afhangt.
6. Op dezelfde pagina, tabblad **Toegang**: **toegestane organisaties**. Leeg betekent iedereen; met een lijst kunnen alleen gebruikers van die organisaties inloggen.
7. **De noodtoegang:** de lokale beheerder uit de installatie blijft bestaan. Zet het wachtwoord in de wachtwoordkluis en spreek af wie erbij mag. Test hem in hoofdstuk 6. Een nieuw wachtwoord kies je zelf met de knop **Wachtwoord wijzigen** in de kopbalk, naast **Uitloggen** (alleen bij een lokaal account); je andere sessies van dat account worden dan beëindigd.
8. Pagina **SSO**, tabblad **Sessies en aanmelden**, instelling **Aanmelden op de gebruikerspagina** (sla op met **Opslaan** op dat tabblad). Kies:
   - **Keuzescherm**: gebruikers zien eerst de knop *Aanmelden met SSO*.
   - **Automatisch**: de gebruikerspagina stuurt gebruikers meteen naar de aanmeldpagina van ADFS, zonder keuzescherm.

   Na **Afmelden** ziet een gebruiker altijd het keuzescherm, ook bij Automatisch. Dat is zo bedoeld: anders meldt de app hem meteen weer aan.
   Of ADFS daarna **zonder wachtwoord** aanmeldt, regelt de ADFS-beheerder. Dat hangt af van ADFS en de browser, niet van de app. Zie de [ADFS-handleiding](INSTRUCTIES-ADFS.md), kopje "Aanmelden zonder wachtwoord (geïntegreerde Windows-aanmelding)".
   **Gedeelde apparaten.** Met aanmelden zonder wachtwoord vraagt opnieuw aanmelden na **Afmelden** geen wachtwoord: *Aanmelden met SSO* meldt direct weer aan. Op een pc in het domein gebeurt dat met de Windows-aanmelding, op een pc buiten het domein met de naam en het wachtwoord die Edge onthoudt tot alle Edge-vensters dicht zijn. Sluit op een gedeeld apparaat dus na gebruik de browser, of laat de ADFS-beheerder de Edge-regel weglaten.
   Verwacht: met Automatisch opent `https://<hostnaam>/` in een gewoon venster meteen ADFS. Zijn de instellingen bij ADFS goed, dan ben je zonder wachtwoord terug op de gebruikerspagina.
   **Gaat het mis?**
   - *De ADFS-pagina vraagt toch om een wachtwoord.* Vraag de ADFS-beheerder deze vier dingen na te lopen: de hostnaam van ADFS staat in de zone *Lokaal intranet* van de browser; je werkt met een domeinaccount op een pc in het domein; ADFS staat Windows-aanmelding toe op het interne netwerk; en jouw browser staat in de lijst van ADFS. Test niet in een InPrivate- of gastvenster: daar vraagt ADFS altijd om een wachtwoord.
   - *Ik zie het keuzescherm.* Je hebt eerder in deze browser afgemeld: de app onthoudt dat tot je weer aanmeldt. Klik *Aanmelden met SSO*. Kijk ook of je de app via `https://` opent; aanmelden met SSO werkt alleen via https.

## 4. Exchange: de agenda en de e-mails

### 4a. De rechten in Exchange

**Wie:** Exchange-beheerder (en AD-beheerder voor stap 4), in de Exchange Management Shell.

1. Vul het invulblok in Kladblok in en plak het in de Exchange Management Shell. De waarden blijven bestaan zolang het venster openstaat.
   ```
   $balie   = '<balie-postbus>'
   $account = '<DOMEIN>\<serviceaccount>'
   ```
2. Geef het serviceaccount **Full Access op alleen de balie-postbus**, zonder dat de postbus in Outlook verschijnt.
   ```
   $p = @{
     Identity     = $balie
     User         = $account
     AccessRights = 'FullAccess'
     AutoMapping  = $false
   }
   Add-MailboxPermission @p
   ```
3. Geef het serviceaccount **Send As op alleen de balie-postbus**. Dat gaat met de naam van de postbus, niet met het adres; de eerste regel zoekt die naam op.
   ```
   $naam = (Get-Recipient -Identity $balie).Name
   $p = @{
     Identity       = $naam
     User           = $account
     AccessRights   = 'ExtendedRight'
     ExtendedRights = 'Send As'
   }
   Add-ADPermission @p
   ```
   Controle:
   ```
   Get-ADPermission -Identity $naam |
     Where-Object { $_.ExtendedRights -like 'Send*' } |
     Format-Table -Auto User, Deny, ExtendedRights
   ```
   Verwacht: het serviceaccount staat erin, met `Deny` op `False`.
4. Controleer dat er een **SPN** is voor de naam van EWS (AD-beheerder, op een computer in het domein).
   ```
   setspn -Q HTTP/<ews-hostnaam>
   ```
   Verwacht: een gevonden SPN. Zonder SPN werkt de koppeling niet.

**Wat heeft Send As nodig?** De losse e-mails vanuit de balie-postbus: de herinnering, opnieuw uitnodigen, de e-mail bij annuleren door de balie en het dagrapport. De uitnodigingen van de agenda niet. Zonder Send As blijven de herinneringen wachten (melding 1005), mislukt een uitnodiging opnieuw, de e-mail bij annuleren of het dagrapport met een duidelijke melding (dagrapport: melding 1006). Er gaat niets verloren; het lukt zodra Send As er is.

**Gaat het mis?** Exchange past een wijziging van Send As pas toe na **ongeveer 15 minuten**. In die tijd kan de app "Controleer of het serviceaccount Send As heeft" melden. Wacht het kwartier af. **Herstart nooit de Information Store op een productieserver** om het te versnellen: dan zijn alle postbussen op die server even weg.

Geef het serviceaccount geen andere rechten: geen impersonation, geen beheerdersrol, geen eigen postbus.

### 4b. De koppeling in de app

**Wie:** applicatiebeheerder, op de pagina **Agenda en e-mail** (groep Koppelingen). Een pauze van de koppeling en een ontbrekend Send As staan boven de tabbladen.

1. Tabblad **Verbinding**. Vul in: de **EWS-URL** `<ews-url>` (alleen https, poort 443, een hostnaam met een punt, geen IP-adres), het adres van de **balie-postbus**, en de **toegestane ontvangstdomeinen** `<ontvangstdomeinen>`. Laat **Alleen Kerberos** aan. Het webadres van de app staat hier alleen ter controle; je stelt het in op de pagina Instellingen, tabblad Algemeen (stap 1). Klik **Opslaan** op dit tabblad.
2. Klik **Verbinding testen** (onder **Opslaan**). De stappen:

| Stap | Wat | Mislukt? |
|---|---|---|
| a. EWS-URL | Het adres is geldig | Controleer de schrijfwijze |
| b. Naam opzoeken (DNS) | De server vindt `<ews-hostnaam>` | DNS (netwerkbeheer) |
| c. Poort 443 | De server bereikt Exchange | Firewall (zie de [Netwerkbenodigheden](NETWERKBENODIGHEDEN.md)) |
| d. Certificaat | Het certificaat van Exchange is vertrouwd | De root van de interne CA op de server |
| e. Kerberos-ticket | Een ticket voor `HTTP/<ews-hostnaam>` | De SPN (4a, stap 4) of de tijd van de server |
| f. Aanmelden bij EWS | Exchange accepteert het serviceaccount | De identiteit van de app pool |
| g. Agenda van de balie-postbus | Full Access werkt | 4a, stap 2 |
| h. Adres opzoeken in de adreslijst | Gebruikers worden gevonden | Alleen *Let op*: de koppeling werkt met het laatst bekende adres |

   Verwacht: a tot en met h *Gelukt*. De test verstuurt niets en controleert Send As niet.
3. Zet de koppeling **aan** en klik **Opslaan** op het tabblad **Verbinding**. De app noemt hoeveel toekomstige afspraken alsnog naar de agenda gaan.
4. Tabblad **Afspraaktekst**: bekijk de **tekst van de afspraak** met **Voorbeeld van de afspraak**; een gewijzigde tekst sla je op met **Opslaan** op dit tabblad. Op het tabblad **Overzicht** zie je de stand van de koppeling en de mislukte afspraken.
5. Tabblad **Herinneringen**: hoeveel dagen vooraf (per dienst), het tijdstip (standaard 09:00), het voorvoegsel van het onderwerp en de tekst. Het voorvoegsel is standaard leeg; zet hier een naam die gebruikers kennen, bijvoorbeeld `[Servicedesk] ` (met een spatie aan het eind), als houvast voor regels in Outlook en de mailgateway. Klik **Testmail versturen** naar een eigen adres.
   Verwacht: de mail komt aan vanaf de balie-postbus. Zet dan **Herinneringen versturen** aan.
6. Tabblad **Opnieuw uitnodigen**: de tekst van de mail na *Niet verschenen*. Bekijk het voorbeeld.
7. Tabblad **Annuleren door de balie**: de mail die een gebruiker krijgt als de balie zijn afspraak annuleert op de pagina **Afspraken** (knop **Annuleren**, of **Alle afspraken van deze dag annuleren** voor een dag die de balie sluit). In de mail staan de reden die de balie typt en een link om een nieuwe afspraak te maken. **E-mail sturen bij annuleren door de balie** staat standaard aan. Bekijk het **Voorbeeld van de e-mail** en klik **Annuleren door de balie opslaan**.
   Verwacht: *De instellingen voor annuleren door de balie zijn opgeslagen.*
8. Tabblad **Dagrapport**: de ontvangers (binnen de toegestane domeinen), het tijdstip (standaard 16:00), **Rapport voor** (standaard de volgende werkdag) en de tekst. Bekijk het **Voorbeeld**. Zet het aan. Op de pagina **Afspraken** stuurt **Nu mailen** de PDF van een dag direct naar één adres. Heel soms kan het dagrapport twee keer aankomen, bijvoorbeeld als de server stopt op het moment dat hij het verstuurt. De tweede mail kun je negeren.

### 4c. TOPdesk

**Wie:** applicatiebeheerder, samen met de TOPdesk-beheerder. **Alleen nodig** als jullie de TOPdesk-koppeling gebruiken. Met het filter aan ziet een gebruiker alleen de diensten die bij zijn apparaten in TOPdesk passen. Eerst de verbinding (stap 1 tot en met 4), dan de Soorten per dienst en het filter (stap 5 tot en met 9).

1. Vraag de TOPdesk-beheerder om een **eigen API-account** met een rechtengroep die alleen leest: *REST API* lezen, *Applicatiewachtwoorden*, lezen op *Personen* en lezen op *Asset Management*. Laat bij dat account een **applicatiewachtwoord** maken (het gewone wachtwoord van het account werkt niet).
2. Zorg dat de server TOPdesk bereikt: de [Handleiding installatie](HANDLEIDING-INSTALLATIE.md), kopje *3a. De verbinding met TOPdesk*.
3. Open de pagina **TOPdesk** (groep Koppelingen), tabblad **Verbinding**. Vul het adres in (`https://<topdesk-host>`, zonder `/tas`), de loginnaam en het applicatiewachtwoord. Klik **Opslaan**.
   Verwacht: *De instellingen zijn opgeslagen.* Het wachtwoord staat daarna versleuteld opgeslagen en komt nooit terug op het scherm.
4. Klik **Verbinding testen**. De stappen:

| Stap | Wat | Mislukt? |
|---|---|---|
| a. Adres en account | Adres, loginnaam en wachtwoord zijn opgeslagen | Vul ze in en klik **Opslaan** |
| b. Naam opzoeken (DNS) | De server vindt `<topdesk-host>` | DNS (netwerkbeheer) |
| c. Poort 443 | De server bereikt TOPdesk | Firewall (regel 6a van de [Netwerkbenodigheden](NETWERKBENODIGHEDEN.md)) |
| d. Certificaat | Het certificaat van TOPdesk is vertrouwd | Het basiscertificaat op de server (stap 2) |
| e. Aanmelden bij de API | TOPdesk accepteert het account | De loginnaam of het applicatiewachtwoord (401), of het recht *REST API* (403) |
| f. Personen lezen | Het account mag personen zoeken | Het leesrecht op personen |
| g. Sjablonen (Soorten) lezen | Het account ziet de sjablonen van Asset Management | Het leesrecht op Asset Management |
| h. Middelen lezen | Het account mag middelen lezen | Het leesrecht op Asset Management |

   Verwacht: a tot en met h *Gelukt*. De test leest alleen; er wordt niets gewijzigd in TOPdesk, en hij toont geen gegevens van een persoon.

**Gaat het mis?** Een ander adres wist het opgeslagen applicatiewachtwoord (zodat het nooit naar een andere server gaat) en zet het TOPdesk-filter uit: vul het wachtwoord daarna opnieuw in, test de verbinding en zet het filter weer aan (stap 8). Een nieuw wachtwoord of een andere loginnaam laat het filter aan. Met **Wachtwoord wissen** haal je het zelf weg.

5. Kijk op de pagina **SSO**, tabblad **Claims**, of de claim *Gebruikersnaam* is ingevuld. De app zoekt een gebruiker in TOPdesk op met die gebruikersnaam (het TOPdesk-veld *Inlognaam netwerk*).
   Verwacht: het tabblad **Filter** van de pagina TOPdesk toont geen waarschuwing over de gebruikersnaam.
6. Geef elke dienst die bij een apparaat hoort zijn **Soorten**: pagina **Diensten**, klik op de naam, tabblad **Middelen**, **Soort toevoegen**. Kies de Soort (het sjabloon in TOPdesk, bijvoorbeeld Laptop) en vul *Aangeschaft tot en met* in, en zo nodig *Aangeschaft vanaf*. Een dienst voor twee apparaten samen krijgt twee Soorten. Klik **Opslaan**.
   Verwacht: in de lijst van Diensten staat in de kolom *Middelen* de Soort. Een dienst zonder Soorten blijft voor iedereen zichtbaar.
7. Pagina **TOPdesk**, tabblad **Filter**: vul bij **Test een gebruiker** de gebruikersnaam in van iemand met een bekend apparaat en klik **Testen**. Dat kan al met het filter uit.
   Verwacht: de middelen uit TOPdesk met hun aanschafdatum, en de tegels die die gebruiker zou zien. Test ook iemand met een nieuw apparaat en een naam die niet bestaat (die ziet alle tegels).
8. Zet op hetzelfde tabblad **TOPdesk-filter aan** aan en klik **Filter opslaan**. Laat *Veld met de aanschafdatum* op `purchase-date` staan, tenzij de TOPdesk-beheerder een ander veld noemt.
   Verwacht: *Het filter is opgeslagen.* Bovenaan de pagina TOPdesk staat geen melding over een storing.
9. Wil je dat een gebruiker toch alle diensten kan zien, zet dan **Link Mijn apparaat staat er niet bij tonen** aan.
10. Alleen voor uitnodigingscampagnes: vul op hetzelfde tabblad onder *Organisatie en afdeling voor een campagne* het **Veld voor de organisatie** en het **Veld voor de afdeling** in: de velden van een persoon in TOPdesk met de organisatie en de afdeling (vraag de TOPdesk-beheerder welke; bijvoorbeeld `department` en `personExtraFieldB`, of een vrij veld als `optionalFields1.text1`). Klik **Filter opslaan**.
   Verwacht: **Test een gebruiker** toont daarna ook *In TOPdesk: organisatie …, afdeling …*, en bij iemand die zich al eens aanmeldde de waarden van die aanmelding. Die moeten gelijk zijn; zo niet, dan volgen de toegangsregels voor wie zich nog nooit aanmeldde de waarden van TOPdesk, en voor wie zich wel aanmeldde de waarden van de aanmelding.

11. Laat de beheerders een e-mail krijgen bij een storing van TOPdesk: pagina **Agenda en e-mail**, tabblad **Meldingen**. Vul bij *Ontvangers* één adres per regel in (liefst een functionele postbus van de beheerders, binnen de toegestane ontvangstdomeinen), zet **Meldingen per e-mail versturen** aan en laat *Storing van TOPdesk* aan. Klik **Meldingen opslaan**.
   Verwacht: *De meldingen zijn opgeslagen.* De auditlog noemt alleen het aantal ontvangers.
12. Klik **Testmelding versturen**.
   Verwacht: *De testmelding is verstuurd.* De ontvangers krijgen "Storing: TOPdesk geeft geen antwoord (test)" vanuit de balie-postbus.

Bij een echte storing krijgen de ontvangers een e-mail als hij begint, elke 4 uur zolang hij duurt, en als hij voorbij is (met de duur): op dezelfde momenten als melding 1008 en 1900 in het Windows-logboek. Na een herstart van de app komt voor een storing die nog loopt opnieuw een e-mail "Storing".

**Gaat het mis?**

- Het filter gaat niet aan: test eerst de verbinding met het huidige adres (stap 4).
- Een gebruiker ziet alle tegels: TOPdesk kent hem niet (andere gebruikersnaam, of twee personen met dezelfde naam), of TOPdesk gaf geen antwoord. Test hem met **Test een gebruiker**.
- Een gebruiker ziet geen enkele tegel: hij krijgt de zin dat er nu geen afspraak te maken is. Kijk met **Test een gebruiker** welke middelen TOPdesk geeft en of de datums van de Soorten kloppen.
- Bovenaan de pagina TOPdesk staat *Storing sinds …* met de volgende poging: TOPdesk gaf twee keer op rij geen antwoord. Gebruikers zien dan alle tegels. Kijk bij melding 1008 in hoofdstuk 7. Is de oorzaak weg, klik dan **Verbinding testen**: een geslaagde test beëindigt de storing meteen, met melding 1900.
- De testmelding mislukt: de reden staat eronder. Zonder Send As voor het serviceaccount op de balie-postbus gaat er geen e-mail (hoofdstuk 4a, stap 3). Zonder EWS-URL of balie-postbus (hoofdstuk 4b) ook niet.
- **Is Exchange zelf weg, dan krijg je geen e-mail.** Een melding die na de herhaalpogingen niet weg kon, staat alleen in de auditlog. Het Windows-logboek (hoofdstuk 7) heeft 1008 en 1900 dan wel.

Met het filter aan bewaart de app bij elke afspraak de middelen waarvoor de dienst paste, als Soort en Middel-ID (bijvoorbeeld *Laptop W22001*). De gebruiker ziet ze na het boeken ("Neem mee: …"), in de afspraak en de herinnering, en de balie op de pagina Afspraken en in de PDF. De Soort is de naam van het sjabloon in TOPdesk. Past die naam niet in de zin, geef het sjabloon dan in TOPdesk een duidelijke naam, of laat de invulplaats `{middelen}` weg uit een eigen tekst (de [Handleiding functioneel beheer](HANDLEIDING-FUNCTIONEEL-BEHEER.md), kopje *3f. Middelen in TOPdesk*).

## 5. Back-up, bewaartermijn en gegevens

**Wie:** applicatiebeheerder (en serverbeheerder voor de serverback-up).

1. Pagina **Instellingen**, tabblad **Back-up**: zet de dagelijkse back-up aan (standaard 01:30). De kopieën komen in `data\backup` op de server; dagelijkse kopieën blijven 14 dagen, kopieën vóór een update of migratie 30 dagen. Klik **Nu back-up maken**.
   Verwacht: een geslaagde back-up in de lijst.
2. Spreek met de serverbeheerder de **serverback-up** af: de hele map `data`, met `backup` en `keys`, **na** het tijdstip van de app (bijvoorbeeld vanaf 03:00). Bewaar `keys` nooit los van de database.
3. Tabblad **Bewaartermijn**: afspraken en gebruikers standaard 12 maanden, de auditlog ook. Klik eerst **Voorbeeld** en kijk of de aantallen kloppen. Zet daarna **Automatisch opruimen** aan.
4. Pagina **Gegevensoverzicht**: wat de app bewaart, waarom, wie het ziet en hoe lang. Kies **Afdrukken** en geef het aan de functionaris gegevensbescherming. Het blok *Door de organisatie in te vullen* vult de organisatie zelf in.

## 6. Voor je overdraagt

**Wie:** applicatiebeheerder, met de serverbeheerder.

| Wat | Klaar |
|---|---|
| Een **herstel** van een back-up geoefend op een testserver (zie de [Handleiding installatie](HANDLEIDING-INSTALLATIE.md), kopje "Zo herstel je een back-up"). Weet dat beheerders en soms gebruikers daarna opnieuw moeten inloggen, en dat herinneringen, campagnemails en soms het dagrapport na een herstel twee keer kunnen uitgaan | ☐ |
| `-Verify` van het uitrolscript: "Resultaat: geslaagd (20 van 20).", ook *App pool* en *Eén proces* (één werkproces, geen overlappende recycle) | ☐ |
| Een **testboeking** van begin tot eind: boeken, de uitnodiging ontvangen, de herinnering ontvangen, aanwezigheid vastleggen, een PDF maken | ☐ |
| Een proefboeking door een paar mensen tegelijk op dezelfde tijd: het aantal blijft binnen de plekken | ☐ |
| De **noodtoegang** getest: inloggen met de lokale beheerder vanaf `<beheernetwerk>` | ☐ |
| In de wachtwoordkluis: het wachtwoord van het serviceaccount, de lokale beheerder en het clientgeheim van SSO | ☐ |
| Contactpersonen ingevuld (tabel hieronder) | ☐ |
| Afgesproken wie de **updates** doet (Windows, Hosting Bundle, de app), hoe vaak, niet tijdens een actie, en daarna altijd `-Verify` | ☐ |
| De **bewaking** gekoppeld: `/health` en het Windows-logboek (hoofdstuk 7) | ☐ |
| De balie weet wat te doen bij uitval: elke werkdag de PDF *Afspraken per dag* van de volgende dag afdrukken (of het dagrapport per e-mail laten komen); zie de [Handleiding balie](HANDLEIDING-BALIE.md), kopje "De noodprocedure" | ☐ |

| Onderdeel | Contactpersoon |
|---|---|
| Serviceaccount en AD | |
| Exchange en de balie-postbus | |
| ADFS | |
| Netwerk en ZTNA-firewall | |
| Server en back-up | |
| De app (applicatiebeheer) | |

## 7. Waar je problemen ziet

- **De pagina's:** *Agenda en e-mail* toont de stand van de koppeling (tabblad *Overzicht*), de herinneringen, het dagrapport en de meldingen per e-mail (hun tabbladen); *Instellingen* die van de back-up en de bewaartermijn. Waarschuwingen over de pauze van de koppeling, Send As en de back-up staan boven de tabbladen.
- **De auditlog** (pagina Auditlog): wie wat heeft gewijzigd. Kies een periode, een soort of een naam en klik **Zoeken**. De kolommen Gebruiker en Afspraak noemen om welke gebruiker of afspraak het gaat; met **Exporteren naar Excel** of **Exporteren naar CSV** neem je dezelfde selectie mee, bijvoorbeeld bij een incident. Het bestand bevat namen en IP-adressen: bewaar het niet langer dan nodig.
- **`https://<hostnaam>/health`**: `ok` of `fout` (de database of de datamap werkt niet).
- **Het Windows-logboek**, *Toepassing*, bron *DeskSlot*:
  ```
  $filter = @{ LogName = 'Application'; ProviderName = 'DeskSlot' }
  Get-WinEvent -FilterHashtable $filter -MaxEvents 20 |
    Format-List TimeCreated, Id, Message
  ```

| Nummer | Soort | Betekenis | Wat je doet |
|---|---|---|---|
| 1001 | Fout | De automatische back-up is mislukt | Instellingen, tabblad Back-up: de reden; vaak schijfruimte of rechten |
| 1002 | Fout | De opschoontaak voor de bewaartermijn is mislukt | Instellingen, tabblad Bewaartermijn: de reden |
| 1003 | Fout | De database of de datamap is niet beschikbaar | Rechten op de datamap, schijfruimte |
| 1004 | Waarschuwing | De agendakoppeling werkt al vier uur niet | Agenda en e-mail, tabblad Verbinding, Verbinding testen; vaak het wachtwoord van het serviceaccount |
| 1005 | Waarschuwing | Herinneringen worden niet verstuurd: Send As ontbreekt | Hoofdstuk 4a, stap 3 |
| 1006 | Fout | Het dagrapport per e-mail is niet verstuurd | Agenda en e-mail, tabblad Dagrapport: de reden; stuur het met Nu mailen |
| 1007 | Waarschuwing | Een concept van het dagrapport kon niet worden verwijderd | De app ruimt het later op; kijk bij herhaling in Concepten van de balie-postbus |
| 1008 | Waarschuwing | TOPdesk geeft geen bruikbaar antwoord; gebruikers zien alle tegels en de mails van lopende campagnes wachten | TOPdesk, tabblad Verbinding, Verbinding testen; vaak het applicatiewachtwoord of de firewall |
| 1009 | Waarschuwing | Een uitnodigingscampagne staat vanzelf op pauze: Send As ontbreekt | Hoofdstuk 4a, stap 3; daarna op de pagina Campagnes, tabblad Verzending, Hervatten |
| 1100 | Informatie | De app is gestart | Niets |
| 1900 | Informatie | Hersteld: het probleem van een eerdere melding is voorbij | Niets |

**De meest voorkomende problemen**

| Wat je ziet | Oorzaak | Oplossing |
|---|---|---|
| Melding 1004, de verbindingstest faalt bij stap e of f | Het wachtwoord van het serviceaccount is verlopen of gewijzigd | Zet het nieuwe wachtwoord in IIS met het uitrolscript (de installatiehandleiding, "Meest voorkomende fouten") |
| "Controleer of het serviceaccount Send As heeft" | Send As ontbreekt of is net gewijzigd | Hoofdstuk 4a; wacht na een wijziging een kwartier |
| Exchange is traag of geeft "server busy" | Exchange beperkt het aantal aanroepen | Niets doen: de app wacht en probeert het opnieuw |
| De browser waarschuwt voor het certificaat | Het certificaat is (bijna) verlopen | Vraag een nieuw aan en draai het uitrolscript met de nieuwe vingerafdruk |
| Rond begin januari 2027 moet iedereen opnieuw inloggen | De app vervangt zijn sleutels automatisch (elke 90 dagen) | Controleer dat er een nieuw sleutelbestand in `data\keys` staat en dat inloggen werkt |
| De site start niet (fout 500.30 of 503) | De Hosting Bundle, de rechten of de database | Draai `-Verify`; de reden staat bij *Opstartfouten* |

## Meer weten

- De installatie: de [Handleiding installatie](HANDLEIDING-INSTALLATIE.md).
- De verbindingen: [Netwerkbenodigheden](NETWERKBENODIGHEDEN.md).
- ADFS: de [ADFS-handleiding](INSTRUCTIES-ADFS.md).
- Een back-up terugzetten: de [Handleiding installatie](HANDLEIDING-INSTALLATIE.md), kopje "Zo herstel je een back-up".
- Alle details (Exchange, de achtergrond van back-up en herstel, de bewaking): de [technische naslag](TECHNISCHE-NASLAG.md).
- Het dagelijks beheer: de [Handleiding functioneel beheer](HANDLEIDING-FUNCTIONEEL-BEHEER.md).
- Het werk aan de balie: de [Handleiding balie](HANDLEIDING-BALIE.md).
