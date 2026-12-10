# Handleiding functioneel beheer

**Stand:** 9 december 2026, versie 0.2.0. **Voor wie:** de functioneel beheerder die de app na de overdracht dagelijks beheert. **Duur:** ongeveer een uur lezen; daarna gebruik je hem als naslag.

**De naam van de app.** In deze handleiding heet de app DeskSlot. Je organisatie kan een andere naam gebruiken.

**Voorwaarde:** de app is ingericht en overgedragen volgens de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md). Je hebt de rol Beheerder.

**Wat je na afloop kunt:** diensten en regels bijhouden, de teksten en de mededeling aanpassen, gebruikers en hun toegang beheren, exporteren, de auditlog doorzoeken en een actie voorbereiden en afsluiten.

Het werk aan de balie (aanwezigheid, annuleren, de PDF) staat in de [Handleiding balie](HANDLEIDING-BALIE.md). De koppelingen (SSO, Exchange), de back-up en de bewaking staan in de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md).

## Gegevens die je nodig hebt

| Plaatshouder | Wat | Voorbeeld | Jouw waarde |
|---|---|---|---|
| `<hostnaam>` | De vaste naam van de app | `deskslot.example.nl` | |
| Je account | Je eigen account voor SSO | `j.devries` | |
| `<eigen-adres>` | Je eigen e-mailadres, voor een testmail | `j.devries@example.nl` | |
| `<applicatiebeheer>` | Wie de server en de koppelingen beheert | Team applicatiebeheer | |

## 1. Het beheer in het kort

**Wie:** Beheerder.

Je meldt je aan op `https://<hostnaam>/admin/` met **Aanmelden met SSO**. Het beheer opent op de pagina **Afspraken**. Hoe het menu, de tabbladen, de werkbalk en het paneel werken, staat in de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md), kopje "De afvinklijst".

Nog drie dingen die je moet weten:

- **De melding staat onder de knop.** Na een klik op een knop staat de melding direct onder die knop. Een fout krijgt de focus; een geslaagde actie blijft staan tot je volgende klik.
- **Een vraag komt in een dialoog.** De app vraagt een bevestiging in een venster in de pagina. De veilige knop (bijvoorbeeld **Niet opslaan** of **Annuleren**) heeft eerst de focus. De toets Escape kiest altijd de veilige knop.
- **Een wijziging geldt direct.** Er is geen herstart nodig. Elke wijziging komt in de auditlog.

## 2. Het ritme

**Wie:** Beheerder.

| Wanneer | Wat je controleert | Waar |
|---|---|---|
| Elke werkdag | Waarschuwingen boven de tabbladen (back-up, IP-beperking, pauze van de koppeling, Send As) | Instellingen; Agenda en e-mail |
| Elke werkdag | Mislukte afspraken in de agenda en mislukte herinneringen | Agenda en e-mail, tabbladen Overzicht en Herinneringen |
| Elke week | Of de ontvangers van de meldingen per e-mail nog kloppen | Agenda en e-mail, tabblad Meldingen |
| Elke week | De rapporten *Conflicten* en *Niet verschenen* | Rapporten |
| Elke week | Opvallende regels in de auditlog, zoals blokkades en gewijzigde rollen | Auditlog |
| Elke week | Of de back-up van vannacht is gelukt | Instellingen, tabblad Back-up |
| Vóór een actie | Een dienst per ronde, met toegang en tekst (hoofdstuk 3) | Diensten |
| Vóór een actie | Openingstijden, plekken, gesloten dagen (hoofdstuk 4) | Regels en capaciteit |
| Vóór een actie | De startpagina en eventueel een mededeling (hoofdstuk 5) | Startpagina |
| Vóór een actie | Een proefboeking met je eigen account, met uitnodiging en herinnering | De gebruikerspagina `https://<hostnaam>/` |
| Na een actie | Exporteren wat je wilt bewaren, daarna de dienst niet actief maken | Overzicht en export; Diensten |

## 3. Diensten

**Wie:** Beheerder.

Een dienst is een tegel op de gebruikerspagina, bijvoorbeeld *Laptop vervangen*. Maak per ronde een eigen dienst met een eigen ondertitel, bijvoorbeeld het jaar. Zo blijven de rapporten per ronde kloppen.

![De pagina Diensten met de werkbalk, de lijst met diensten en het blok Niet actief](images/admin-services-1366-light.png)

### 3a. Een nieuwe dienst of een kopie

1. Pagina **Diensten**. Klik **Nieuwe dienst** in de werkbalk, of **Kopiëren** bij een bestaande dienst.
   Verwacht: rechts opent een paneel met vier tabbladen: **Algemeen**, **Toegang**, **Afspraaktekst** en **Middelen**.
2. Tabblad **Algemeen**: vul de naam en de ondertitel in. Naam en ondertitel samen moeten uniek zijn.
3. Vul de **Instructies** in: wat moet de gebruiker meenemen? Die staan bij het boeken op het scherm en in de afspraak.
4. Kies de planning: de duur van een afspraak, hoeveel uur vooraf de gebruiker nog mag wijzigen, hoeveel dagen vooraf de herinnering komt, en eventueel *Zichtbaar van* en *Zichtbaar tot*. De duur is 5 tot en met 240 minuten; met 180 of 240 minuten maak je één sessie per ochtend of middag. Kies zo'n lange duur zo dat hij binnen een open deel van de dag past (van de opening tot de pauze, of van de pauze tot de sluiting): past hij nergens, dan krijgt de dienst geen enkele begintijd en ziet de gebruiker *Er zijn nu geen vrije momenten voor deze dienst.*, zonder melding in het beheer. Tip: kies de duur zo dat de duur plus de marge een veelvoud is van de stap voor begintijden (hoofdstuk 4).
5. Zet **Actief** aan als alles klopt.
6. Klik **Opslaan** onderaan het paneel. Dat bewaart de hele dienst, van alle vier de tabbladen.
   Verwacht: *De dienst is opgeslagen.*

![Het paneel van een dienst, tabblad Algemeen, met naam, ondertitel, omschrijving en instructies](images/admin-service-general-1366-light.png)

Een kopie neemt alles over, behalve: de naam krijgt *(kopie)*, **Actief** staat uit, *Zichtbaar van* en *Zichtbaar tot* zijn leeg, en de persoonlijke uitzonderingen en afspraken gaan niet mee.

**Gaat het mis?** *Er bestaat al een niet-actieve dienst met deze naam en ondertitel*: geef de nieuwe ronde een andere ondertitel. Zet de oude dienst niet terug voor een nieuwe ronde: dan lopen de afspraken van beide rondes door elkaar.

Op het tabblad **Algemeen** van een opgeslagen dienst staat de **Directe link naar de kalender**, met de knop **Link kopiëren**. Met die link opent een gebruiker na het aanmelden meteen de kalender van die dienst, met bovenaan de naam van de dienst en de middelen uit TOPdesk. Is de dienst voor hem geen tegel (geen toegang, het TOPdesk-filter past niet, of de dienst is niet actief), dan ziet hij gewoon de tegels. De link geeft geen extra rechten en bevat geen persoonlijke gegevens; je kunt hem bijvoorbeeld op het intranet zetten. Staat er geen link maar een zin, stel dan eerst het webadres van de app in (pagina **Instellingen**, tabblad **Algemeen**).

### 3b. Het icoon

1. Tabblad **Algemeen**, blok **Icoon**: klik op een icoon.
2. Wil je twee iconen, bijvoorbeeld laptop en telefoon? Kies **Combinatie**, en kies het **Eerste icoon (linksboven)** en het **Tweede icoon (rechtsonder)**.
   Verwacht: het **Voorbeeld** toont beide iconen met een & ertussen.

![De keuze van het icoon met de iconen van de bibliotheek, waaronder Combinatie](images/admin-service-icon-1366-light.png)

Nieuwe iconen kun je niet zelf toevoegen; die komen met een nieuwe versie van de app.

### 3c. Toegang en persoonlijke uitzonderingen

Zonder regels mag iedereen de dienst boeken. Met regels bepaal je wie, op organisatie en afdeling.

1. Tabblad **Toegang**. Kies wat iemand zonder toegang ziet: de tegel verborgen (standaard) of uitgeschakeld.
2. Klik **Toelatingsregel toevoegen**. Kies het **Kenmerk** (organisatie of afdeling), de **Vergelijking** en de waarde. Klik **Toevoegen** bij de waarde.
3. Wil je iemand juist uitsluiten? Klik **Uitsluitregel toevoegen**. Een uitsluitregel wint altijd.
   Verwacht: de **Samenvatting** zegt in gewone taal wie toegang heeft.
4. Controleer het met **Test deze gebruiker**: zoek een gebruiker, of vul zelf een organisatie en afdeling in.
5. Klik **Opslaan** onderaan het paneel.

![Het tabblad Toegang met een toelatingsregel op organisatie en de samenvatting](images/admin-service-access-1366-light.png)

**Persoonlijke uitzonderingen.** Voor één persoon kun je een uitzondering maken die vóór alle regels gaat.

1. Klik **Uitzondering toevoegen** onder **Persoonlijke uitzonderingen**.
2. Zoek de persoon op naam of e-mailadres, of typ het e-mailadres van iemand die nog nooit heeft aangemeld.
3. Kies **Altijd toelaten** of **Altijd weigeren**, vul de **Opmerking** in (waarom?) en eventueel een **Einddatum**.
4. Klik **Opslaan** bij de uitzondering. Een uitzondering wordt direct opgeslagen, los van de dienst.

**Niet opslaan of Toch opslaan.** Verliezen gebruikers met een afspraak door jouw wijziging hun toegang, dan noemt de app hoeveel afspraken het zijn. Die afspraken blijven staan; er wordt niets geannuleerd. Klik **Niet opslaan** als je dat niet wilt, of **Toch opslaan**.

### 3d. De tekst van de afspraak

1. Tabblad **Afspraaktekst**: de **Tekst van de afspraak** voor deze dienst. Leeg betekent: de standaardtekst (hoofdstuk 9).
2. Gebruik de invulplaatsen, bijvoorbeeld `{aanhef}`, `{naam}`, `{datum}`, `{tijd}`, `{instructies}`, `{middelen}` en `{link}`. De app vult ze in. `{aanhef}` wordt een hele aanhef, zoals "Beste Jan," (zie hoofdstuk 9); `{naam}` is de volledige naam; `{middelen}` wordt een zin als "Neem mee: Laptop W22001." (kopje 3f).
3. Klik **Voorbeeld van de afspraak** en controleer de tekst.
4. Klik **Opslaan** onderaan het paneel.

Een gewijzigde tekst geldt voor nieuwe afspraken en bij een verzetting. Afspraken die al in de agenda staan, veranderen niet.

### 3e. Niet actief maken, terugzetten en verwijderen

**Niet actief maken.** Na een actie haal je de dienst weg van de gebruikerspagina:

1. Open de dienst en zet **Actief** uit. Klik **Opslaan**.
2. Staan er nog afspraken, dan vraagt de app het. Klik **Niet actief maken**.
   Verwacht: de dienst staat in het blok **Niet actief**. Bestaande afspraken blijven staan.

**Terugzetten.** Klik in het blok **Niet actief** op **Terugzetten** bij de dienst, en bevestig.

**Verwijderen.** Een dienst die niet actief is en geen toekomstige afspraken heeft, kun je definitief verwijderen. Zijn afspraken uit het verleden gaan mee.

1. Exporteer eerst de afspraken van die dienst als je ze wilt bewaren (hoofdstuk 7).
2. Klik **Verwijderen** bij de dienst in het blok **Niet actief**.
3. Lees in de dialoog wat er verdwijnt. Typ de naam van de dienst precies zoals in de lijst.
4. Klik **Definitief verwijderen**.

Dit kan alleen met een back-up ongedaan worden gemaakt.

**Gaat het mis?** De dialoog zegt waarom de dienst niet weg kan:

- *Deze dienst zit in een lopende of gepauzeerde campagne*: beëindig eerst die campagne (kopje *3g. Uitnodigingscampagnes*). Bij de deelnemers van die campagne staat daarna "(verwijderde dienst)".
- *Er wordt nog iets verstuurd voor deze dienst*: de app verstuurt op dat moment een mail of een agenda-item. Probeer het over een paar minuten opnieuw.

### 3f. Middelen in TOPdesk

Alleen als het TOPdesk-filter aan staat (pagina TOPdesk, tabblad Filter; de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md), kopje *4c. TOPdesk*). Met **Soorten** bepaal je voor wie de dienst bedoeld is: alleen gebruikers met een middel van die Soort, aangeschaft in de periode, zien de tegel. Zonder Soorten ziet iedereen de dienst.

1. Tabblad **Middelen**. Klik **Soort toevoegen**.
2. Kies de Soort (het sjabloon in TOPdesk, bijvoorbeeld Laptop). Vul *Aangeschaft tot en met* in, en zo nodig *Aangeschaft vanaf*. Beide dagen tellen mee.
3. Een dienst voor twee apparaten samen (bijvoorbeeld laptop en telefoon): klik nog een keer **Soort toevoegen** en kies de tweede Soort. Zo'n gecombineerde dienst past alleen als beide passen.
4. Klik **Opslaan** onderaan het paneel.
   Verwacht: in de lijst staat in de kolom *Middelen* bijvoorbeeld *Laptop + Smartphone*.

Een voorbeeld met drie diensten: *Laptop vervangen* (Laptop), *Telefoon vervangen* (Smartphone) en *Laptop en telefoon vervangen* (Laptop en Smartphone), elk met dezelfde datum *tot en met*. Wie een oude laptop én een oude telefoon heeft, ziet alleen de gecombineerde dienst: de meest specifieke dienst wint. Wil je dat de losse dienst er dan toch ook staat, zet bij die losse dienst **Ook tonen als een gecombineerde dienst past** aan.

Van elke Soort telt het oudste middel van de gebruiker. Heeft een middel geen aanschafdatum, dan telt het jaar in de Middel-ID (W22001 is 2022), als dat op het tabblad Filter aan staat. Een persoonlijke uitzondering *Altijd toelaten* (kopje 3c) gaat voor: die gebruiker ziet de dienst altijd.

**De middelen bij de afspraak.** Bij het boeken bewaart de app de middelen waarvoor de dienst paste, als Soort en Middel-ID. Bij verzetten blijven ze. De gebruiker ziet ze na het boeken, en in de afspraak en de herinnering staat de zin van `{middelen}`: "Neem mee: Laptop W22001 en Smartphone G21001." Zonder middelen valt die zin weg. De teksten van de app hebben de zin al; heb je een eigen tekst opgeslagen, zet dan `{middelen}` in een eigen alinea onder `{instructies}` als je de zin wilt. De Soort is de naam van het sjabloon in TOPdesk zoals hij op het tabblad **Middelen** staat; past die niet in de zin (bijvoorbeeld een afkorting), vraag de TOPdesk-beheerder dan het sjabloon een duidelijke naam te geven, of laat `{middelen}` weg.

**Gaat het mis?** De keuzelijst is leeg of er staat een melding dat TOPdesk geen lijst gaf: de opgeslagen Soorten blijven staan met hun naam; probeer het later opnieuw, of kijk op de pagina TOPdesk, tabblad Verbinding. Twijfel je wie een dienst ziet, gebruik dan **Test een gebruiker** op de pagina TOPdesk, tabblad Filter. Staat het filter onverwacht uit? Een ander adres van TOPdesk (pagina TOPdesk, tabblad Verbinding) zet het filter uit; zet het weer aan op het tabblad Filter na een geslaagde verbindingstest.

### 3g. Uitnodigingscampagnes

**Wie:** Beheerder. **Alleen** met de TOPdesk-koppeling en het filter aan.

Met een campagne nodig je iedereen uit die volgens TOPdesk een middel heeft dat bij een dienst past, met dezelfde regels als de tegels: iedereen voor zijn eigen meest passende dienst. **Alleen een actieve dienst met Soorten** (tabblad **Middelen** van de dienst, kopje *3f. Middelen in TOPdesk*) kan in een campagne. Je stelt een campagne in, kijkt met een voorbeeld wie een uitnodiging krijgt, en start haar; de mails gaan dan verspreid over de verzenddagen uit, met herinneringen zolang iemand nog geen afspraak heeft. Op het tabblad **Deelnemers** volg je daarna per persoon de stand, ook wie niet reageerde, en met **Nieuwe deelnemers zoeken** komen mensen erbij die pas later in aanmerking komen.

**Vóór je een campagne start:** informeer de functionaris gegevensbescherming, want de app bewaart dan gegevens van mensen die zich nog niet hebben aangemeld (zie *Bewaren* hieronder); waarschuw de Servicedesk en het securityteam (er komt veel mail vanuit de balie-postbus, en gebruikers kunnen vragen of de mail echt is); en zet een bericht op het intranet. Controleer op de pagina **Agenda en e-mail**, tabblad Verbinding, dat de toegestane ontvangstdomeinen kloppen: alleen naar die domeinen gaat mail.

1. Pagina **Campagnes** (groep Dagelijks werk). Bovenaan staan de campagnes die lopen, gepauzeerd zijn of nog een concept zijn; de beëindigde staan in het blok *Beëindigd (n)*, dat je openklikt. Klik **Nieuwe campagne** in de werkbalk.
2. Tabblad **Instellingen**: vul de naam in, vink de diensten aan, kies de startdatum en de uiterste datum, *Maximaal aantal mails per verzenddag* (uitnodigingen en herinneringen samen), de verzenddagen, het verzendvenster, *Dagen tussen herinneringen* en *Maximaal aantal herinneringen* (0 = geen herinneringen). Klik **Opslaan**.
   Verwacht: *De campagne is opgeslagen.* Minder dan 3 *Dagen tussen herinneringen* vraagt een bevestiging: mensen krijgen dan bijna elke dag een mail.
3. Tabblad **Voorbeeld**: klik **Voorbeeld maken**. De app leest alle personen en de middelen van de Soorten uit TOPdesk; dat duurt meestal enkele seconden.
   Verwacht: hoeveel personen zijn gelezen en hoeveel daarvan een middel van de Soorten hebben, hoeveel middelen, hoeveel er een uitnodiging zouden krijgen (per dienst), waarom de anderen niet (per reden; elke persoon telt precies één keer, dus samen is het het aantal gelezen personen), hoeveel verzenddagen het kost, en de lijst van alle gelezen personen. Boven de lijst kies je bij *Uitkomst* bijvoorbeeld alleen de uitgenodigden of één reden, naast het zoeken. Bij wie afvalt omdat een middel niet past, een andere dienst beter past, er al een afspraak is of er geen toegang is, staat in de kolom Middelen het oudste middel per Soort met het jaar, zoals de tegels het zien: *aangeschaft 2021*, *jaar uit de Middel-ID: 2021* (als de aanschafdatum ontbreekt en de terugval op het jaar aan staat) of *geen aanschafdatum* (dan telt het middel niet). Er gaat niets uit en er wordt niets bewaard; het voorbeeld blijft 10 minuten staan, alleen voor jou.
   Onder het aantal verzenddagen staat een tweede zin, de vooruitblik van de vrije plekken: *Tot de uiterste datum is er ongeveer plaats voor … afspraken; … uitgenodigden hebben nog geen afspraak.* Zijn er minder plekken dan uitgenodigden, dan volgt een regel met *Let op* (zie *De vooruitblik* hieronder).

De redenen in het voorbeeld:

| Reden | Wat het betekent |
|---|---|
| Geen middel van de Soorten | De persoon heeft in TOPdesk geen middel van een sjabloon dat bij een dienst als Soort staat |
| Een andere dienst past beter | De meest passende dienst (bijvoorbeeld laptop en telefoon samen) zit niet in deze campagne |
| Geen middel tussen de datums van de Soorten | Het middel is nieuwer (of ouder) dan de dienst vraagt |
| Heeft al een afspraak | Voor die dienst, of een losse afspraak die een gecombineerde dienst wegneemt |
| Geen toegang tot de dienst | De toegangsregels, een persoonlijke uitzondering *altijd weigeren*, of een organisatie die niet is toegestaan |
| Toegang niet vast te stellen | De organisatie of afdeling ontbreekt (bij wie zich nooit aanmeldde: het veld in TOPdesk, de handleiding inrichting en overdracht, kopje *4c. TOPdesk*, stap 10) |
| Geblokkeerd in de app | De gebruiker is geblokkeerd op de pagina Gebruikers |
| Geen bruikbaar e-mailadres, of buiten de toegestane ontvangstdomeinen | Er kan geen mail naar toe |
| Geen bruikbare gebruikersnaam, of niet eenduidig | Het veld *Inlognaam netwerk* is leeg of heeft andere tekens, of twee personen of gebruikers hebben dezelfde naam |

Onder het kopje *Middelen* staat hoeveel middelen alleen aan een locatie hangen (die tellen niet mee) en hoeveel aan een persoon die gearchiveerd of onbekend is. Het blok *Afwijkingen tussen TOPdesk en de aanbieder* noemt gebruikers bij wie TOPdesk een andere organisatie of afdeling geeft dan de laatste aanmelding; voor hen gelden de gegevens van de aanmelding.

Een campagne die nog een concept is, kun je weghalen met **Verwijderen** op het tabblad **Instellingen**. Een campagne die loopt of gepauzeerd is, kun je niet verwijderen; een beëindigde wel (zie *Bewaren* hieronder).

**De teksten.** Elke campagne heeft een eigen tekst voor de uitnodiging en de herinnering, op het tabblad **Teksten**:

4. Vul zo nodig het voorvoegsel van het onderwerp in (standaard leeg; bijvoorbeeld een naam die gebruikers kennen, zoals `[Servicedesk] `) en de onderwerpen. Leeg is het onderwerp van de app: "Kies een tijd voor de vervanging van: {middelen}" en "Herinnering: kies een tijd voor de vervanging van: {middelen}". Zonder middelen staat de dienst op die plek.
5. Klik bij een tekst **Tekst van de app invullen** om de tekst van de app te zien en aan te passen. Invulplaatsen: `{aanhef}`, `{naam}`, `{dienst}`, `{middelen}` (de opsomming, zoals "Laptop W22007 en Smartphone G20005"), `{link}` (de kalender van de dienst) en `{uiterlijk}` (de uiterste datum).
6. Controleer of de app vanaf een telefoon bereikbaar is (open de link op een telefoon). Lukt dat niet, voeg dan zelf een zin toe aan beide teksten, bijvoorbeeld "Open de link op je laptop of pc; op een telefoon werkt hij niet."
   Een tekst die je eerder hebt opgeslagen, verandert niet als de app een nieuwe standaardtekst krijgt. Wil je de nieuwe tekst, klik dan **Tekst van de app invullen**, pas hem zo nodig aan en klik **Teksten opslaan**.
7. Klik **Voorbeeld** en kijk de mail na. Klik **Teksten opslaan**.
   Verwacht: *De teksten zijn opgeslagen.*
8. Tabblad **Verzending**: stuur met **Testmail versturen** de uitnodiging en de herinnering naar `<eigen-adres>` (verzonnen gegevens, de opgeslagen tekst). Open de link in de mail.
   Verwacht: de mail komt aan vanaf de balie-postbus, en de link opent de kalender van de dienst.

**Starten.** Op het tabblad **Verzending**:

9. Maak eerst een voorbeeld (stap 3). Klik dan **Starten**. De vraag noemt hoeveel mensen volgens het voorbeeld een uitnodiging krijgen. Klik **Starten**.
   Verwacht: *Bezig met starten*, daarna *De campagne is gestart met … deelnemers.* Starten leest TOPdesk opnieuw, dus het aantal kan iets anders zijn dan in het voorbeeld. Alleen wie wordt uitgenodigd, wordt bewaard.
   **Gaat het mis?** Starten weigert zonder voorbeeld, zonder TOPdesk-filter (pagina TOPdesk, tabblad Filter), zonder e-mail (Agenda en e-mail, tabblad Verbinding) of zonder webadres van de app (Instellingen, tabblad Algemeen).

Daarna gaan de mails vanzelf uit: vanaf de startdatum, alleen op de verzenddagen die ook open dagen van de balie zijn, binnen het verzendvenster en gelijk verdeeld. De eerste gaat aan het begin van het venster, halverwege is ongeveer de helft verstuurd, en uiterlijk in de laatste minuut van het venster is alles van die dag weg. Wie het langst wacht, is eerst aan de beurt; uitnodigingen en herinneringen tellen samen voor het aantal per verzenddag; een persoon die afvalt, telt niet mee. Een mail die moest wachten (na een pauze of terwijl TOPdesk geen antwoord gaf), gaat zodra het kan, binnen het venster. Een persoon krijgt nooit meer dan één mail per dag, ook niet uit twee campagnes. Na de uiterste datum gaan er geen mails meer uit; boeken blijft gewoon mogelijk.

Vlak vóór elke mail kijkt de app opnieuw in TOPdesk naar die persoon. Past hij niet meer (bijvoorbeeld een nieuw middel, of je hebt de datums van een Soort veranderd), dan valt hij af met de reden en krijgt hij geen mail meer. Antwoordt TOPdesk niet, dan wacht de mail; het tabblad **Verzending** zegt dan *Er gaan nu geen mails uit: TOPdesk geeft geen antwoord*, met het tijdstip van de volgende poging.

Op het tabblad **Verzending** zie je hoeveel mensen wachten, zijn uitgenodigd, hebben geboekt (ook na de uiterste datum), zijn afgevallen of mislukt (met de reden), hoeveel mails er zijn verstuurd, hoeveel er *niet gereageerd* hebben (*Niet gereageerd: …*, met dezelfde regel als het filter op het tabblad **Deelnemers**, dus altijd hetzelfde aantal) en wanneer de volgende verzending is (de dag, vanaf welk tijdstip en ongeveer hoeveel mails, of *nu*). Daarbij telt dezelfde regel als bij het versturen: wie vandaag al een mail kreeg (ook uit een andere campagne), krijgt pas op de volgende verzenddag weer een, en na het dagplafond van de app of een verzendlimiet van Exchange gaat er vandaag niets meer uit. Boekt iemand voor de dienst van zijn uitnodiging, dan telt hij als geboekt en krijgt hij geen herinnering meer. Annuleert hij (of de balie), dan komen de herinneringen terug zolang het maximum en de uiterste datum het toelaten.

**De vooruitblik.** Op het tabblad **Verzending** (en in het voorbeeld) staat hoeveel afspraken er tot de uiterste datum ongeveer nog passen, naast hoeveel uitgenodigden nog geen afspraak hebben. De app telt de vrije plekken van de eerste dag die nog te boeken is (vandaag plus *Minimaal dagen vooruit*) tot de uiterste datum, nooit verder dan het einde van het boekingsvenster: alleen open dagen, binnen de openingstijden en buiten de pauzes, met het aantal plekken per moment (dus met de afwijkingen per datum, weekdag en dagdeel op **Regels en capaciteit**), min de afspraken die er al staan met hun marge. Dat deelt hij door de gemiddelde duur plus marge van de diensten van de uitgenodigden. Het is *ongeveer*: andere diensten boeken dezelfde plekken. Staat er *Let op*, overweeg dan meer plekken, een latere uiterste datum of minder deelnemers.

**Deelnemers en niet gereageerd.** Op het tabblad **Deelnemers** staat iedereen die bij **Starten** of later met **Nieuwe deelnemers zoeken** in de campagne is gekomen: naam, gebruikersnaam, e-mailadres, dienst en middelen, de stand (met de reden bij afgevallen of mislukt), de datum van de uitnodiging, de datum van de laatste mail en het aantal herinneringen. Bij een concept staat er nog niemand.

10. Kies bij **Stand** bijvoorbeeld **Niet gereageerd**, en typ zo nodig iets bij het zoeken (naam, gebruikersnaam, e-mailadres, dienst of middel). Klik **Zoeken**.
    Verwacht: het aantal gevonden deelnemers en hooguit 50 per pagina.
11. Klik **Exporteren naar Excel** of **Exporteren naar CSV** in de werkbalk.
    Verwacht: een bestand `deskslot-campagne-<nummer>-deelnemers` met dezelfde kolommen en dezelfde keuze als de lijst (hooguit 50.000 rijen). De auditlog noemt alleen de campagne, de stand, of er gezocht is en het aantal rijen.

*Niet gereageerd* is: uitgenodigd en nog geen afspraak, terwijl alle herinneringen zijn verstuurd en daarna nog een herinneringstermijn voorbij is (bij *Maximaal aantal herinneringen* 0: één termijn na de uitnodiging), of terwijl de uiterste datum voorbij is. Wie wacht, is afgevallen, is mislukt of heeft geboekt (ook na de uiterste datum), telt nooit mee. Wil je de lijst naast een lijst uit TOPdesk leggen, zoek dan in Excel met `X.ZOEKEN` op de kolom Gebruikersnaam (het veld *Inlognaam netwerk* in TOPdesk).

Na de bewaartermijn van de deelnemers (zie *Bewaren* hieronder) is de lijst leeg; het tabblad zegt dat dan.

**Nieuwe deelnemers zoeken.** Komt iemand pas na **Starten** in aanmerking (een nieuw middel, of je hebt de datums van een Soort ruimer gemaakt), dan kun je hem toevoegen aan een campagne die loopt of gepauzeerd is, vóór de uiterste datum. Dit gaat nooit vanzelf.

12. Tabblad **Verzending**: klik **Nieuwe deelnemers zoeken**. De app leest TOPdesk opnieuw met dezelfde regels als bij **Starten**.
    Verwacht: hoeveel nieuwe deelnemers er zijn, met een lijst, hoeveel er eerder zijn afgevallen en nu weer passen, en de vooruitblik met de nieuwe erbij.
13. Klik **Toevoegen**. De vraag noemt het aantal. Klik **Toevoegen**.
    Verwacht: *… nieuwe deelnemers zijn toegevoegd*. Ze staan op *Wacht op de uitnodiging* en gaan mee in de gewone verzending, binnen het aantal per verzenddag. **Toevoegen** leest TOPdesk opnieuw: het aantal kan iets anders zijn dan bij het zoeken.

Wie eerder is afgevallen (bij de controle vlak vóór een mail), komt niet opnieuw in dezelfde campagne, ook niet als hij nu wel past; hij wordt apart geteld. Wie bij **Starten** werd overgeslagen (geen uitnodiging), is nooit bewaard: past hij nu wel, dan telt hij gewoon als nieuw.

**Gaat het mis?** *Nieuwe deelnemers zoeken kan alleen bij een campagne die loopt of gepauzeerd is* of *De uiterste datum is voorbij*: maak dan een nieuwe campagne. **Toevoegen** zonder zoeken (of als het zoeken meer dan 10 minuten geleden is) vraagt eerst opnieuw te zoeken.

**Wijzigen tijdens een campagne.** De diensten en de startdatum liggen vast. Het aantal per verzenddag, de dagen, het venster, de herinneringen, de uiterste datum (niet vóór vandaag) en de teksten kun je wijzigen; dat geldt meteen voor de volgende mail.

**Pauzeren, hervatten en beëindigen.** Met **Pauzeren** gaat er niets meer uit tot je **Hervatten** klikt: de app stopt vóór de volgende mail. Een mail die op dat moment al naar Exchange onderweg is, gaat nog uit; dat is hooguit één mail. **Beëindigen** stopt de campagne voorgoed, ook vóór de volgende mail. 30 dagen na de uiterste datum gaat een campagne vanzelf op *Beëindigd*. Wie nog geen uitnodiging had, staat dan op het tabblad **Deelnemers** en in de export als *Niet uitgenodigd (campagne beëindigd)*: er gaat voor hem geen mail meer uit.

**Gaat het mis?**
- *De campagne is vanzelf gepauzeerd: het serviceaccount mag niet versturen als de balie-postbus*: Send As ontbreekt. Er is niets verloren. Laat het oplossen (de handleiding inrichting en overdracht, kopje *4a. De rechten in Exchange*) en klik **Hervatten**. In het Windows-logboek staat melding 1009.
- *Exchange meldde een verzendlimiet*: de campagne gaat morgen verder. Verlaag zo nodig het aantal per verzenddag.
- Een deelnemer staat op *Mislukt*: Exchange weigerde die ene mail; de reden staat bij de afgevallen en mislukte.

**Eén teller per minuut voor alle mail.** De instelling **Maximaal aantal mails per minuut** op de pagina Agenda en e-mail, tabblad Verbinding, geldt voor alle losse mail samen: herinneringen, *Opnieuw uitnodigen*, *Annuleren door de balie* en de campagnes. Voorheen telde elke soort apart, en stond de instelling op het tabblad Herinneringen. Op een dag met een campagne kan een herinnering dus een paar minuten later uitgaan.

**Bewaren.** De app bewaart van elke deelnemer de id in TOPdesk, de gebruikersnaam, de naam, het adres van de laatste mail, de dienst, de middelen en de stand; niet de organisatie, de afdeling of de voornaam. De opschoontaak verwijdert de deelnemers 3 maanden na *Beëindigd* (instelbaar van 1 tot en met 12 maanden op de pagina Instellingen, tabblad Bewaartermijn, nooit langer dan de bewaartermijn van de afspraken). De campagne zelf blijft staan, zonder personen.

Wil je een beëindigde campagne eerder kwijt, met haar deelnemers:

14. Open de campagne (in het blok *Beëindigd (n)*). Exporteer eerst de deelnemers op het tabblad **Deelnemers** als je de lijst wilt bewaren.
15. Tabblad **Instellingen**: klik **Verwijderen**. De vraag noemt hoeveel deelnemers en mails verdwijnen, en dat de afspraken zelf blijven staan. Typ de naam van de campagne precies zoals hij er staat en klik **Definitief verwijderen**.
    Gingen er vandaag nog mails van deze campagne uit, dan zegt de vraag dat ook: na het verwijderen weet de app niet meer wie vandaag al een mail kreeg, dus een andere campagne kan die mensen vandaag nog een mail sturen. Verwijder zo'n campagne liever de volgende dag.
    Verwacht: *De campagne … is verwijderd. Deelnemers verwijderd: …. Mails verwijderd: ….* De campagne staat niet meer in de lijst. De auditlog noemt alleen de naam en de aantallen.
    **Gaat het mis?** Een naam met een andere hoofdletter telt als fout; er verandert dan niets. Staat er *Er wordt nog iets verstuurd voor deze campagne*, dan is de app net met een mail van deze campagne bezig: probeer het over een paar minuten opnieuw.

## 4. Regels en capaciteit

**Wie:** Beheerder.

Op de pagina **Regels en capaciteit** staan de regels voor alle diensten samen.

![De pagina Regels en capaciteit met plekken, marge, openingstijden, pauzes, gesloten dagen en afwijkingen](images/admin-rules-1366-light.png)

| Instelling | Wat het doet |
|---|---|
| Aantal plekken | Hoeveel gebruikers tegelijk aan de balie kunnen. Alle diensten delen de plekken. De app kijkt naar het drukste moment: een lange afspraak past naast korte die na elkaar liggen |
| Marge tussen afspraken | De tijd na een afspraak voordat dezelfde plek weer vrij is |
| Stap voor begintijden | Om de hoeveel minuten een afspraak kan beginnen: 5, 10, 15, 20 of 30 (standaard 15). Alle diensten beginnen op deze stap, vanaf de openingstijd, ook na een pauze |
| Opening en sluiting | De eerste begintijd en de tijd waarop de laatste afspraak klaar moet zijn |
| Minimaal dagen vooruit, maximaal weken vooruit | Het boekingsvenster |
| Minimale voorbereidingstijd | Hoeveel minuten vóór het begin een tijd niet meer te boeken is |
| Vasthoudtijd | Hoe lang een gekozen tijd wordt vastgehouden tot de gebruiker boekt |
| Pauzes | Tijden zonder afspraken |
| Gesloten dagen | Dagen dat de balie dicht is, zoals feestdagen |
| Afwijkend aantal plekken | Een ander aantal op een datum of weekdag, eventueel een dagdeel, met een reden. 0 plekken is dicht |

1. Wijzig wat nodig is. Gebruik **Pauze toevoegen**, **Dag toevoegen** en **Afwijking toevoegen** voor een nieuwe regel.
2. Klik **Opslaan** onderaan.
   Verwacht: *De regels zijn opgeslagen en gelden direct.*

De app waarschuwt vóór het opslaan in drie gevallen:

- **Meer afspraken dan plekken.** Je verlaagt het aantal plekken, en op een moment zitten er dan meer gebruikers tegelijk dan er plekken zijn. Die blijven staan; nieuwe boekingen op die momenten worden geweigerd.
- **Gesloten dagen met afspraken.** Je sluit een dag waarop al afspraken staan. Die blijven staan: laat de balie ze annuleren (de [Handleiding balie](HANDLEIDING-BALIE.md), kopje "Annuleren door de balie").
- **Een kort venster.** Het boekingsvenster is korter dan 7 dagen. Een venster zonder dagen weigert de app.

Klik in alle drie de gevallen **Niet opslaan** als je het niet bedoelde, of **Toch opslaan**.

### De stap voor begintijden kiezen

- Kies de duur van een dienst plus de marge als veelvoud van de stap. Met stap 15 en marge 5 past een dienst van 25 of 40 minuten precies (30 en 45 minuten); dan blijft er geen tijd ongebruikt.
- Laat een pauze op de stap eindigen. Met stap 15 en een pauze tot 13:00 is 13:00 de eerste tijd na de pauze; met een pauze tot 13:10 wordt dat 13:15.
- Een kleinere stap geeft gebruikers meer keuze, maar het raster in de PDF *Afspraken per dag* wordt dan langer.
- Bestaande afspraken blijven staan als je de stap wijzigt, ook als ze niet op de nieuwe stap liggen.

## 5. Startpagina en mededeling

**Wie:** Beheerder.

### Mededeling

Een mededeling is een balk bovenaan de gebruikerspagina, bijvoorbeeld als de balie een dag dicht is.

1. Pagina **Startpagina**, tabblad **Mededeling**.
2. Zet **Mededeling tonen** aan en kies het **Niveau**: Info, Waarschuwing of Storing.
3. Typ de **Tekst**: alleen platte tekst, hooguit 300 tekens. Schrijf geen namen of persoonsgegevens: iedereen die de site bereikt, ziet hem.
4. Vul eventueel **Tonen vanaf** en **Tonen tot en met** in.
5. Klik **Mededeling opslaan**.
   Verwacht: het **Voorbeeld** toont de balk, met *Nu zichtbaar voor gebruikers.*

![Het tabblad Mededeling met niveau, tekst, datums en het voorbeeld van de balk](images/admin-announcement-1366-light.png)

### Teksten en vorige versies

1. Tabblad **Teksten**: de titel, de ondertitel en de toelichting boven de tegels.
2. Klik **Voorbeeld bekijken**, daarna **Opslaan**.
3. Tabblad **Vorige versies**: de vorige tien versies. Met **Bekijken** zie je er een, met **Terugzetten** maak je hem weer de huidige. Er gaat niets verloren.

## 6. Gebruikers

**Wie:** Beheerder.

Op de pagina **Gebruikers** staan alle gebruikers die zich ooit met SSO hebben aangemeld. Naam, e-mail, organisatie, afdeling en voornaam komen van de aanmelding; die kun je hier niet wijzigen. De voornaam staat alleen in het paneel en is alleen voor de aanhef in de e-mails.

![De pagina Gebruikers met de zoekvelden, de lijst en het paneel van een gebruiker met Rol opslaan en Blokkeren](images/admin-users-1366-light.png)

1. Zoek op naam, gebruikersnaam, e-mail, organisatie, afdeling of id. Kies eventueel ook een organisatie, een afdeling of een **Rol** (bijvoorbeeld alleen Beheerder, om te zien wie er rechten heeft). Klik **Zoeken**. Lokale accounts (de noodtoegang) staan niet in deze lijst.
2. Klik op de naam. Rechts opent het paneel.
3. **Een rol geven:** kies de **Rol** (Gebruiker, Baliemedewerker of Beheerder) en klik **Rol opslaan**. De rol geldt bij het volgende verzoek van die gebruiker.
4. **Blokkeren:** klik **Blokkeren** en bevestig. De gebruiker kan niet meer aanmelden; bestaande afspraken blijven staan. Met **Deblokkeren** draai je het terug.
5. **De interne id:** met **Id kopiëren** kopieer je de id. Plak die in de auditlog bij *Zoeken in de tekst* om alles over deze gebruiker te vinden.

Er blijft altijd minstens één beheerder. Je kunt jezelf niet blokkeren.

**Tabblad Toegang:**

- **Toegestane organisaties**: alleen gebruikers van deze organisaties kunnen aanmelden. Leeg betekent iedereen. Klik **Toevoegen** en daarna **Organisaties opslaan**. Sluit je een gebruiker met een rol uit, dan waarschuwt de app eerst.
- **Scheidingsteken**: het teken tussen hoofdafdeling en afdeling (standaard `/`). Klik **Scheidingsteken opslaan**. Verander het alleen als de afdelingen anders binnenkomen.

## 7. Overzicht en export

**Wie:** Beheerder.

Op de pagina **Overzicht en export** zie je de afspraken over een dag, een periode of alles, en exporteer je ze.

![De pagina Overzicht en export met de werkbalk, de filters op periode, diensten en status, en het zoekveld](images/admin-export-1366-light.png)

1. Kies de **Periode**: één dag, van en tot en met, of alle afspraken.
2. Vink eventueel **Diensten** en **Status** aan. Geen vinkje betekent: alle.
3. Zoek eventueel op naam, e-mailadres of gebruikersnaam. Klik **Zoeken**.
4. Klik in de werkbalk **Exporteren naar Excel** of **Exporteren naar CSV**.
   Verwacht: een bestand met precies de afspraken van je selectie, alle pagina's.

De kolom **Gebruikersnaam** is de korte aanmeldnaam van de gebruiker. De kolom **Geannuleerd door** zegt bij een geannuleerde afspraak wie annuleerde: *Gebruiker*, *Balie*, of *Verzet* (de gebruiker koos een andere tijd; de nieuwe afspraak staat er ook in). Bij andere afspraken is hij leeg. De kolom **Keer niet verschenen** telt hoe vaak die persoon niet kwam; dat heeft geen gevolgen.

**Vergelijken in Excel.** Zet de export in een werkblad *Export*. Staat in je eigen lijst de gebruikersnaam in kolom A, dan zoek je de datum van de afspraak zo op:

```
=X.ZOEKEN(A2;Export!D:D;Export!A:A;"geen afspraak")
```

Heb je een eigen Excel-sjabloon dat op de kolomkop of de plaats van een kolom zoekt, controleer het dan: sinds de kolom **Geannuleerd door** staat **Keer niet verschenen** één kolom verder. De kolommen ervoor (ook **Gebruikersnaam**) staan op hun plek.

Het bestand bevat persoonsgegevens. Bewaar het alleen zo lang als nodig en gooi het daarna weg.

## 8. Rapporten

**Wie:** Beheerder.

De pagina **Rapporten** is dezelfde als voor de balie. Zie de [Handleiding balie](HANDLEIDING-BALIE.md), kopje "Rapporten". Kijk vooral naar **Conflicten** na een wijziging van de regels: daar staan afspraken die niet meer passen. In **Bezetting en voortgang** staan de geannuleerde afspraken in drie kolommen: geannuleerd door de gebruiker, geannuleerd door de balie, en verzet. Een verzette afspraak is geen annulering: de gebruiker koos een andere tijd.

## 9. De teksten op Agenda en e-mail

**Wie:** Beheerder.

De pagina **Agenda en e-mail** heeft tabbladen voor de koppeling en voor de teksten. De koppeling zelf staat in de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md), kopje "De koppeling in de app". Hier gaat het alleen om de teksten en de schakelaars.

Elk tabblad met een tekst werkt hetzelfde:

1. Leeg betekent: de tekst van de app. Met **Tekst van de app invullen** zie je die en kun je hem aanpassen.
2. Gebruik de invulplaatsen die onder het veld staan. Een koppeling moet beginnen met `https://` of `mailto:`. Plak je tekst met een koppeling die met `http://` begint, dan wordt die koppeling meteen gewone tekst en staat onder het veld *Een of meer geplakte koppelingen zijn weggehaald; de tekst is gebleven.* Maak de koppeling dan opnieuw met een `https://`-adres.
3. Bekijk het voorbeeld. Links zijn in het voorbeeld niet aanklikbaar. Een voorbeeld blijft 10 minuten bewaard; staat er daarna *Dit voorbeeld is verlopen*, klik dan opnieuw op de knop voor het voorbeeld.
4. Sla op met de knop van dat tabblad.

| Tabblad | Wat je aanpast | Knop voor het voorbeeld | Knop om op te slaan |
|---|---|---|---|
| Afspraaktekst | De standaardtekst van de uitnodiging in de agenda | **Voorbeeld van de afspraak** | **Opslaan** |
| Herinneringen | Aan of uit, het tijdstip, het voorvoegsel en de tekst | **Voorbeeld van de herinnering** | **Herinneringen opslaan** |
| Opnieuw uitnodigen | De mail na *Niet verschenen* | **Voorbeeld van de uitnodiging** | **Tekst van de uitnodiging opslaan** |
| Annuleren door de balie | Aan of uit, en de mail met de reden | **Voorbeeld van de e-mail** | **Annuleren door de balie opslaan** |
| Dagrapport | Aan of uit, de ontvangers, het tijdstip, de dag en de tekst | **Voorbeeld van het dagrapport** | **Dagrapport opslaan** |

![Het tabblad Herinneringen met de status, de schakelaar, het tijdstip, het voorvoegsel en de tekst](images/admin-reminders-1366-light.png)

**De aanhef.** De teksten van de app beginnen met `{aanhef}`. Die wordt "Beste Jan," met de voornaam uit de aanmelding. Zonder voornaam gebruikt de app het deel na de komma van de naam ("Vries, Jan de" wordt "Beste Jan de,"), anders de hele naam, en zonder naam "Goedendag,". Dat geldt voor de afspraak, de herinnering, *Opnieuw uitnodigen* en *Annuleren door de balie*, niet voor het dagrapport. `{naam}` blijft de volledige naam.

**Een eigen tekst met "Beste {naam},".** Een tekst die je zelf hebt opgeslagen, verandert de app nooit. Begint jouw tekst met "Beste {naam},", dan krijgt een gebruiker "Beste Vries, Jan de,". Zo pas je hem aan:

1. Open het tabblad met de tekst (of bij een dienst het tabblad **Afspraaktekst** in het paneel).
2. Vervang "Beste {naam}," door `{aanhef}`. Laat de rest van de zin staan.
3. Bekijk het voorbeeld. Verwacht: de tekst begint met "Beste Jan,".
4. Sla op met de knop van dat tabblad.

Heb je nooit een eigen tekst opgeslagen (het veld is leeg), dan hoef je niets te doen: de app gebruikt dan vanzelf haar eigen tekst met `{aanhef}`.

**Testmail.** Op het tabblad **Herinneringen** stuur je met **Testmail versturen** een herinnering met verzonnen gegevens naar `<eigen-adres>`. Doe dat na elke wijziging van de tekst.

**Het dagrapport.** Elke werkdag gaat de PDF *Afspraken per dag* naar de **Ontvangers**. Op een gesloten dag of een dag zonder afspraken gaat er niets uit. De status toont het laatste en het volgende dagrapport.

![Het tabblad Dagrapport met de ontvangers, het tijdstip, de keuze van de dag en de tekst](images/admin-dayreport-1366-light.png)

**Meldingen per e-mail.** Op het tabblad **Meldingen** staat wie een e-mail krijgt bij een storing van TOPdesk. De status toont de laatste melding en of TOPdesk nu een storing heeft. Verandert een ontvanger, pas dan de lijst aan en klik **Meldingen opslaan**; stuur daarna met **Testmelding versturen** een voorbeeld. De meldingen hebben geen eigen tekst.

**Mislukte afspraken.** Op het tabblad **Overzicht** staan afspraken die niet in de agenda kwamen, met de reden. Klik **Opnieuw proberen**. Lukt het weer niet, vraag dan `<applicatiebeheer>` de koppeling na te kijken.

## 10. De auditlog

**Wie:** Beheerder.

De pagina **Auditlog** toont wie wat deed en wanneer, nieuwste eerst. Standaard zie je de laatste 30 dagen.

![De pagina Auditlog met de werkbalk, de filters en de eerste regels](images/admin-auditlog-1366-light.png)

1. Kies de **Periode**.
2. Kies eventueel een **Soort** (bijvoorbeeld alles over diensten) en bij **Wie** een vaste waarde, of typ een deel van een naam bij **Naam bevat**.
3. Typ eventueel tekst bij **Zoeken in de tekst**, bijvoorbeeld een interne id van een gebruiker.
4. Klik **Zoeken**.
   Verwacht: het aantal regels en de lijst. De kolommen *Gebruiker* en *Afspraak* noemen om welke gebruiker of afspraak het gaat.
5. Nodig voor een incident? Klik **Exporteren naar Excel** of **Exporteren naar CSV**. Je krijgt dezelfde selectie.

Het bestand bevat namen en IP-adressen. Bewaar het niet langer dan nodig.

## 11. Het gegevensoverzicht

**Wie:** Beheerder.

De pagina **Gegevensoverzicht** zegt welke persoonsgegevens de app bewaart, waarom, wie ze ziet en hoe lang. Het toont de bewaartermijn die nu is ingesteld.

1. Is de bewaartermijn gewijzigd (pagina **Instellingen**, tabblad **Bewaartermijn**)? Open dan het gegevensoverzicht.
2. Klik **Afdrukken** en bewaar het als PDF.
3. Geef het aan de functionaris gegevensbescherming.

## 12. Je eigen account

**Wie:** Beheerder.

**Met SSO.** Je rechten in het beheer gelden alleen vanaf de toegestane IP-adressen, en vervallen na 30 minuten zonder klikken of 8 uur na het aanmelden. Meld je dan opnieuw aan met **Aanmelden met SSO**.

**Met een lokaal account.** Dat is de noodtoegang. Je wijzigt je wachtwoord zelf:

1. Klik **Wachtwoord wijzigen** in de kopbalk, naast **Uitloggen**.
2. Vul je huidige wachtwoord in en twee keer het nieuwe (minimaal 14 tekens).
3. Klik **Opslaan**.
   Verwacht: *Je wachtwoord is gewijzigd. Je andere sessies zijn beëindigd.*

![De pagina Wachtwoord wijzigen met de drie velden en de knoppen Opslaan en Annuleren](images/desk-password-1366-light.png)

## 13. Meest voorkomende vragen

| Wat je ziet | Oorzaak | Wat je doet |
|---|---|---|
| Een gebruiker ziet een dienst niet | De dienst is niet actief, valt buiten *Zichtbaar van* en *Zichtbaar tot*, de gebruiker heeft geen toegang, of zijn middelen in TOPdesk passen niet bij de Soorten | Controleer de dienst; gebruik **Test deze gebruiker** op het tabblad Toegang en **Test een gebruiker** op de pagina TOPdesk |
| Een gebruiker ziet "Je gegevens zijn niet compleet" | De aanmelding geeft geen organisatie of afdeling door, en de regels hebben die nodig | Maak een persoonlijke uitzondering, of laat de gegevens in Active Directory aanvullen |
| Een gebruiker ziet geen vrije dagen | Het boekingsvenster, de plekken of de gesloten dagen | Pagina Regels en capaciteit |
| Een baliemedewerker of beheerder komt niet in het beheer | Buiten de toegestane IP-adressen, of de rechten zijn verlopen | Laat die opnieuw aanmelden vanaf de werkplek op kantoor |
| Een herinnering of uitnodiging komt niet aan | Het adres valt buiten de toegestane ontvangstdomeinen, of Send As ontbreekt | Agenda en e-mail, tabblad Overzicht of Herinneringen; anders `<applicatiebeheer>` |
| Een dienst kan niet worden verwijderd | Er staan nog toekomstige afspraken | Laat de balie ze annuleren, of wacht tot ze voorbij zijn |
| Rapport Conflicten toont afspraken | De regels zijn gewijzigd nadat er was geboekt | Overleg met de balie of ze de afspraken annuleert |
| Een campagne verstuurt niets | Geen verzenddag of open dag, buiten het venster, gepauzeerd, of het aantal van vandaag is al verstuurd | Pagina Campagnes, tabblad Verzending: de stand en de volgende verzending |

## Meer weten

- Het werk aan de balie: de [Handleiding balie](HANDLEIDING-BALIE.md).
- Inrichten, koppelingen, back-up en bewaking: de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md).
- De installatie: de [Handleiding installatie](HANDLEIDING-INSTALLATIE.md).
