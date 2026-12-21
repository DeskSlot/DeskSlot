# Functioneel Ontwerp: DeskSlot

**Stand:** 7 december 2026

**Voor wie:** de opdrachtgever, functioneel beheerders en iedereen die wil weten wat het systeem doet: wat een gebruiker ziet, wat de balie doet en wat een beheerder instelt. Hoe het gebouwd, geïnstalleerd en gekoppeld is, staat in het technisch ontwerp (`docs/TO-DeskSlot.md`, hierna TO). De handleidingen voor beheerders en de balie staan in `docs/`.

**Leeswijzer.** Hoofdstuk 1 en 2 geven het doel, de rollen en de begrippen. Hoofdstuk 3 tot en met 6 beschrijven wat een gebruiker meemaakt: aanmelden, een afspraak maken, welke tijden er zijn en welke diensten hij ziet. Hoofdstuk 7 tot en met 11 volgen het menu van het beheerportaal: de werkwijze, *Dagelijks werk*, *Inrichting*, *Koppelingen* en *Beheer*. Hoofdstuk 12 tot en met 15 gaan over gegevens, meldingen, niet-functionele eisen en de huisstijl. Hoofdstuk 16 noemt wat nog niet gebouwd is.

---

## 1. Doel en uitgangspunten

### 1.1 Doel
Gebruikers van de Servicedesk, eigen medewerkers en mensen van andere organisaties, reserveren zelf een tijd aan de balie, bijvoorbeeld om een laptop of telefoon om te ruilen. Zo blijven grote vervangingsacties (bijvoorbeeld 400 laptops en 400 telefoons) beheersbaar. De app kan ook worden gebruikt voor ander werk aan een servicedesk dat een afspraak vraagt, zoals een nieuwe medewerker, een reparatie of een reset van een account.

Aan de balie zit één grote tafel met een aantal plekken (standaard 5). Eén baliemedewerker helpt iedereen aan die tafel. Alle diensten delen dezelfde plekken.

De afspraak komt in de Exchange-agenda van de balie, en de gebruiker krijgt een uitnodiging met een link naar de app om te wijzigen of te annuleren.

### 1.2 Gebruiksmoment
De app wordt gebruikt tijdens vervangingsacties, niet het hele jaar door. Daarom:
- Er zijn periodes zonder diensten. De startpagina zegt dan dat er nu geen afspraak te maken is, en er gaat geen dagrapport uit.
- Een dienst wordt per actie gemaakt, met een periode *Zichtbaar van* en *Zichtbaar tot*, vaak als kopie van de dienst van een vorige actie. Na de actie maakt de beheerder hem niet actief; de afspraken blijven bewaard. Een oude dienst zonder toekomstige afspraken kan hij verwijderen, met zijn afspraken uit het verleden (9.1).
- Onderhoud en updates kunnen tussen de acties door; een hoge beschikbaarheid buiten de acties is niet nodig.

### 1.3 Buiten scope
- Betalingen, voorraadbeheer van apparaten en het registreren van de uitgifte in TOPdesk.
- Een mobiele app. De site werkt wel op een telefoon.

### 1.4 Uitgangspunten
- **Herbruikbaar.** Een andere organisatie kan de app zonder codewijziging gebruiken: naam, tijdzone, regels, teksten en koppelingen stelt de beheerder in (15.3).
- **Beheer in het portaal.** Wat een beheerder in het dagelijks gebruik wil wijzigen, staat in het beheerportaal en werkt direct, zonder herstart en zonder bestanden te bewerken. Elke wijziging komt in de auditlog. Alleen wat de app nodig heeft vóór hij zijn database kan lezen (de database-verbinding, de omgeving en het adres en de poort) staat in de configuratie van de server.
- **Geen internet nodig.** De app werkt op een server zonder internet (14.6).
- **Zo min mogelijk persoonsgegevens.** Naam, e-mailadres, organisatie, afdeling, gebruikersnaam en eventueel de voornaam; geen telefoonnummers (12.1).
- **Status nooit alleen met kleur.** Groen, grijs, rood en oranje hebben altijd ook een woord of een stijl (14.3).

---

## 2. Rollen en begrippen

### 2.1 Rollen

| Rol | Wie | Mag |
|---|---|---|
| **Gebruiker** | Iedereen die zich met SSO kan aanmelden | Een afspraak maken, wijzigen en annuleren, alleen de eigen afspraken |
| **Baliemedewerker** | Medewerker aan de balie | De pagina's **Afspraken** en **Rapporten**: het dagoverzicht en de PDF, aanwezigheid registreren, opnieuw uitnodigen, afspraken annuleren (ook alle afspraken van een dag), de rapporten en **Nu mailen** |
| **Beheerder** | Functioneel beheerder | Alles van de baliemedewerker, en verder het hele beheerportaal: diensten, regels en capaciteit (ook een dag sluiten), de startpagina, de koppelingen, gebruikers, instellingen, de auditlog, het overzicht met de export en de campagnes. **Alleen een beheerder maakt en wijzigt diensten** |

- Een aanmelding met SSO geeft altijd de rol **Gebruiker**. De rollen **Baliemedewerker** en **Beheerder** kent een beheerder toe in de app, op de pagina **Gebruikers** (11.1). Een rol komt nooit uit de aanmelding, dus niet uit groepen of claims van de aanbieder.
- De eerste beheerder is een lokaal account, gemaakt op de server (11.3). Lokale accounts zijn verder alleen noodtoegang.
- Een rol geeft alleen rechten vanaf de toegestane IP-adressen en binnen een beperkte tijd na het aanmelden (3.4).

### 2.2 Begrippen

| Begrip | Betekenis |
|---|---|
| **Dienst** | Iets waarvoor je een afspraak maakt, bijvoorbeeld "Laptop vervangen (uitgifte 2022)". Getoond als tegel. Naam en ondertitel staan achter elkaar als "naam (ondertitel)", zonder haakjes als er geen ondertitel is; zo staat een dienst ook in de schermen, de afspraak en de rapporten. |
| **Tijd** (tijdslot) | Een begintijd met de duur van de dienst, bijvoorbeeld 10:00 – 10:25. Tijden staan altijd in 24 uur. |
| **Plek** | Een werkplek aan de tafel. Op elk moment zitten er nooit meer gebruikers dan er plekken zijn. |
| **Marge** | Tijd na een afspraak waarin de plek nog bezet telt, zodat de baliemedewerker kan afronden (standaard 5 minuten). |
| **Gesloten dag** | Een dag waarop de balie dicht is. Een dagdeel sluit je met 0 plekken (9.2). |
| **Vasthouden** | Een gekozen tijd blijft een paar minuten voor de gebruiker gereserveerd terwijl hij de samenvatting leest. |
| **Gebruikersnaam** | De leesbare code van een gebruiker uit de aanmelding (bij de opdrachtgever de vier letters van de aanmeldnaam). Een gegeven, geen sleutel; de app herkent mensen aan een ander, vast gegeven (3.1). |
| **Middel-ID** | Het nummer van een apparaat in TOPdesk, bijvoorbeeld `G22759`: een letter en twee cijfers voor het jaar (22 = 2022), dan een volgnummer. Staat op een sticker op het apparaat. |
| **Soort** | Een sjabloon van TOPdesk Asset Management, bijvoorbeeld Laptop of Smartphone. Een dienst kan één of meer Soorten hebben (6.3). |
| **Middelen** | De apparaten van een gebruiker die bij een dienst passen, als Soort met Middel-ID, bijvoorbeeld "Laptop W22001". |

**Statussen van een afspraak**

| Status | Betekenis |
|---|---|
| *Geboekt* | De afspraak staat. |
| *Verschenen* | De balie heeft vastgelegd dat de gebruiker er was. |
| *Niet verschenen* | De balie heeft vastgelegd dat de gebruiker niet kwam. Alleen ter informatie; er volgt niets. |
| *Niet geregistreerd* | De afspraak is voorbij en niemand heeft vastgelegd of de gebruiker kwam. Wordt automatisch gezet als de gebruiker voor dezelfde dienst opnieuw boekt (5.5). |
| *Geannuleerd* | Geannuleerd door de gebruiker of door de balie, of vervangen door een andere tijd (verzet). Wie het deed, blijft bewaard (8.4). |

---

## 3. Aanmelden

### 3.1 Gebruikers met SSO
- SSO is de enige manier waarop een gewone gebruiker zich aanmeldt. Het werkt met elke aanbieder van OpenID Connect, zoals ADFS of Entra ID.
- Een bezoeker zonder sessie ziet het **keuzescherm** *Aanmelden* ("Meld je aan om een afspraak te maken of je afspraken te bekijken.") met de knop **Aanmelden met SSO**. Met de instelling *Automatisch* (10.1) gaat hij meteen naar de aanbieder. Na afmelden komt altijd het keuzescherm, zodat iemand niet meteen weer wordt aangemeld. Vóór het aanmelden staat er rechtsboven niets.
- **Eigen gebruiker.** Bij de eerste aanmelding maakt de app een gebruiker aan. Bij een volgende aanmelding herkent hij dezelfde persoon aan een vast, instelbaar gegeven van de aanbieder (de sleutel; welke dat is, staat in TO 5.3 en 5.4) en werkt hij de gegevens bij. De app bewaart per gebruiker alleen: naam, laatst bekend e-mailadres, organisatie, afdeling, optioneel de gebruikersnaam (alleen voor weergave en TOPdesk), optioneel de voornaam (alleen voor de aanhef in de e-mails) en de eerste en laatste aanmelding. Gebruikers vullen deze gegevens nooit zelf in.
- **De sleutel** moet uniek zijn over alle forests en stabiel blijven, ook bij een naamswijziging en liefst bij een wissel van aanbieder. De beheerder stelt hem in op de pagina SSO (10.1). De afweging bij Active Directory: *objectGUID* is uniek en vast zolang het account bestaat (niet als het opnieuw wordt gemaakt of naar een ander forest gaat); *mS-DS-ConsistencyGuid* is bedoeld als vast anker, maar is vaak niet gevuld; een *SID* verandert bij een migratie naar een ander domein; *UPN*, e-mailadres en *sAMAccountName* veranderen bij een naamswijziging of zijn alleen binnen één forest uniek; *`sub`* is bij ADFS per applicatie anders. Bij de opdrachtgever is objectGUID gekozen. De gebruikersnaam en het e-mailadres blijven gegevens, geen sleutel.
- Een gewijzigde organisatie of afdeling telt pas na de volgende aanmelding: na **Afmelden** en opnieuw aanmelden, of als de sessie is verlopen.
- **Geweigerd:** stuurt de aanbieder de sleutel niet mee, dan wordt niemand aangemeld. Het e-mailadres is standaard verplicht (instelling op de pagina SSO); zonder adres wordt niemand aangemeld. Staat die instelling uit, dan wordt iemand zonder adres wel aangemeld, maar komt er geen agenda-uitnodiging. Zonder organisatie wordt iemand wel aangemeld, tenzij er een lijst met toegestane organisaties is (11.1). Een geblokkeerde gebruiker kan zich niet aanmelden. De meldingen staan in hoofdstuk 13.
- Rechtsboven staat na het aanmelden "Ingelogd als [naam]" met de knop **Afmelden**.

### 3.2 Afmelden
- **Afmelden** beëindigt de sessie in de app. Staat **Ook afmelden bij de aanbieder** aan (standaard) en ondersteunt de aanbieder het, dan eindigt ook de sessie bij de aanbieder, zodat opnieuw aanmelden weer om het wachtwoord vraagt. De gebruiker komt terug op de startpagina met "Je bent afgemeld."
- Ondersteunt de aanbieder geen afmelden, of is hij niet bereikbaar, dan eindigt alleen de sessie in de app, en zegt de pagina dat de gebruiker bij de aanbieder aangemeld blijft tot hij de browser sluit.
- **Aanmelden zonder wachtwoord:** meldt de browser automatisch aan met Windows, dan meldt **Aanmelden met SSO** na **Afmelden** direct weer aan. Op een pc in het domein gebeurt dat met de Windows-sessie, op een pc buiten het domein met de naam en het wachtwoord die de browser onthoudt tot alle vensters dicht zijn. Op een gedeeld apparaat sluit de gebruiker daarom na gebruik de browser.
- Alleen de eigen sessie eindigt; wat de aanbieder met andere toepassingen doet, bepaalt de aanbieder.

### 3.3 Aanmelden op het beheerportaal
- Baliemedewerkers en beheerders melden zich op `/admin/` aan met **Aanmelden met SSO**. Staat SSO aan, dan staat bovenaan "Baliemedewerkers en beheerders melden zich aan met SSO. De beheerder kent de rol toe op het tabblad Gebruikers." met die knop, en daaronder het blok **Lokaal account (noodtoegang)** met gebruikersnaam en wachtwoord. Staat SSO uit, dan is er alleen het lokale formulier.
- Een lokaal account werkt alleen voor het beheerportaal, niet voor het reserveren.
- Wie zich aanmeldt met SSO maar geen rol heeft (of buiten de toegestane IP-adressen zit), krijgt geen toegang tot het beheer.
- Na het inloggen opent iedereen op de pagina **Afspraken**.

### 3.4 Sessies en rechten
- Een sessie van een gebruiker duurt hooguit een instelbaar aantal uren (standaard 8).
- De rechten van een baliemedewerker of beheerder gelden alleen:
  - vanaf de **toegestane IP-adressen** (11.2; buiten die adressen is iemand een gewone gebruiker);
  - binnen een instelbare tijd na het aanmelden (standaard 8 uur, nooit langer dan de sessie);
  - en vervallen na 30 minuten zonder gebruik (instelbaar). Daarna opnieuw aanmelden.
- Een lokale beheersessie vervalt na 30 minuten zonder gebruik en hooguit 8 uur na het inloggen. Een nieuwe rol, een blokkade of een gewijzigd wachtwoord geldt bij het volgende verzoek (11.3).

---

## 4. Een afspraak maken (de gebruikerspagina)

De stappen: startpagina met tegels → kalender → tijden → samenvatting → bevestiging. Wijzigen en annuleren gaan via de startpagina of de link in de uitnodiging.

### 4.1 De startpagina
- **Mededeling.** Helemaal bovenaan kan een balk over de hele breedte staan met een mededeling van de beheerder, in drie niveaus: **Info** (blauw), **Waarschuwing** (oranje) en **Storing** (rood). Het woord staat vóór de tekst, zodat het niveau niet alleen aan de kleur te zien is; een schermlezer meldt een waarschuwing of storing direct. De balk staat op elke stap, ook op het keuzescherm en de pagina's die een aanmelding weigeren, zodat ook een storing van het aanmelden te melden is. Een gebruiker kan hem niet wegklikken. Een open pagina haalt de mededeling elke 5 minuten opnieuw op. Instellen: 9.3.
- **Je afspraken.** Bovenaan staat elke afspraak die nog niet voorbij is, met dienst, dag en tijd en de knoppen **Wijzigen** en **Annuleren**, of de reden waarom dat niet meer kan (4.6).
- **Teksten.** Een titel (standaard "Waarvoor wil je een afspraak maken?"), een ondertitel (standaard "Kies de dienst die bij jouw apparaat past.") en een toelichting met opmaak, bijvoorbeeld over de stickers en jaartallen. De beheerder past ze aan (9.3).
- **Tegels.** Per dienst die nu te boeken is één tegel met icoon, naam en ondertitel, in de volgorde die de beheerder kiest. Alleen actieve diensten binnen *Zichtbaar van* en *Zichtbaar tot*. Welke tegels een gebruiker ziet, bepalen ook de toegangsregels (6.1) en het TOPdesk-filter (6.3):
  - zonder toegang is de tegel standaard verborgen; staat de dienst op *tonen*, dan is hij uitgeschakeld met "Geen toegang tot deze dienst.";
  - ontbreekt een gegeven dat de uitkomst bepaalt, dan is de tegel altijd zichtbaar en uitgeschakeld met "Je gegevens zijn niet compleet; neem contact op met de Servicedesk.";
  - met het TOPdesk-filter ziet de gebruiker alleen de diensten die bij zijn apparaten passen. Laat het filter precies één tegel over, dan is de ondertitel "Deze dienst past bij jouw apparaat." Eén tegel is even breed als bij meer tegels.
- **Mijn apparaat staat er niet bij.** Heeft het filter iets weggelaten en heeft de beheerder deze link aangezet, dan staat onder de tegels een link waarmee de gebruiker alle diensten ziet, met "Je ziet nu alle diensten, ook die niet bij je apparaten passen volgens de gegevens van de Servicedesk." en de link terug "Alleen de diensten voor mijn apparaten tonen".
- **Geen tegel.** Is er geen enkele tegel, dan staat er alleen de titel en "Er is op dit moment geen afspraak voor je te maken. Denk je dat dit niet klopt? Neem contact op met de Servicedesk." De ondertitel en de toelichting zouden die zin tegenspreken en staan er dan niet.
- **Een tegel met een afspraak.** Heeft de gebruiker voor een dienst al een afspraak, dan opent de tegel geen kalender maar een scherm met die afspraak ("Je hebt al een afspraak voor deze dienst op [dag] om [tijd].") met **Terug**, en **Wijzigen** en **Annuleren** zolang dat kan.

Voorbeeldtegels: *Laptop vervangen (uitgifte 2021 en eerder)*, *Laptop vervangen (uitgifte 2022)*, *Telefoon vervangen (uitgifte 2021 en eerder)*. Een tablet of monitor krijgt gewoon een eigen dienst.

### 4.2 De kalender
- Titel "[dienst]: kies een dag". Een maandkalender met alleen de werkdagen maandag tot en met vrijdag; het weekend staat er niet in.
- **Groen en aanklikbaar:** een dag met minstens één vrije tijd. **Grijs:** een dag zonder (vol, gesloten, voorbij, of buiten het boekingsvenster). Een legenda onder de kalender noemt *Beschikbaar* en *Niet beschikbaar*, en een schermlezer hoort het bij elke dag.
- De kalender opent op de **eerste maand met een vrije dag**: de huidige maand als daar een in zit, anders de volgende, tot het einde van het boekingsvenster. Ook bij **Wijzigen**.
- Pijlen naar de vorige en volgende maand: terug tot de huidige maand, vooruit tot het einde van het boekingsvenster.
- Is er in het hele venster geen vrije dag, dan opent de huidige maand met "Er zijn nu geen vrije momenten voor deze dienst."
- **Boven de kalender** staat bij een nieuwe afspraak "Je maakt een afspraak voor [dienst]: Laptop W22001 en Smartphone G21001.", met de middelen die de tegel laten passen (6.3); zonder middelen "Je maakt een afspraak voor [dienst].". Bij het verzetten staat er "Je verplaatst je bestaande afspraak. Kies een nieuwe dag."
- **Directe link.** `https://[webadres van de app]/?service=[nummer van de dienst]` opent na het aanmelden (ook via het keuzescherm of met *Automatisch*) meteen de kalender van die dienst, als die dienst een tegel van de gebruiker is. Heeft hij er al een afspraak voor, dan het scherm met die afspraak; is de dienst geen tegel of het nummer ongeldig, dan gewoon de tegels. Daarna toont de adresbalk weer de gewone startpagina. De link bevat geen code of token en geeft geen extra rechten. De beheerder vindt hem in het paneel van de dienst (9.1); een campagne gebruikt hem in de mail (8.5).
- Knop **Terug** naar de tegels.

### 4.3 De tijden
- Titel "[dienst] – [dag uitgeschreven]", met daaronder "Beschikbare tijden:".
- Alleen de tijden die nog vrij zijn, als even brede knoppen in een raster dat de schermbreedte volgt (op een telefoon twee per rij, op een pc vier), onder de koppen **Ochtend** (een tijd die vóór 12:00 begint) en **Middag**. Een kop staat er alleen als er tijden onder staan. De volgorde, ook met het toetsenbord, is van vroeg naar laat.
- Alle diensten beginnen op dezelfde stap (standaard elk kwartier, 5.2).
- Is er op die dag geen tijd meer: "Er zijn op deze dag geen tijden meer beschikbaar."
- Knop **Terug** naar de kalender.

### 4.4 De samenvatting
> **Controleer je reservering**
> Je hebt gekozen voor **[dienst]** op **[dag uitgeschreven]** om **[10:00 – 10:25]**.
> Het gaat om: W21001 (aangeschaft op [datum]). *(alleen met het TOPdesk-filter)*
> [de instructies van de dienst]
> Klopt dit en wil je de reservering boeken?

Knoppen: **Ja, boeken**, **Nee, terug** (naar de tijden) en **Opnieuw beginnen** (naar de tegels).

- Op dit moment houdt de app de tijd voor de gebruiker vast (standaard 10 minuten, 5.5). Daaronder staat hoe lang nog: "Deze tijd wordt nog 9 minuten en 42 seconden voor je vastgehouden.", aftellend op de klok van de server. Een schermlezer hoort alleen bij één minuut over "Nog 1 minuut om te boeken." en bij het verlopen de melding.
- Is de tijd om, dan staat bovenaan "Je tijd is verlopen. Kies opnieuw.", is **Ja, boeken** uitgeschakeld en vervangt **Opnieuw een tijd kiezen** de knop **Nee, terug**. Het aftellen is alleen informatie: de server beslist.
- Een gebruiker houdt één tijd tegelijk vast. Kiest hij in een ander tabblad een tijd, dan vervalt de eerste.

### 4.5 De bevestiging
- "Je afspraak is geboekt." met dienst, dag uitgeschreven, tijd en instructies. Met middelen ook "Neem mee: Laptop W22001 en Smartphone G21001." (6.3).
- Volgt er een agenda-uitnodiging: "Je ontvangt binnen enkele minuten een uitnodiging voor deze afspraak in je agenda." Anders (de agendakoppeling staat uit, of er is geen bruikbaar e-mailadres): "Er wordt geen agenda-uitnodiging verstuurd. Noteer de afspraak zelf."
- Knop **Sluiten** terug naar de tegels.
- Bij het boeken legt de app de naam en organisatie van dat moment bij de afspraak vast, zodat rapporten ook later kloppen; bij verzetten krijgt de nieuwe afspraak de gegevens van dat moment.

### 4.6 Wijzigen en annuleren
- De gebruiker wijzigt of annuleert via het blok **Je afspraken**, via de tegel van de dienst, of via de link in de uitnodiging. Die link opent gewoon de app, achter SSO, zonder code of token; omdat er per dienst hooguit één actieve afspraak is, staat daar meteen de goede.
- **Wijzigen** doorloopt de kalender, de tijden en de samenvatting. De oude tijd komt pas vrij als de nieuwe is geboekt. In de agenda wordt dezelfde afspraak bijgewerkt (10.2).
- **Annuleren** vraagt bevestiging in een dialoog: *Afspraak annuleren*, "Weet je zeker dat je deze afspraak wilt annuleren?", met **Ja, annuleren** en **Nee, terug**. De afspraak verdwijnt uit de agenda en de tijd komt vrij.
- **De wijzigtermijn.** Wijzigen en annuleren kan tot een aantal uur vóór het begin (standaard 24, per dienst instelbaar). Daarna: "Wijzigen of annuleren kan niet meer: dat kan tot [termijn] voor de afspraak. Neem contact op met de Servicedesk." De termijn staat in hele dagen als dat kan ("1 dag", "14 dagen"), anders in uren.
- **Een dienst die niet meer te boeken is** (niet actief, of vandaag buiten *Zichtbaar van* en *Zichtbaar tot*): verzetten volgt dezelfde regel als een nieuwe boeking, dus de gebruiker kan alleen annuleren, met "Een andere tijd kiezen kan niet meer voor deze dienst. Neem daarvoor contact op met de Servicedesk." De bevestiging waarschuwt dat hij daarna voor deze dienst geen nieuwe afspraak kan maken.
- Zonder toegang tot de dienst (6.1) kan de gebruiker alleen annuleren.
- Alleen de eigenaar kan een afspraak wijzigen of annuleren.

---

## 5. Beschikbaarheid

De app berekent zelf welke tijden er zijn, uit de regels die de beheerder instelt (9.2). De eigen database telt de bezetting; de Exchange-agenda is alleen uitvoer.

### 5.1 Werkdagen, openingstijden, pauzes en gesloten dagen
- Werkdagen zijn maandag tot en met vrijdag.
- Eén openingstijd voor alle werkdagen (standaard 09:00 tot 16:30), met nul of meer pauzes.
- **Gesloten dagen**, en een afwijkend aantal plekken per datum, weekdag of dagdeel (0 = dicht, 5.3).
- De regels gelden voor alle diensten samen; per dienst bestaan er geen eigen openingstijden.

### 5.2 Begintijden
- Alle diensten beginnen op dezelfde **stap**: *Stap voor begintijden* is 5, 10, 15, 20 of 30 minuten (standaard 15), gerekend vanaf de openingstijd. Bij 09:00 en stap 15 dus 09:00, 09:15, 09:30. Alleen delers van 60, zodat elk uur op dezelfde minuten begint.
- Na een pauze begint de stap niet opnieuw: met een pauze tot 13:10 en stap 15 is de eerste tijd 13:15.
- Een begintijd telt als de afspraak zelf, van begin tot einde, binnen de openingstijden valt en geen pauze raakt.
- Alleen het begin ligt op de stap. De afspraak duurt precies de duur van de dienst (standaard 25 minuten); de marge telt alleen in de bezetting.
- Een bestaande afspraak op een tijd die niet (meer) op de stap ligt, blijft gewoon geldig.

### 5.3 Plekken en capaciteit
- Alle diensten delen dezelfde plekken: een laptop en een telefoon tellen mee voor dezelfde bezetting.
- Een tijd past als op het **drukste moment** van de afspraak plus de marge erna het aantal afspraken en vastgehouden tijden dat dan tegelijk loopt (elk met zijn marge), plus de nieuwe, niet meer is dan het aantal plekken op dat moment. Het telt dus niet hoeveel afspraken de tijd raakt: een laptop van 40 minuten past naast twee telefoons van 20 minuten na elkaar, zolang er op geen enkel moment meer mensen aan tafel zitten dan er plekken zijn.
- Een **afwijkend aantal plekken** geldt voor elk moment van de afspraak zelf. De marge erna telt mee als bezet voor anderen, maar wordt gemeten tegen de plekken van het laatste moment van de afspraak; een afspraak die precies eindigt waar een dagdeel met 0 plekken begint, kan dus.
- Wordt het aantal plekken verlaagd, dan blijven bestaande afspraken staan; nieuwe boekingen op een overboekt moment worden geweigerd tot de bezetting eronder zit (9.2).
- Is een tijd net door een ander geboekt: "Deze tijd is zojuist door iemand anders gekozen. Kies een andere tijd." en terug naar de tijden. Boeken gebeurt in één stap die de bezetting opnieuw controleert, zodat er nooit dubbel wordt geboekt.

### 5.4 Boekingsvenster en voorbereidingstijd
- Het **boekingsvenster** loopt van vandaag plus *Minimaal dagen vooruit* (standaard 1, 0 tot 14) tot vandaag plus *Maximaal weken vooruit* keer 7 dagen (standaard 9 weken, 1 tot 26), beide dagen meegeteld.
- **Begonnen tijden** worden nooit aangeboden en kunnen niet worden vastgehouden of geboekt; een dag zonder nog te boeken tijd telt als niet beschikbaar. Dat is vooral van belang met *Minimaal dagen vooruit* op 0.
- **Minimale voorbereidingstijd** (standaard 0, 0 tot 240 minuten): binnen zoveel minuten vóór het begin kan een tijd niet meer worden gekozen. Hij geldt voor een nieuwe boeking en voor de nieuwe tijd bij verzetten, niet voor annuleren of voor een bestaande afspraak. Een tijd die al wordt vastgehouden, blijft geldig tot de vasthoudtijd om is; alleen een tijd die intussen is begonnen, kan niet meer worden geboekt. Melding: "Deze tijd is al begonnen of begint te snel om nog te boeken. Kies een andere tijd."

### 5.5 Eén afspraak per dienst en verstreken afspraken
- **Vasthouden:** bij de samenvatting houdt de app de tijd standaard 10 minuten vast (instelbaar, 1 tot 60).
- Een gebruiker heeft per dienst hooguit **één actieve afspraak**: *Geboekt* en nog niet afgelopen. Een afspraak die nog bezig is, telt mee; een afspraak die voorbij is niet. Wie een dienst eerder gebruikte, kan hem dus later opnieuw boeken.
- **Verstreken zonder registratie.** Boekt een gebruiker opnieuw voor een dienst terwijl een eerdere afspraak voor die dienst voorbij is en nog op *Geboekt* staat, dan krijgt die oude afspraak de status *Niet geregistreerd*, met een regel in de auditlog. Niet *Niet verschenen*: dat is niet vastgesteld. Zolang de gebruiker niet opnieuw boekt, kan de balie de oude afspraak gewoon afvinken (8.1).
- Een gebruiker kan na een gemiste afspraak altijd opnieuw boeken; er zijn geen sancties.

---

## 6. Wie welke dienst ziet

Drie dingen bepalen of een gebruiker een dienst ziet en kan boeken: de **toegangsregels** van de dienst, **persoonlijke uitzonderingen**, en het **TOPdesk-filter**. Toegang is een harde grens: zonder toegang kan niemand de dienst boeken, ook niet via een directe aanvraag aan de server. Het TOPdesk-filter gaat alleen over relevantie: het bepaalt welke tegels iemand ziet, niet wat hij mag.

### 6.1 Toegangsregels
- **Regels.** Per dienst een lijst **toelatingsregels** en een lijst **uitsluitregels**. Een regel is één of meer **voorwaarden** die allemaal moeten kloppen. Een voorwaarde is een kenmerk (**organisatie** of **afdeling**, uit de aanmelding), een vergelijking en een waarde of een lijst van waarden.
- **Vergelijkingen:** *is*, *is niet*, *is een van*, *is geen van*, *begint met* en *begint niet met*. Hoofdletters en spaties aan het begin en eind tellen niet. *Begint met* werkt op de grens van het scheidingsteken van afdelingen (standaard `/`, 11.1): AB raakt AB en AB/CD, niet ABX.
- **Uitkomst.** Toegang heeft wie door minstens één toelatingsregel wordt geraakt (zonder toelatingsregels: iedereen) en door geen enkele uitsluitregel. Een uitsluitregel wint altijd. Zonder regels heeft iedereen toegang.
- **Ontbrekende gegevens.** Mist een gebruiker een kenmerk dat de uitkomst bepaalt, dan geen toegang, met "Je gegevens zijn niet compleet; neem contact op met de Servicedesk." (liever weigeren dan per ongeluk toelaten). Een regel waarvan één voorwaarde zeker niet klopt, telt als niet geraakt, ook als een ander kenmerk ontbreekt. De auditlog noemt alleen de dienst en het ontbrekende kenmerk, hooguit één keer per uur per gebruiker en dienst.
- **Zonder toegang: verbergen of tonen** (per dienst, standaard verbergen). Bij tonen staat de tegel uitgeschakeld met "Geen toegang tot deze dienst."
- **Waar het geldt:** de tegels, de kalender, de tijden, het vasthouden, het boeken en het verzetten. Annuleren kan altijd (binnen de wijzigtermijn).
- **Bestaande afspraken** blijven bij elke wijziging van de regels staan en zichtbaar.
- **Grenzen:** hooguit 20 regels per dienst, 10 voorwaarden per regel, 20 waarden per voorwaarde en 200 tekens per waarde.
- Het instellen staat in 9.1 (tabblad Toegang).

### 6.2 Persoonlijke uitzonderingen en de impactmelding
- **Wat:** per dienst een uitzondering voor één persoon, **altijd toelaten** of **altijd weigeren**. Een uitzondering gaat vóór alle regels en geldt ook als de organisatie of afdeling van die persoon ontbreekt. Eén uitzondering per persoon per dienst, hooguit 200 per dienst.
- **Persoon kiezen:** een bekende gebruiker opzoeken op naam of e-mailadres (vanaf 2 tekens; de lijst toont naam, e-mailadres en organisatie), of het e-mailadres typen van iemand die zich nog niet heeft aangemeld. Hoort een getypt adres bij precies één bekende gebruiker, dan wordt de uitzondering meteen aan die gebruiker gekoppeld.
- **Koppelen bij aanmelden:** een uitzondering op alleen een e-mailadres wordt bij de eerstvolgende aanmelding van die persoon gekoppeld, alleen als het e-mailadres uit de aanmelding gelijk is (hoofdletters tellen niet). Een adres dat iemand zelf invult, telt nooit. Tot dan toont de lijst "nog niet gekoppeld".
- **Opmerking en einddatum:** een opmerking (waarom) is verplicht, hooguit 200 tekens. Een einddatum is optioneel; de uitzondering geldt tot en met die dag en heet daarna "verlopen". De lijst toont wie de uitzondering maakte en wanneer.
- **Opslaan:** elke uitzondering wordt meteen opgeslagen, met haar eigen knop, los van **Opslaan** van de dienst. Bij een nieuwe dienst pas nadat de dienst is opgeslagen.
- Een kopie van de dienst neemt de uitzonderingen **niet** mee.
- **Zonder regels** voegt "altijd toelaten" niets toe; het blok zegt dan "Deze dienst heeft geen regels; iedereen heeft al toegang."
- **De impactmelding.** Wijzigt de beheerder de toegang van een dienst (de regels, of een uitzondering), dan berekent de app vóór het opslaan hoeveel **toekomstige afspraken** horen bij gebruikers die nu wel en daarna geen toegang hebben. Is dat meer dan 0, dan vraagt een dialoog: "N toekomstige afspraken horen bij gebruikers die na deze wijziging geen toegang meer hebben.", met een uitklapbare lijst (datum, tijd, naam; hooguit 20, daarna "en N meer"), **Niet opslaan** als opvallende knop en **Toch opslaan**. Het is alleen informatie: er wordt niets geannuleerd. Afspraken van testgebruikers (alleen in een ontwikkelomgeving) worden apart genoemd: "N afspraken konden niet worden beoordeeld".
- **Auditlog:** toevoegen, wijzigen, verwijderen, verlopen en koppelen, met de dienst, de soort, de einddatum en de persoon als gebruikersnaam (anders het e-mailadres). Nooit de opmerking.

### 6.3 Het TOPdesk-filter
Staat het filter aan, dan ziet een gebruiker alleen de diensten die passen bij zijn apparaten in TOPdesk. De instellingen staan in 10.3.

- **De persoon** wordt in TOPdesk gevonden via de gebruikersnaam (het TOPdesk-veld *Inlognaam netwerk*), niet gearchiveerd. Een gebruikersnaam met andere tekens dan letters, cijfers, punt, - en _, of meer dan één persoon, telt als onbekend.
- **De middelen** van die persoon tellen alleen als ze van een Soort van een dienst zijn en niet gearchiveerd. Van elke Soort telt het **oudste** middel.
- **De datum** is de aanschafdatum, omgerekend naar de tijdzone van de app. Zonder aanschafdatum, en met *Jaar uit de Middel-ID als terugval* aan (standaard), telt 31 december van het jaar in de Middel-ID (`G22759` is 2022); de beginletter telt niet, want W kan een laptop of een tablet zijn. Zonder beide telt het middel niet.
- **Een dienst past** als elke Soort van de dienst een middel heeft tussen *Aangeschaft vanaf* (leeg = geen ondergrens) en *Aangeschaft tot en met*, beide dagen meegeteld. Een dienst met twee of meer Soorten is een **gecombineerde dienst**: die past alleen als elke Soort past. Een dienst zonder Soorten is altijd zichtbaar.
- **De meest specifieke dienst wint.** Past een gecombineerde dienst, dan vallen de losse diensten weg waarvan alle Soorten in die combinatie zitten, tenzij bij de losse dienst **Ook tonen als een gecombineerde dienst past** aan staat. Heeft de gebruiker een lopende afspraak voor zo'n losse dienst, dan verschijnt de gecombineerde tegel niet.
- **Altijd toelaten gaat voor:** een persoonlijke uitzondering "altijd toelaten" houdt de tegel, ook tegen een combinatie. De toegangsregels gelden daarnaast zoals altijd.
- **Bestaande afspraken** blijven altijd staan, en de tegel van een dienst met een lopende afspraak blijft, zodat verzetten en annuleren kunnen. Het filter geldt alleen voor de tegels; de kalender, de tijden, het vasthouden en het boeken veranderen niet.
- **Op de samenvatting** staan de Middel-ID's met hun aanschafdatum (4.4).
- **Bij de afspraak bewaard:** bij het boeken bewaart de app de middelen waarvoor de dienst paste als Soort en Middel-ID, zonder aanschafdatum of andere velden. Bij verzetten neemt de nieuwe afspraak ze over. Ze staan op de bevestiging, in de afspraak en de herinnering (invulplaats {middelen}, 10.2) en bij de balie (8.1). De zin is een opsomming na "Neem mee:", zodat hij met elke naam van een Soort leest. Een dienst die via *Mijn apparaat staat er niet bij* is gekozen en niet past, krijgt geen middelen.
- **Snelheid en storing:** de app zoekt bij het aanmelden op, op de achtergrond; de pagina wacht hooguit ongeveer 5 seconden. De uitkomst blijft ongeveer 10 minuten in het geheugen. Geeft TOPdesk geen antwoord, of kent TOPdesk de persoon niet, dan ziet de gebruiker **alle** tegels, zonder foutmelding. Een storing is te zien op de pagina TOPdesk (10.3), in het Windows-logboek en, als dat is ingesteld, per e-mail (10.2).

---

## 7. Het beheerportaal: indeling en werkwijze

- **Menu links** in vier groepen:

  | Groep | Pagina's |
  |---|---|
  | *Dagelijks werk* | Afspraken, Rapporten, Overzicht en export, Campagnes |
  | *Inrichting* | Diensten, Regels en capaciteit, Startpagina |
  | *Koppelingen* | SSO, Agenda en e-mail, TOPdesk |
  | *Beheer* | Gebruikers, Instellingen, Auditlog, Gegevensoverzicht |

  Een baliemedewerker ziet alleen *Afspraken* en *Rapporten*. De server bepaalt de rechten; het menu volgt die alleen. De gekozen pagina heeft een achtergrond, vette tekst en een balk links. Het menu blijft staan bij scrollen (vanaf een scherm van 900 pixels breed); een menu dat hoger is dan het scherm, scrolt zelf. Op een smal scherm staat het achter de knop **Menu**; Escape sluit het.
- **Kopbalk:** de naam van de organisatie, de naam van wie is aangemeld, **Uitloggen**, en bij een lokaal account **Wachtwoord wijzigen** (11.3).
- **Tabbladen** binnen een pagina:

  | Pagina | Tabbladen |
  |---|---|
  | Startpagina | Mededeling, Teksten, Vorige versies |
  | SSO | Verbinding, Claims, Sessies en aanmelden |
  | Agenda en e-mail | Overzicht, Verbinding, Afspraaktekst, Herinneringen, Opnieuw uitnodigen, Annuleren door de balie, Dagrapport, Meldingen |
  | TOPdesk | Verbinding, Filter |
  | Gebruikers | Gebruikers, Toegang |
  | Instellingen | Algemeen, Logo, Back-up, Bewaartermijn |
  | Een dienst (paneel) | Algemeen, Toegang, Afspraaktekst, Middelen |
  | Een campagne | Instellingen, Teksten, Verzending, Deelnemers, Voorbeeld |

  Met de pijltjestoetsen kies je een ander tabblad. Een pagina die via het menu wordt geopend, begint op het eerste tabblad; invoer op een ander tabblad blijft staan zolang je op de pagina blijft.
- **Eén Opslaan per tabblad:** elk tabblad met instellingen heeft een eigen **Opslaan** voor alleen de velden van dat tabblad. Een dienst is de uitzondering: één **Opslaan** voor de hele dienst.
- **Waarschuwingen boven de tabbladen**, op elk tabblad zichtbaar: bijvoorbeeld geen IP-beperking en de back-up (Instellingen), een gepauzeerde agendakoppeling of een ontbrekend Send As (Agenda en e-mail).
- **Werkbalk** boven een lijst, met platte knoppen voor de hele pagina: *Afspraken* (Vandaag, Morgen, Volgende werkdag, PDF maken, Alles verschenen, Alle afspraken van deze dag annuleren), *Diensten* (Nieuwe dienst), *Campagnes* (Nieuwe campagne), *Overzicht en export* en *Auditlog* (Exporteren naar Excel, Exporteren naar CSV) en *Gegevensoverzicht* (Afdrukken). Knoppen die bij één regel horen (Kopiëren, de pijlen voor de volgorde, Terugzetten, Verwijderen, Opnieuw proberen) staan in die regel.
- **Detailpaneel** bij *Diensten* en *Gebruikers*: een klik op de naam opent rechts een paneel, naast de lijst vanaf een scherm van 1200 pixels breed, anders in plaats van de lijst (met **Terug naar de lijst**). Met het paneel open is de lijst compact (bij Diensten: icoon, dienst, status en afspraken; bij Gebruikers: naam, gebruikersnaam, rol en status). De focus gaat naar de kop van het paneel en bij sluiten terug naar de naam. Escape sluit het paneel alleen als er niets is gewijzigd.
- **Vinkjes in kolommen:** lijsten met vinkjes voor diensten en statussen staan in kolommen van gelijke breedte; op een smal scherm elk vinkje op een eigen regel.
- **De melding bij de knop:** na een klik staat de melding direct onder de rij met die knop. Een weigering is rood en krijgt de focus, zodat een schermlezer hem meteen voorleest; een geslaagde actie geeft een melding die blijft staan tot de volgende actie. Verdwijnt de knop met zijn antwoord (bijvoorbeeld het paneel na Opslaan), dan staat de melding onder de werkbalk of bovenaan. Velden die het scherm zelf controleert, worden bij een fout gemarkeerd. Meldingen verwijzen naar de handleidingen voor beheerders, met de naam van het kopje.
- **Vragen in een dialoog:** elke vraag vóór een actie (blokkeren, verwijderen, opslaan met een waarschuwing, annuleren) staat in een dialoog in de stijl van de app, met een titel en knoppen met een werkwoord. De focus staat eerst op de veilige knop, Escape is de veilige keuze, Tab blijft binnen de dialoog en de rest van de pagina is zolang niet te bedienen. Bij een waarschuwing tijdens het opslaan is **Niet opslaan** de opvallende knop.
- **Tijdvelden** staan altijd in 24 uur (twee keuzelijsten voor uur en minuut), ongeacht de taal van de browser.
- **Lokale tijd:** tijdstippen in het beheer staan in de tijdzone van de organisatie (11.2), niet in UTC.

---

## 8. Dagelijks werk

### 8.1 Afspraken
De pagina voor baliemedewerkers en beheerders.

- **Een dag kiezen:** standaard vandaag, met de knoppen *Vandaag*, *Morgen* en *Volgende werkdag* (de eerste werkdag na vandaag die geen gesloten dag is), of een datum. Elke dag mag, ook in het verleden. Een filter op een of meer diensten (standaard alle).
- **De lijst** op tijd: tijd, naam, organisatie, dienst en status, bij elke weergave vers uit de database. Heeft een afspraak middelen uit TOPdesk, dan is er een kolom **Middelen**. Een afspraak die nog niet in de balie-agenda staat, krijgt de markering "nog niet in de agenda" of "niet in de agenda: versturen mislukt". Een lange naam breekt binnen zijn cel af.
- **Hooguit een jaar terug.** Het dagoverzicht en de PDF tonen hooguit een jaar terug, ongeacht de bewaartermijn. Vanaf ongeveer een maand vóór die grens staat er: "Het dagoverzicht en de PDF tonen hooguit een jaar terug; oudere afspraken staan op de tab Overzicht en export."
- **Een waarschuwing** bovenaan als er afspraken van eerdere dagen (binnen dat jaar) zonder registratie zijn (*Geboekt* of *Niet geregistreerd*), met het totaal en een knop per dag.

**Aanwezigheid**
- Per afspraak de knoppen **Verschenen** en **Niet verschenen**, vanaf het begin van de afspraak (nooit een afspraak die nog niet is begonnen; daar staat "Vanaf het begin van de afspraak"). Een fout klik is te herstellen: bij *Verschenen* staan **Niet verschenen** en **Terugzetten**, bij *Niet verschenen* **Verschenen** en **Terugzetten**. Terugzetten maakt de afspraak weer *Geboekt*, of *Niet geregistreerd* als de gebruiker voor die dienst al een nieuwe afspraak heeft. Een afspraak die *Niet geregistreerd* is, kan alsnog op *Verschenen* of *Niet verschenen*. Een geannuleerde of geanonimiseerde afspraak verandert niet.
- **Alles verschenen** in de werkbalk zet alle getoonde afspraken die zijn begonnen en nog op *Geboekt* staan, op *Verschenen*, na een bevestiging met het aantal. Een vastgelegde status wordt nooit overschreven.
- Niet verschijnen heeft geen gevolgen: de gebruiker kan altijd opnieuw boeken. De balie kan de toegangsregels niet opzijzetten; wie toch toegang moet krijgen, krijgt een persoonlijke uitzondering (6.2).
- Elke wijziging staat in de auditlog met de afspraak, de oude en nieuwe status en wie het deed.

**Opnieuw uitnodigen**
- Na **Niet verschenen** vraagt de dialoog "Opnieuw uitnodigen?". Bij ja krijgt de gebruiker een e-mail vanuit de balie-postbus met een link om een nieuwe afspraak te maken (in de standaardtekst *Nieuwe afspraak maken*). De mail noemt alleen de dienst en de datum van de gemiste afspraak.
- Hooguit één uitnodiging per afspraak. De rij toont "Uitnodiging wacht op versturen", "Uitgenodigd op [dag uitgeschreven] om [tijd]", of de reden als het niet lukte, met **Opnieuw proberen**. Later kan het ook vanuit de rij met **Opnieuw uitnodigen**.
- Werkt als de EWS-URL, de balie-postbus en het webadres van de app zijn ingevuld, ook als de agendakoppeling uit staat; anders zegt het scherm waarom de vraag niet komt. De tekst staat op Agenda en e-mail (10.2).

**Annuleren door de balie**
- Per afspraak de knop **Annuleren**, en in de werkbalk **Alle afspraken van deze dag annuleren** (bijvoorbeeld voor een dag die de balie sluit). Alleen een afspraak met de status *Geboekt* die nog niet is begonnen. De wijzigtermijn van de dienst geldt voor de balie niet.
- Altijd eerst een dialoog (*Afspraak annuleren* of *Alle afspraken van [dag] annuleren*) met wie, welke dienst, welke dag en tijd (bij de hele dag de lijst en het aantal), wat de gebruiker krijgt, en een verplicht veld **Reden** (platte tekst, hooguit 200 tekens; "Geen namen of persoonsgegevens"). Gaat er geen e-mail, dan zegt het veld dat de reden alleen voor de balie zichtbaar is. Op een gesloten dag staat er al "De balie is op deze dag gesloten." in. Bij de hele dag één reden voor alle getoonde afspraken (met het filter op diensten). De knoppen: **Afspraak annuleren** of **[n] afspraken annuleren**, en **Niet annuleren** (veilig, ook Escape).
- De gebruiker krijgt de afzegging in de agenda (als de agendakoppeling aan staat) en een **e-mail** met de reden en een link om een nieuwe afspraak te maken (10.2). De annulering gaat altijd door, ook als de mail niet kan.
- De afspraak verdwijnt uit de lijst en uit de PDF. Onder de lijst staat het blok **Geannuleerd door de balie** met per afspraak van die dag de tijd, naam, organisatie, dienst, reden en de stand van de e-mail (wacht, verstuurd, mislukt met **Opnieuw proberen**, of geen e-mail met de reden).
- De auditlog noemt alleen de afspraken, wie het deed en wat er met de e-mail gebeurt; nooit de reden of namen.

**Nu mailen** (in een uitklapblok onder de dagkeuze) stuurt de PDF van de gekozen dag naar één adres binnen de toegestane ontvangstdomeinen (10.2, Dagrapport).

### 8.2 De PDF *Afspraken per dag*
- Knop **PDF maken**: bij elke klik opnieuw gemaakt uit de actuele afspraken van de gekozen dag en diensten. Hooguit 1000 afspraken per rapport; anders een melding om minder diensten te kiezen. De bestandsnaam bevat alleen de datum (`afspraken-[jjjj-mm-dd].pdf`). De PDF wordt niet op de server bewaard; elke aanvraag staat in de auditlog.
- **Opmaak:** A4 liggend. Op elke pagina een kop met de datum uitgeschreven, het tijdstip van afdrukken, de gekozen diensten, het logo als dat is ingesteld, en onderaan "Pagina 1 van 2". Goed leesbaar in zwart-wit.
- **Deel 1, per dienst:** een kopje met de dienst en het aantal afspraken, en een tabel van vroeg naar laat met *Tijd*, *Naam*, *Organisatie*, eventueel *Middelen*, *Status* en *Aanwezig*. *Aanwezig* is altijd een leeg vakje om met de hand af te vinken; het vastgelegde resultaat staat in *Status*. Diensten zonder afspraken staan erin met "Geen afspraken". Geannuleerde afspraken staan er niet in; een afspraak die nog niet in de agenda staat wel, met de markering.
- **Deel 2, het dagraster:** de tijden als rijen en de diensten als kolommen, met de namen in de cellen. In elke volgende rij waarin een afspraak nog loopt, staat een vervolgregel: een pijl (↓) met de naam, cursief en grijs op een lichte achtergrond, zodat ook in zwart-wit te zien is dat de plek bezet is. Pauzes en gesloten dagdelen zijn grijs met "Pauze" of "Gesloten". Een totaalrij geeft het aantal afspraken per dienst; de kolom **Bezet** toont per tijd hoeveel plekken bezet zijn van hoeveel ("3 van 5"), voor alle diensten samen, ook bij een filter. Bij meer dan zes diensten gaan de overige kolommen naar een volgende pagina, met de tijdkolom en de kopregel herhaald.
- **Lange namen** lopen nooit over de rand van de cel: een woord dat te breed is, breekt af, bij voorkeur na een koppelteken. Een vervolgregel staat op één regel en wordt zo nodig ingekort met "…".
- **Een lege of gesloten dag:** "Er zijn geen afspraken op deze dag." of "De balie is gesloten: [reden]." (zonder reden: "De balie is gesloten.").
- Per gebruiker staan alleen **naam en organisatie** op een rapport, nooit een e-mailadres of telefoonnummer. De naam staat zoals de aanbieder hem gaf.

### 8.3 Rapporten
De pagina voor baliemedewerkers en beheerders. Elk rapport is een PDF met de opmaak van *Afspraken per dag*, bij elke klik vers gemaakt met **PDF maken**, niet op de server bewaard, met een regel in de auditlog (wie, welk rapport, welke periode en het aantal regels; nooit namen). De bestandsnaam bevat alleen de datum of periode. Een periode zonder afspraken geeft een gewone zin, geen lege pagina.

- **Een periode kiezen.** Bij het weekoverzicht een **weekkiezer** met *Vorige week*, *Deze week* en *Volgende week* en de gekozen week uitgeschreven ("Week [nummer]: maandag [datum] t/m vrijdag [datum]", weeknummer volgens ISO 8601; een schermlezer hoort de nieuwe week). Bij *Bezetting en voortgang* en *Niet verschenen* de velden *Van* en *Tot en met*, met een regel met de gekozen periode; ligt *Tot en met* vóór *Van*, dan zegt die regel dat en gaat er niets naar de server.
- **Weekoverzicht:** maandag tot en met vrijdag van een week (standaard de huidige). Per dag het aantal afspraken per dienst, het totaal en de **bezetting in procenten**: de bezette plekken tegenover alle plekken van die dag, per vijf minuten binnen de openingstijden en zonder pauzes. Een dag met een afwijkend aantal plekken noemt dat onder de dag, met het dagdeel en de reden. Een gesloten dag staat als gesloten, zonder percentage. Een week zonder afspraken geeft alleen "Er zijn geen afspraken in deze week."
- **Bezetting en voortgang:** voor een periode (standaard van de eerste tot en met de laatste afspraak, zodat ook de toekomst meetelt) per dienst *gereserveerd*, *voorbij, nog niet geregistreerd*, *verschenen*, *niet verschenen*, *niet geregistreerd*, *geannuleerd door de gebruiker*, *geannuleerd door de balie* en *verzet*, met een totaalrij. Een verzetting telt niet als annulering.
- **Niet verschenen:** de afspraken met de status *Niet verschenen* in een periode (standaard de laatste 30 dagen): datum, tijd, dienst, naam, organisatie, hoe vaak die persoon in totaal niet verscheen, of er een uitnodiging is verstuurd en of hij sindsdien een nieuwe afspraak voor die dienst heeft. Alleen om opnieuw uit te nodigen; geen gevolgen.
- **Conflicten:** geboekte afspraken die nog moeten komen en niet meer passen bij de regels: op een dag die inmiddels gesloten is, in een pauze, buiten de openingstijden, of op een moment met meer afspraken dan plekken. Een begintijd die niet op de stap ligt, is geen conflict.
- **Grenzen:** de lijsten (*Niet verschenen* en *Conflicten*) hooguit 1000 regels, met de hulptekst "Een rapport bevat ten hoogste 1000 regels."; tellingen hooguit 50.000 afspraken. Wordt een grens echt bereikt, dan noemt een melding het echte aantal en de grens.

### 8.4 Overzicht en export
Alleen voor beheerders. Baliemedewerkers hebben het dagoverzicht; een overzicht over alle dagen met zoeken op naam is een ruimere inzage.

- Alle afspraken over één dag, een periode (van en tot en met) of alles, op datum en tijd, 50 per pagina, met het totaal bovenaan. Standaard vandaag tot over 9 weken.
- **Filters:** een of meer diensten (ook niet-actieve), een of meer statussen, en een zoekterm op naam, e-mailadres of gebruikersnaam (bevat; hoofdletters tellen niet, ook niet bij letters met een accent).
- **Kolommen:** datum, tijd, dienst, gebruikersnaam, naam, e-mailadres, organisatie, status, **Geannuleerd door** (bij een geannuleerde afspraak *Gebruiker*, *Balie* of *Verzet*; blijft ook na het anonimiseren) en **Keer niet verschenen** (het aantal afspraken van die persoon met de status *Niet verschenen*; alleen ter informatie). De gebruikersnaam staat er alleen als de claim daarvoor is ingesteld (10.1); het e-mailadres is het laatst bekende. Een geanonimiseerde afspraak staat er als "(geanonimiseerd)", zonder naam, adres en code.
- **Exporteren naar Excel** en **Exporteren naar CSV**: dezelfde selectie (alle pagina's) met dezelfde kolommen, bijvoorbeeld om in Excel met X.ZOEKEN te vergelijken met een lijst uit TOPdesk op gebruikersnaam of e-mailadres. Hooguit 50.000 rijen. Een waarde die met =, +, - of @ begint, blijft tekst (bescherming tegen formules). In Excel zijn datum en tijd echte waarden en zijn de kolommen even breed als de inhoud (8 tot 60 tekens). Het bestand bevat persoonsgegevens; de app bewaart het niet, en elke export staat in de auditlog (de periode, de diensten en statussen, of er een zoekterm was, het aantal rijen en het formaat; nooit de zoekterm).
- Het overzicht is alleen lezen; aanwezigheid en annuleren gebeuren op *Afspraken* (8.1).

### 8.5 Campagnes
Met een campagne nodigt de beheerder iedereen uit die volgens TOPdesk een middel heeft dat bij een dienst past, met een persoonlijke mail en de directe link naar de kalender (4.2). Herinneringen gaan alleen naar wie nog geen afspraak heeft, en de mails worden gespreid over verzenddagen. Alleen beheerders.

**De lijst en de instellingen**
- Een lijst met **Nieuwe campagne**. Bovenaan de campagnes die lopen, gepauzeerd zijn of nog een concept zijn; de beëindigde in een eigen blok *Beëindigd (n)*, standaard dicht.
- Tabblad **Instellingen**: naam, de diensten (alleen actieve diensten met Soorten), startdatum, uiterste datum, *Maximaal aantal mails per verzenddag* (1 tot en met 2000, standaard 100; uitnodigingen en herinneringen samen), verzenddagen (standaard dinsdag tot en met donderdag), het verzendvenster (standaard 09:00 tot 11:00, minstens 30 minuten), *Dagen tussen herinneringen* (1 tot en met 30, standaard 7; onder 3 een bevestiging) en *Maximaal aantal herinneringen* (0 tot en met 10, standaard 2).
- Een dienst zit in hooguit één lopende campagne. Tijdens een lopende campagne liggen de diensten en de startdatum vast; de rest geldt meteen voor de volgende mail. Een beëindigde campagne verandert niet meer.
- Een concept kan worden verwijderd. Een beëindigde campagne ook, na het typen van de naam, met haar deelnemers en mails; de afspraken blijven. Heeft de campagne vandaag nog gemaild, dan waarschuwt de dialoog dat de app daarna niet meer weet wie vandaag al een mail kreeg. Een mail die op dat moment wordt verstuurd, houdt het verwijderen tegen.

**Teksten** (per campagne)
- Een voorvoegsel van het onderwerp (standaard leeg), het onderwerp en de tekst van de uitnodiging en van de herinnering, met de editor en een voorbeeldweergave. Leeg is de tekst van de app.
- Invulplaatsen: {aanhef}, {naam}, {dienst}, {middelen} (de opsomming "Laptop W22007 en Smartphone G20005"), {link} (de directe link naar de kalender van de dienst) en {uiterlijk} (de uiterste datum uitgeschreven); in het onderwerp {naam}, {dienst}, {middelen} en {uiterlijk}.
- Standaardonderwerpen: "Kies een tijd voor de vervanging van: {middelen}" en "Herinnering: kies een tijd voor de vervanging van: {middelen}" (zonder middelen staat de dienst op die plek). De standaardteksten zetten de variabele stukken na een dubbele punt of als label; zonder middelen valt die zin weg. De herinnering heeft een eigen afsluitende regel.
- Is de app niet vanaf een telefoon bereikbaar, dan voegt de beheerder dat zelf toe aan de tekst.
- Geen leesbevestiging en geen pixel.

**Voorbeeld en Starten**
- **Voorbeeld:** de app leest alle personen en alle middelen van de Soorten uit TOPdesk en past per persoon dezelfde regels toe als de tegels: de meest specifieke dienst, *Ook tonen als een gecombineerde dienst past*, lopende afspraken, toegangsregels, persoonlijke uitzonderingen en de toegestane organisaties. Iemand die zich al eens aanmeldde, telt met de gegevens van de aanmelding; iemand die dat nooit deed met de velden voor organisatie en afdeling uit TOPdesk (10.3; leeg = alleen diensten zonder toegangsregels).
- Het voorbeeld toont: hoeveel personen zijn gelezen en hoeveel daarvan een middel van de Soorten hebben; de aantallen per dienst; de redenen van afvallen, waarbij elke persoon precies één keer telt (geen middel van de Soorten, een andere dienst past beter, geen middel tussen de datums, al een afspraak, geen toegang, toegang niet vast te stellen, geblokkeerd, geen bruikbaar adres of buiten de toegestane ontvangstdomeinen, geen bruikbare of geen eenduidige gebruikersnaam); als aparte informatie de middelen die alleen aan een locatie hangen of geen actieve persoon hebben; de verschillen tussen TOPdesk en de aanbieder; het aantal verzenddagen met de dag van de laatste uitnodiging (met een waarschuwing na de uiterste datum); de vooruitblik van de vrije plekken; en een lijst van alle gelezen personen met een keuze *Uitkomst* en zoeken. Bij een middel dat niet past, staat het oudste middel per Soort met het jaar. Er gaat niets uit en niets wordt bewaard; het voorbeeld blijft 10 minuten, alleen voor de beheerder die het maakte.
- **Starten** (tabblad Verzending) kan alleen na een voorbeeld; de bevestiging noemt het aantal uitgenodigden. Starten leest TOPdesk opnieuw en bewaart alleen wie wordt uitgenodigd. Voorwaarden: het TOPdesk-filter staat aan, e-mail is ingesteld (EWS-URL en balie-postbus), het webadres van de app is ingevuld en de uiterste datum ligt niet in het verleden.

**De verzending**
- Alleen op een verzenddag die een open dag van de balie is, van de startdatum tot en met de uiterste datum, binnen het venster, gelijk over het venster verdeeld, wie het langst aan de beurt is eerst. Alles gaat uiterlijk in de laatste minuut van het venster. Een mail die wachtte (na een pauze, of omdat TOPdesk geen antwoord gaf), gaat zodra het kan binnen het venster.
- **Vlak vóór elke mail** kijkt de app opnieuw in TOPdesk naar die persoon en neemt dezelfde beslissing als de tegels. Past hij niet meer, dan valt hij af met de reden; komt hij bij een andere dienst van de campagne uit, dan gaat de mail voor die dienst; heeft hij intussen een afspraak, dan telt hij als geboekt. Antwoordt TOPdesk niet, dan wacht de mail: er gaat nooit een mail uit zonder die controle. Vlak vóór het versturen kijkt de app ook of de campagne nog loopt.
- Nooit meer dan één mail per persoon per dag, ook over campagnes heen, en nooit meer dan 8000 mails van de app op één dag. *Maximaal aantal mails per minuut* (Agenda en e-mail, tabblad Verbinding) geldt voor alle losse mail van de app samen.
- **Herinneringen:** de laatste mail plus *Dagen tussen herinneringen*, tot het maximum, nooit na de uiterste datum.
- **Geboekt en geannuleerd:** een boeking voor de dienst van de deelnemer telt als *geboekt*, na de uiterste datum als *geboekt (na de uiterste datum)*. De app herkent de deelnemer aan de gebruikersnaam, anders aan het e-mailadres. Wordt de afspraak geannuleerd, dan komen er weer herinneringen zolang het maximum en de uiterste datum het toelaten.
- **Pauzeren, Hervatten en Beëindigen** (met een bevestiging bij beëindigen). Na pauzeren of beëindigen kan hooguit de mail uitgaan die op dat moment al naar Exchange ging. Zonder Send As gaat een campagne vanzelf op pauze, met een melding op de pagina en in het Windows-logboek; er gaat niets verloren. Een verzendlimiet van Exchange stopt de campagnes voor die dag; een andere blijvende fout maakt die ene deelnemer *mislukt*.
- 30 dagen na de uiterste datum gaat een campagne vanzelf op *Beëindigd*, zodat boekingen na de uiterste datum nog zichtbaar zijn.

**Tabblad Verzending**
- Het aantal per stand (wacht, uitgenodigd, geboekt, geboekt na de uiterste datum, afgevallen, mislukt), de verstuurde uitnodigingen en herinneringen (en hoeveel vandaag), de afgevallen en mislukte met de reden, en *Niet gereageerd: N*.
- De **volgende verzending** met dag, tijdstip (of *nu*) en ongeveer hoeveel mails, met dezelfde regels als het versturen; en of er mails op TOPdesk wachten.
- **Testmail versturen**: de uitnodiging of herinnering met de opgeslagen tekst en testgegevens naar een adres in de toegestane ontvangstdomeinen.
- **De vooruitblik van de vrije plekken** (bij een campagne die loopt of gepauzeerd is, en in het voorbeeld): "Tot de uiterste datum is er ongeveer plaats voor N afspraken; M uitgenodigden hebben nog geen afspraak.", met een regel *Let op* als M groter is dan N. N is een schatting: de vrije plekken van de eerste dag die nog te boeken is tot de uiterste datum (niet verder dan het boekingsvenster), met de regels van hoofdstuk 5 en min de bestaande afspraken, gedeeld door de gemiddelde duur plus marge. Andere diensten boeken dezelfde plekken, dus "ongeveer".
- **Nieuwe deelnemers zoeken**: bij een lopende of gepauzeerde campagne, vóór de uiterste datum, nooit vanzelf. Eerst een voorbeeld met wie nu een uitnodiging zou krijgen en nog geen deelnemer is; wie eerder afviel en nu weer past, telt apart en komt niet opnieuw in de campagne. Daarna **Toevoegen** met een bevestiging; de nieuwe deelnemers gaan mee in de gewone spreiding.

**Tabblad Deelnemers**
- Per persoon naam, gebruikersnaam, e-mailadres, dienst, middelen, de stand (met de reden bij afgevallen of mislukt), uitgenodigd op, de laatste mail en het aantal herinneringen; een filter op stand en zoeken, 50 per pagina. Een deelnemer die nog wachtte toen de campagne eindigde, heet *Niet uitgenodigd (campagne beëindigd)*; van een verwijderde dienst staat er "(verwijderde dienst)".
- **Niet gereageerd:** uitgenodigd zonder afspraak, en óf het maximum aantal herinneringen is verstuurd en sinds de laatste mail is één herinneringstermijn voorbij (bij een maximum van 0: één termijn na de uitnodiging), óf de uiterste datum is voorbij.
- **Exporteren naar Excel** en **CSV** van dezelfde keuze (hooguit 50.000 rijen, niet op de server bewaard, een auditregel zonder namen).

**Bewaren:** zie 12.3. De auditlog noemt alleen de naam van de campagne en aantallen, één regel per verzenddag.

Voordat een beheerder de eerste campagne start: de functionaris gegevensbescherming informeren, en de Servicedesk en het securityteam waarschuwen dat er veel mails uitgaan (handleiding functioneel beheer).

### 8.6 Noodprocedure voor de actiedag
Een afspraak met de balie, zodat er bij uitval van de app, de server of het netwerk altijd een lijst is:
- **Elke werkdag aan het einde van de dag** drukt de baliemedewerker de PDF *Afspraken per dag* van de volgende werkdag af (8.2). Die toont ook afspraken die nog niet in de agenda staan, dus de lijst is vollediger dan de agenda. Het dagrapport per e-mail kan dit ook automatisch sturen (10.2).
- **Bij uitval** werkt de balie met die afdruk: wie verschijnt, wordt op papier afgevinkt en later op *Afspraken* vastgelegd, ook voor een dag die al voorbij is.
- **Nieuwe afspraken:** de balie kan niet namens een gebruiker boeken. Ze noteert wie een afspraak wil en vraagt die gebruiker zelf te boeken zodra de app weer werkt. Beloof geen vaste tijd: die kan dan al bezet zijn.
- **Annuleren:** een afspraak die nog niet is begonnen, annuleert de balie na de storing met **Annuleren** op *Afspraken* (8.1). De gebruiker krijgt dan de mail van de balie, als die aan staat. Een andere tijd kiest de gebruiker zelf; verplaatsen door de balie kan niet.
- **Al begonnen of voorbij:** zo'n afspraak kan niet meer worden geannuleerd. Leg **Niet verschenen** vast en gebruik zo nodig **Opnieuw uitnodigen**, zodat de gebruiker een nieuwe tijd kiest.
- Een agenda-item dat iemand met de hand in de balie-agenda zet, verandert niets aan de tijden in de app; een dag of dagdeel sluit je op *Regels en capaciteit*.

---

## 9. Inrichting

### 9.1 Diensten
Alleen beheerders.

**Per dienst** (paneel met de tabbladen Algemeen, Toegang, Afspraaktekst en Middelen; één **Opslaan** voor de hele dienst)
- **Naam** (hooguit 80 tekens) en **ondertitel** (hooguit 120). Twee diensten mogen niet dezelfde naam én ondertitel hebben (hoofdletters en overtollige spaties tellen niet). Melding: "Er bestaat al een dienst met deze naam en ondertitel. Kies een andere naam of ondertitel.", of als de bestaande dienst niet actief is: "Er bestaat al een niet-actieve dienst met deze naam en ondertitel. Hernoem die dienst of zet hem terug, of kies een andere ondertitel (bijvoorbeeld het jaar) voor een nieuwe ronde." De controle geldt alleen als naam of ondertitel verandert, zodat eerder ontstane dubbelen bewerkbaar blijven. Een nieuwe ronde hoort een nieuwe ondertitel te krijgen: terugzetten zet dezelfde dienst voort, met oude en nieuwe afspraken samen.
- **Icoon** uit een vaste bibliotheek van 26 iconen in één lijnstijl (geen upload), of een **Combinatie** van twee verschillende iconen, bijvoorbeeld laptop & telefoon: klein en diagonaal, met een & in de vrije hoek. Een schermlezer noemt de combinatie "Laptop en Telefoon". Een icoon dat niet (meer) bestaat, toont het algemene icoon.
- **Omschrijving** (alleen zichtbaar voor beheerders, hooguit 1000 tekens). Ze staat nergens op de schermen van de gebruiker en niet in de afspraak of de mail.
- **Instructies**: opgemaakte tekst met de editor (9.3), op de samenvatting, de bevestiging en in de afspraak ({instructies}). Hooguit 1000 zichtbare tekens en 10.000 tekens met opmaak. Wat de gebruiker moet weten of meenemen, hoort hier.
- **Sloturatie**: de duur van een afspraak, 5 tot en met 240 minuten (standaard 25).
- **Zichtbaar van** en **Zichtbaar tot** (datums; leeg = geen grens).
- **Wijzigen/annuleren tot** een aantal uur vóór het begin (0 tot en met 336, standaard 24).
- **Herinnering** een aantal dagen vooraf (0 tot en met 14; 0 = geen; standaard 1).
- **Actief** en de volgorde van de tegels.
- **Directe link naar de kalender** (4.2) met **Link kopiëren**, gemaakt uit het webadres van de app; zonder webadres de zin dat dat eerst moet.
- **Toegang**: de toelatings- en uitsluitregels, "zonder toegang: verbergen of tonen", een **samenvatting** in gewone zinnen (bijvoorbeeld "Toegestaan als: organisatie is Organisatie A en afdeling is een van AB/CD, AB/EF. Behalve als: afdeling begint met XY."), **Test deze gebruiker** en de persoonlijke uitzonderingen (6.1 en 6.2). Waarden kies je uit de bekende organisaties en afdelingen (afdelingen gegroepeerd per hoofdafdeling) of typ je zelf. **Test deze gebruiker** zoekt een bekende gebruiker op of gebruikt een zelf ingevulde organisatie en afdeling, en toont toegang ja of nee, welke regel of uitzondering dat bepaalde en welk kenmerk ontbreekt; met de regels in het scherm, ook als ze nog niet zijn opgeslagen.
- **Afspraaktekst**: een eigen opgemaakte tekst voor de afspraak van deze dienst, met invulplaatsen en een voorbeeldweergave (10.2). Leeg = de standaardtekst.
- **Middelen**: de Soorten uit TOPdesk met *Aangeschaft vanaf* en *Aangeschaft tot en met* (verplicht), met **Soort toevoegen** en **Verwijderen**, hooguit 10, en **Ook tonen als een gecombineerde dienst past** (6.3). De keuzelijst komt uit TOPdesk; geeft TOPdesk geen lijst, dan staan de opgeslagen Soorten er met hun naam.

**De lijst**
- Bovenaan de actieve diensten in de volgorde van de tegels, met de kolommen *Toegang* (de samenvatting, of "Iedereen") en *Middelen*; daaronder het blok **Niet actief (n)**, standaard dicht. De status staat er in tekst bij.
- **Niet actief maken**: de tegel verdwijnt en er kunnen geen nieuwe afspraken komen; bestaande afspraken blijven. Staan er nog toekomstige afspraken, dan eerst een bevestiging.
- **Terugzetten** (in het blok Niet actief) maakt de dienst na bevestiging weer actief; ligt *Zichtbaar tot* in het verleden, dan zegt de bevestiging dat de tegel verborgen blijft tot die datum is aangepast.
- **Kopiëren** (bij elke dienst, ook in het paneel naast **Opslaan**) opent een nieuwe dienst met dezelfde instellingen: ondertitel, icoon, omschrijving, instructies, afspraaktekst, sloturatie, wijzigtermijn, herinnering, de Soorten en de toegangsregels. Niet: de persoonlijke uitzonderingen, afspraken of geschiedenis. De naam wordt "[naam] (kopie)" (of "(kopie 2)"), *Zichtbaar van* en *tot* zijn leeg en *Actief* staat uit, met "Deze dienst is nog niet zichtbaar voor gebruikers. Zet 'Actief' aan als alles klopt." Er wordt niets opgeslagen tot **Opslaan**.
- **Verwijderen** (alleen in het blok Niet actief): een dienst die niet actief is en geen toekomstige afspraken heeft, kan definitief worden verwijderd.
  - De dialoog noemt hoeveel afspraken uit het verleden verdwijnen, per soort; dat ook de toegangsregels en uitzonderingen verdwijnen; dat je de afspraken eerst kunt exporteren (8.4); dat ze daarna niet meer in het overzicht, de exports en de rapporten staan; en dat afspraken in de agenda van de balie daar blijven staan. De beheerder typt de naam zoals de lijst hem toont; pas dan werkt **Definitief verwijderen**.
  - Geweigerd: een actieve dienst, een dienst met toekomstige afspraken, een dienst in een campagne die loopt of gepauzeerd is ("Deze dienst zit in een lopende of gepauzeerde campagne; beëindig die campagne eerst."), en een dienst waarvoor de app op dat moment iets verstuurt ("Er wordt nog iets verstuurd voor deze dienst; probeer het over een paar minuten opnieuw."). De dialoog toont de reden al bij het openen.
  - Terugdraaien kan alleen met een back-up.

**Auditlog:** dienst aangemaakt (ook als kopie), gewijzigd, gearchiveerd (met het aantal toekomstige afspraken), teruggezet en verwijderd (met aantallen); de toegangsregels (de samenvatting vóór en na); de Soorten; de uitzonderingen; een gewijzigde tekst alleen als "gewijzigd", nooit de tekst zelf.

### 9.2 Regels en capaciteit
Alleen beheerders. De regels gelden voor alle diensten samen (hoofdstuk 5).

| Instelling | Standaard | Grenzen |
|---|---|---|
| Openingstijd en sluitingstijd | 09:00 – 16:30 | Opening vóór sluiting |
| Pauzes | geen | Elke pauze binnen de openingstijden |
| Marge (min.) | 5 | 0 tot en met 60 |
| Stap voor begintijden (min.) | 15 | 5, 10, 15, 20 of 30 |
| Aantal plekken | 5 | 1 tot en met 50 |
| Minimaal dagen vooruit | 1 | 0 tot en met 14 |
| Maximaal weken vooruit | 9 | 1 tot en met 26 |
| Minimale voorbereidingstijd (min.) | 0 | 0 tot en met 240 |
| Vasthoudtijd (min.) | 10 | 1 tot en met 60 |
| Gesloten dagen | geen | Een geldige datum, met een reden |

- **Afwijkend aantal plekken:** voor één datum, of terugkerend op een weekdag (eventueel binnen een periode *geldig van* en *geldig tot*), voor de hele dag of een dagdeel; 0 tot en met 50, waarbij 0 betekent dat de tafel dicht is. De eindtijd telt niet mee. Bij overlap wint een datum van een weekdag, daarna het laagste aantal.
- **Overboeking:** verlaagt de beheerder de plekken (of maakt hij een afwijking) zodat er op een moment meer afspraken tegelijk lopen dan plekken, dan toont een dialoog vóór het opslaan die momenten en vraagt bevestiging. Bestaande afspraken blijven; nieuwe boekingen op die momenten worden geweigerd.
- **Een dag sluiten waarop afspraken staan:** komt er een gesloten dag bij waarop nog afspraken staan, dan noemt de dialoog vóór het opslaan per dag de datum en het aantal. Na bevestiging is de dag gesloten en blijven de afspraken staan: er wordt niets geannuleerd of verzet en de gebruikers krijgen geen bericht. De beheerder of de balie annuleert ze daarna op *Afspraken* (8.1).
- **Het boekingsvenster als combinatie:** het aantal dagen is *Maximaal weken vooruit* × 7 − *Minimaal dagen vooruit* + 1, in kalenderdagen. Bij 0 of minder wordt opslaan geweigerd ("Maximaal weken vooruit (1 week, dus 7 dagen) is korter dan Minimaal dagen vooruit (14). Er zou dan niets te boeken zijn."). Bij 1 tot en met 6 dagen een waarschuwing met het aantal dagen en de eerste en laatste dag, met **Niet opslaan** (opvallend; het scherm toont weer de opgeslagen waarden) en **Toch opslaan**. Is een eerder opgeslagen venster leeg, dan zegt de pagina dat bij het openen.
- **Stap voor begintijden:** onder de velden staat "Stap voor begintijden: alle diensten beginnen op deze stap, vanaf de openingstijd. Kies de duur van een dienst plus de marge als veelvoud van de stap, dan blijft er geen tijd ongebruikt. Laat een pauze op de stap eindigen." Een gewijzigde stap geldt direct; een tijd die al werd vastgehouden en niet meer op de stap ligt, kan niet meer worden geboekt.
- Elke wijziging geldt direct en komt in de auditlog met alleen de gewijzigde velden als "veld: oud → nieuw" (de afwijkingen als telling); zonder wijziging geen regel.

### 9.3 Startpagina
Alleen beheerders.

**Tabblad Mededeling**
- *Mededeling tonen* (standaard uit), het niveau (Info, Waarschuwing of Storing), de tekst (hooguit 300 tekens; "Geen namen of persoonsgegevens"), *Tonen vanaf* en *Tonen tot en met* (beide optioneel en beide dagen meegeteld), een voorbeeld dat meteen meeloopt, en **Mededeling opslaan**. Het blok zegt of de mededeling nu zichtbaar is.
- **Platte tekst:** geen opmaak en geen koppelingen; een nieuwe regel blijft een nieuwe regel. Wat op HTML lijkt, staat er als tekst. Iedereen die de site kan bereiken, kan de tekst lezen, ook zonder aanmelding.
- De dag telt volgens de server, in de tijdzone van de app.

**Tabblad Teksten**
- **Titel** en **Ondertitel** (platte tekst) en **Toelichting** (opgemaakte tekst).
- **De editor** (ook voor de instructies van een dienst en de teksten van de e-mails): vet, cursief, onderstrepen, opsommingen (bolletjes en genummerd), één niveau kop, koppelingen (alleen `https` of `mailto`) en een **uitgelicht blok** in de huisstijl. Plakken uit Word, Google Docs of een website houdt vet, cursief, onderstrepen, koppelingen en lijsten; afbeeldingen, kleuren en lettertypen niet. Een geplakte koppeling die niet `https://` of `mailto:` is, wordt gewone tekst, met een melding onder de editor.
- **Voorbeeldweergave** zoals de gebruiker het ziet, vóór opslaan. Knop **Standaardtekst herstellen**.
- De tekst wordt op de server opgeschoond met een vaste lijst van toegestane opmaak; scripts, stijlen, formulieren en externe afbeeldingen verdwijnen.

**Tabblad Vorige versies:** de laatste 10 versies met wie en wanneer, terug te zetten met een voorbeeld.

Elke wijziging is direct zichtbaar en komt in de auditlog.

---

## 10. Koppelingen

### 10.1 SSO
Alleen beheerders. Werkt met elke aanbieder van OpenID Connect (ADFS, Entra ID of een andere). Hoe de aanbieder wordt ingericht, staat in `docs/INSTRUCTIES-ADFS.md` en de handleiding inrichting en overdracht.

- **Verbinding:** aan of uit, het adres van de aanbieder, client-ID, clientgeheim, scopes en PKCE, en het **terugkeeradres** voor aanmelden en het vaste **adres na afmelden** (de startpagina), elk met een kopieerknop; beide moeten bij de aanbieder zijn geregistreerd.
- **Claims:** welke gegevens de app gebruikt: de sleutel, e-mail, naam, organisatie, afdeling, gebruikersnaam en voornaam (optioneel, voor de aanhef in de e-mails). *Naam* is de leesbare weergavenaam.
- **Sessies en aanmelden:** e-mail verplicht, de sessieduur, de duur van de rechten, de inactiviteit voor rechten (3.4), *Aanmelden op de gebruikerspagina* (*Keuzescherm* of *Automatisch*) en **Ook afmelden bij de aanbieder** (3.2).
- Een wijziging geldt direct, zonder herstart, en komt in de auditlog.
- **Het clientgeheim** wordt alleen ingevoerd, versleuteld bewaard en nooit teruggetoond. De pagina toont alleen of er een geheim is; een leeg veld laat het ongewijzigd. Met **Geheim wissen** (na bevestiging) verdwijnt het; zonder geheim kan SSO niet aan. Een ander adres van de aanbieder wist het opgeslagen geheim en zet SSO uit, zodat het nooit naar een andere server gaat; de pagina zegt dat. Voer het geheim dan opnieuw in, test de verbinding en zet SSO weer aan. Een nieuw geheim dat je tegelijk met het nieuwe adres invult, blijft staan. Kan het geheim niet meer worden gelezen, dan zegt de pagina dat het opnieuw moet worden ingevoerd; SSO staat dan uit en lokaal inloggen werkt door.
- **Verbinding testen** controleert de aanbieder stap voor stap, zonder iemand aan te melden. SSO kan pas aan na een geslaagde test. Ondersteunt de aanbieder geen afmelden, dan zeggen de pagina en de test: "Let op: de aanbieder ondersteunt geen afmelden; gebruikers blijven bij de aanbieder aangemeld."
- **Een andere sleutel** (of aanbieder) terwijl er al gebruikers zijn: de pagina waarschuwt dat iedereen een nieuwe gebruiker wordt en vraagt bevestiging, met **Niet opslaan** als opvallende knop.
- Een verkeerde instelling sluit niemand buiten: de lokale beheerlogin blijft altijd beschikbaar als noodtoegang.

### 10.2 Agenda en e-mail
Alleen beheerders. De app maakt afspraken in de Exchange-agenda van de balie en verstuurt e-mail vanuit de balie-postbus. De balie-agenda is een **gedeelde postbus**; de app gebruikt een serviceaccount zonder eigen postbus, met volledige toegang tot alleen die postbus. Voor uitnodigingen is dat genoeg; voor losse e-mail vanaf het adres van de balie (herinneringen, opnieuw uitnodigen, annuleren door de balie, het dagrapport, meldingen en campagnes) is ook **Send As** op de balie-postbus nodig. Reacties van gebruikers komen in de balie-postbus.

**Overzicht**
- De stand van de koppeling: aan of uit, een pauze met de reden, de laatste geslaagde actie, het aantal wachtende afspraken.
- De lijst **mislukt** (datum, dienst, naam, reden) met per afspraak **Opnieuw proberen**.
- De lijst **Opmerkingen**: afspraken zonder uitnodiging (geen e-mailadres, of een adres buiten de toegestane domeinen), afspraken die uit de agenda waren verwijderd en bij verzetten opnieuw zijn gemaakt, en geannuleerde afspraken die al niet meer in de agenda stonden.

**Verbinding**
- *Soort koppeling*: Exchange on-premises (EWS).
- **Koppeling aan/uit.** Bij het aanzetten vraagt een dialoog bevestiging met het aantal toekomstige afspraken dat alsnog wordt verstuurd.
- De **EWS-URL** (alleen `https`, poort 443, de volledige naam van de server; geen IP-adres) en het **adres van de balie-postbus**. Een ander adres of andere postbus zet de koppeling uit, met een auditregel met oud en nieuw.
- **Alleen Kerberos** (standaard aan; laat het aan): zonder Kerberos-ticket voor de server doet de app geen enkele aanroep. Uitzetten kan bewust; de pagina waarschuwt dan, want dan kan Windows met NTLM antwoorden naar de server in de EWS-URL.
- **Toegestane ontvangstdomeinen**, de **locatie** en de **categorie** van de afspraak (standaard "Reservering Servicedesk").
- **Maximaal aantal mails per minuut** (1 tot en met 60, standaard 30), voor alle losse mail van de app samen.
- Er is geen wachtwoordveld: de app meldt zich aan met het account waaronder hij draait.
- Het **webadres van de app** staat op Instellingen (11.2); hier staat alleen de waarde.
- **Verbinding testen** in acht stappen met elk een Nederlandse uitkomst: de EWS-URL, de naam opzoeken, poort 443, het certificaat, het Kerberos-ticket, aanmelden bij EWS, de agenda van de balie-postbus en een adres opzoeken in de adreslijst (die laatste geeft alleen "Let op", nooit "Mislukt"). De test verstuurt niets.

**De afspraak in de agenda**

| Veld | Waarde |
|---|---|
| Agenda | De agenda van de balie-postbus |
| Onderwerp | "[dienst] – [naam gebruiker]" |
| Tijd | Begin en einde van de afspraak (zonder marge) |
| Locatie en categorie | De instellingen van het tabblad Verbinding |
| Deelnemer | De gebruiker, met een uitnodiging |
| Tekst | Opgemaakte tekst uit het sjabloon (hieronder) |

- **Verzetten** werkt dezelfde afspraak bij, met een bijwerking aan de gebruiker; de hele tekst wordt overschreven. Staat de afspraak niet meer in de agenda, dan zoekt de app eerst of hij al opnieuw is gemaakt en maakt hem anders opnieuw aan, met een opmerking.
- **Annuleren** verwijdert de afspraak, met een afzegging aan de gebruiker. Stond hij al niet meer in de agenda, dan telt het als geslaagd, met een opmerking.
- **Exchange even niet bereikbaar:** de boeking wordt wel opgeslagen en de gebruiker ziet de bevestiging; de app probeert de afspraak automatisch opnieuw (na 1, 5 en 15 minuten, daarna elk uur, na 24 uur *mislukt*). De balie ziet op *Afspraken* welke afspraken nog niet in de agenda staan.
- **Het adres van de gebruiker:** vlak vóór het maken van de afspraak zoekt de app het actuele adres op in de adreslijst (alleen bij precies één resultaat), anders het laatst bekende adres. Zonder adres, of met een adres buiten de toegestane ontvangstdomeinen, komt de afspraak wel in de agenda maar zonder uitnodiging. Bij verzetten en annuleren blijft de deelnemer van de afspraak.
- "In de agenda" betekent dat Exchange de afspraak heeft aangenomen. Weigert de mailserver van een andere organisatie de uitnodiging, dan komt het onbestelbaar-bericht in de balie-postbus en is dat niet in de app zichtbaar.

**Afspraaktekst: kader, sjabloon en invulplaatsen**
- Elke e-mail van de app heeft een vast kader: de organisatienaam als kop, de tekst en een afsluitende regel, hooguit 600 pixels breed, zonder afbeeldingen of externe bronnen, met vaste kleuren zodat de tekst ook in een donkere weergave leesbaar blijft.
- De tekst schrijft de beheerder met de editor (9.3), als **standaardtekst** voor alle diensten (dit tabblad) en eventueel als **eigen tekst per dienst** (9.1). Volgorde: de tekst van de dienst, anders de standaardtekst, anders de tekst van de app.
- De tekst van de app:
  > {aanhef} je hebt een afspraak voor {dienst} op {datum} om {tijd}.
  >
  > {instructies}
  >
  > {middelen}
  >
  > Wil je de afspraak wijzigen of annuleren? Gebruik deze link: {link}

  Met de afsluitende regel "Deze afspraak is automatisch gemaakt door het reserveringssysteem." Met **Tekst van de app invullen** zet de beheerder deze tekst in de editor om hem aan te passen.
- **Invulplaatsen** van de afspraak en de herinnering:

  | Invulplaats | Wordt |
  |---|---|
  | {aanhef} | "Beste [voornaam]," met de voornaam uit de aanmelding; zonder voornaam het deel van de naam na de eerste komma ("Vries, Jan de" wordt "Beste Jan de,"), anders de hele naam, en zonder naam "Goedendag," |
  | {naam} | De volledige naam |
  | {dienst} | De dienst, met de ondertitel |
  | {datum} | De dag uitgeschreven |
  | {tijd} | Begin en einde |
  | {instructies} | De instructies van de dienst met hun opmaak; alleen in een alinea, die zonder instructies wegvalt |
  | {middelen} | "Neem mee: Laptop W22001 en Smartphone G21001."; zonder middelen valt de alinea weg |
  | {link} | De link naar de app ("Je afspraken bekijken"); zonder webadres van de app valt de alinea weg |

- Alle ingevulde waarden worden als tekst ingevuld, nooit als opmaak. Een onbekende invulplaats (bijvoorbeeld een tikfout) blijft staan, zodat de beheerder hem in het voorbeeld ziet.
- **Een gewijzigde tekst** geldt voor nieuwe afspraken en bij de volgende verzetting; afspraken die al in de agenda staan, worden niet massaal bijgewerkt. Een tekst die een beheerder zelf heeft opgeslagen, verandert niet bij een update van de app.
- Een **voorbeeldweergave** toont precies wat de app maakt, met verzonnen gegevens (Jan Voorbeeld, een werkdag over een week om 10:00). Links zijn in het voorbeeld niet aanklikbaar. Zonder webadres zegt het voorbeeld dat de link pas verschijnt als het webadres is ingevuld.

**Herinneringen**
- Aan/uit (standaard uit); werkt alleen met de agendakoppeling aan.
- Per dienst het aantal dagen vooraf (9.1); de herinnering gaat op een instelbaar tijdstip (standaard 09:00). Valt die dag in een weekend of op een gesloten dag, dan op de laatste open dag ervoor. Is het moment bij het boeken of verzetten al voorbij, dan komt er geen herinnering. Een gemiste herinnering (de app lag stil) gaat nog uit tot een uur vóór de afspraak.
- Geen herinnering voor geannuleerde, verstreken of geanonimiseerde afspraken; na verzetten een nieuwe voor de nieuwe dag; nooit twee voor dezelfde afspraak.
- Alleen naar het adres van de gebruiker, binnen de toegestane ontvangstdomeinen, zonder Cc, Bcc of bijlagen. Er blijft geen kopie in Verzonden items.
- **Onderwerp:** een voorvoegsel (standaard leeg; een naam die gebruikers kennen, zoals `[Servicedesk] `, is een handvat voor regels in Outlook en de mailgateway) met "Herinnering: [dienst] op [dag uitgeschreven]".
- Een eigen standaardtekst voor alle diensten, met dezelfde invulplaatsen als de afspraak, en een voorbeeldweergave.
- **Status:** vandaag verstuurd, wachtend, mislukt met de reden en **Opnieuw proberen**, en de volgende ronde. **Testmail versturen** naar een adres binnen de toegestane domeinen, ook met de koppeling uit, zodat Send As vooraf te testen is.
- **Zonder Send As** wachten alle herinneringen (er gaat niets verloren) en toont de pagina een duidelijke melding; de app probeert het elke 15 minuten opnieuw. Een andere fout wordt een paar keer opnieuw geprobeerd en daarna *mislukt*.

**Opnieuw uitnodigen** (de mail van 8.1)
- Een eigen tekst met {aanhef}, {naam}, {dienst}, {datum} en {link} (in de standaardtekst *Nieuwe afspraak maken*), en een voorbeeldweergave.
- Onderwerp: het voorvoegsel met "Nieuwe afspraak maken: [dienst]".

**Annuleren door de balie** (de mail van 8.1)
- **E-mail sturen bij annuleren door de balie** (standaard aan), een eigen tekst met {aanhef}, {naam}, {dienst}, {datum}, {tijd}, {reden} en {link}, en een voorbeeldweergave. De reden wordt als gewone tekst ingevuld.
- Onderwerp: het voorvoegsel met "Afspraak geannuleerd: [dienst] op [dag uitgeschreven]".
- Hooguit één mail per afspraak; herhaalpogingen en na 24 uur *mislukt* met een reden. Zonder webadres gaat de mail zonder de zin met de link. Staat de schakelaar uit of is e-mail niet ingesteld, dan zegt de dialoog dat de gebruiker alleen de afzegging in de agenda krijgt.

Opnieuw uitnodigen en annuleren door de balie werken als de EWS-URL en de balie-postbus zijn ingevuld, ook met de agendakoppeling uit; ze gebruiken dezelfde verzendlaag als de herinneringen.

**Dagrapport**
- Elke werkdag de PDF *Afspraken per dag* (8.2) als bijlage naar een of meer adressen.
- **Instellingen:** aan/uit (standaard uit); 1 tot en met 10 ontvangers (één per regel, elk binnen de toegestane ontvangstdomeinen); het tijdstip (standaard 16:00, op werkdagen); voor welke dag (standaard *de volgende werkdag*, of *vandaag*); het onderwerp (standaard "[DeskSlot] Afspraken voor {dag} {datum}") en een begeleidende tekst met {dag}, {datum}, {aantal} en {link} (naar het beheer), met een voorbeeldweergave van het volgende rapport met het echte aantal afspraken. Werkt ook met de agendakoppeling uit; de EWS-URL, de balie-postbus en het webadres moeten zijn ingevuld.
- Eén mail aan alle ontvangers. **Op een gesloten dag of een dag zonder afspraken gaat er niets uit.**
- **Eén keer per datum**, ook na een herstart. Was de app op het tijdstip niet actief, dan gaat het rapport later die dag alsnog, nooit een dag later. In een uitzonderlijk geval (de app stopt precies tussen het versturen en het vastleggen) kan het een tweede keer uitgaan; dat is bewust geaccepteerd.
- **Mislukt:** opnieuw na 1, 5 en 15 minuten; daarna (of meteen, bijvoorbeeld zonder Send As) de status met de reden, een auditregel en een melding in het Windows-logboek. Zonder Send As mislukt alleen het dagrapport. Er blijft geen half concept in de balie-postbus staan.
- **Nu mailen** op *Afspraken* stuurt het rapport van een willekeurige dag naar één adres binnen de toegestane domeinen, ook voor een gesloten of lege dag (de mail zegt dan dat er niets is). Het geplande rapport van die dag blijft ongemoeid.

**Meldingen**
- Bij een storing van TOPdesk (twee pogingen op rij zonder bruikbaar antwoord) krijgen de ontvangers een e-mail als de storing begint ("Storing: TOPdesk geeft geen antwoord"), elke 4 uur zolang hij duurt ("Nog steeds een storing: …") en als hij voorbij is ("Opgelost: TOPdesk geeft weer antwoord", met de duur). Eén mislukte poging geeft geen mail.
- **Instellingen:** aan/uit (standaard uit); 1 tot en met 10 ontvangers, zoals het dagrapport; per soort melding een vinkje (nu alleen *Storing van TOPdesk*, standaard aan). Werkt ook met de agendakoppeling uit.
- **De mail:** sinds wanneer, de soort fout in gewone taal, het gevolg (gebruikers zien alle tegels; het aantal lopende campagnes, waarvan de mails wachten), bij herstel de duur, en een link naar het beheer. Geen namen of adressen van gebruikers.
- Een mislukte mail gaat opnieuw na 1, 5 en 15 minuten; een nieuwere melding van dezelfde soort vervangt een oude. Is Exchange zelf weg, dan blijft het Windows-logboek de plek.
- **Testmelding versturen** naar de opgeslagen ontvangers, met "(test)" in het onderwerp, ook met de meldingen uit.
- Na een herstart begint de app opnieuw te tellen: een storing die dan nog loopt, geeft opnieuw een mail "Storing".

**Voor alle e-mails geldt:** een mislukte verzending geeft een vaste zin voor de beheerder, nooit de tekst van Exchange of Windows (die staat alleen in het log van de server). De auditlog noemt aantallen en uitkomsten, nooit adressen of de tekst van een mail.

### 10.3 TOPdesk
Alleen beheerders. De app leest uit TOPdesk welke apparaten een gebruiker heeft (6.3). Alleen de REST API, alleen lezen, met een eigen API-account. TOPdesk mag in de cloud staan; de app heeft dan alleen poort 443 naar die ene host nodig. De app werkt ook zonder TOPdesk.

- **Verbinding:** het adres, de loginnaam en het **applicatiewachtwoord** (versleuteld bewaard, alleen invoeren, nooit teruggetoond; **Wachtwoord wissen** na bevestiging). Een ander adres wist het wachtwoord en zet het filter uit, met een melding; aanzetten kan daarna pas na een geslaagde test met het nieuwe adres. Een andere loginnaam of een nieuw wachtwoord laat de laatste test vervallen, maar het filter aan.
- **Verbinding testen** controleert stap voor stap het adres, de naam, de poort (IPv4 en IPv6 apart), het certificaat, het aanmelden, het lezen van personen, de sjablonen en een middel, zonder gegevens van een persoon te tonen.
- Bovenaan staat bij een storing één melding: "Storing sinds [tijd]: TOPdesk gaf twee keer op rij geen bruikbaar antwoord. Gebruikers zien zolang alle tegels. Volgende poging om [tijd]." Een geslaagde verbindingstest beëindigt de storing meteen.
- **Filter:**
  - de hoofdschakelaar **TOPdesk-filter** (standaard uit; kan pas aan na een geslaagde verbindingstest met het huidige adres);
  - de link **Mijn apparaat staat er niet bij** aan of uit (standaard uit);
  - het veld met de aanschafdatum (standaard *purchase-date*) en *Jaar uit de Middel-ID als terugval* (standaard aan);
  - *Veld voor de organisatie* en *Veld voor de afdeling* in TOPdesk, voor campagnes (8.5; standaard leeg);
  - **Test een gebruiker**: een gebruikersnaam invullen toont welke middelen TOPdesk geeft en welke tegels die gebruiker ziet, ook met het filter nog uit. De auditlog noemt wie testte en de gebruikersnaam, nooit de middelen of de uitkomst.
- De Soorten per dienst stel je in bij de dienst (9.1, tabblad Middelen).

---

## 11. Beheer

### 11.1 Gebruikers
Alleen beheerders.

**Tabblad Gebruikers**
- Alle gebruikers die zich met SSO hebben aangemeld, met zoeken (naam, gebruikersnaam, e-mail, organisatie, afdeling of de interne id) en filters op organisatie, afdeling en **Rol** (Alle rollen, Beheerder, Baliemedewerker, Gebruiker; lokale accounts staan er niet in). Per gebruiker naam, gebruikersnaam, e-mail, organisatie, afdeling, rol, status (actief of geblokkeerd), eerste en laatste aanmelding en het aantal gekoppelde accounts. De gegevens komen van de aanmelding en zijn hier niet te wijzigen.
- In het paneel: de gegevens, de interne id met **Id kopiëren**, de **Rol** (Gebruiker, Baliemedewerker of Beheerder) met **Rol opslaan**, en **Blokkeren** of **Deblokkeren**.
- **Rol:** geldt bij de volgende actie van die gebruiker. Er blijft altijd minstens één beheerder.
- **Blokkeren:** een geblokkeerde gebruiker kan zich niet aanmelden en een lopende sessie stopt direct. Bestaande afspraken blijven staan en zichtbaar voor de balie. Je kunt jezelf niet blokkeren.
- Gebruikers worden niet met de hand verwijderd; de opschoontaak doet dat (12.3).

**Tabblad Toegang**
- **Toegestane organisaties:** de organisaties die zich mogen aanmelden; leeg = iedereen. Kiezen uit de organisaties die de app kent, of zelf typen; hoofdletters tellen niet. Wie niet in de lijst staat (of geen organisatie heeft), ziet "Je organisatie heeft op dit moment geen toegang tot deze dienst. Neem contact op met de Servicedesk." Dat geldt direct, ook voor wie al is aangemeld. Sluit een nieuwe lijst iemand met een rol uit, dan waarschuwt een dialoog vóór het opslaan.
- **Scheidingsteken van afdelingen** (standaard `/`, 1 tot 3 tekens, geen letters of cijfers), gebruikt door *begint met* (6.1) en om de afdelingen in de keuzelijst te groeperen.

Elke wijziging en elke geweigerde aanmelding komt in de auditlog, zonder overbodige persoonsgegevens.

### 11.2 Instellingen
Alleen beheerders. Alle instellingen gelden direct, zonder herstart, en komen in de auditlog met wie, wanneer en oud → nieuw.

**Tabblad Algemeen**
- **Lokaal inloggen** en het veld *Toegestane IP-adressen en ranges voor lokaal inloggen en beheer (één per regel)*: IP-adressen of ranges (CIDR, bijvoorbeeld `192.0.2.0/24`), hooguit 50; `0.0.0.0` betekent geen beperking (de standaard). Het geldt voor lokaal inloggen en voor de rechten van baliemedewerkers en beheerders via SSO; gewone gebruikers worden niet beperkt. Het scherm toont het adres waarmee de beheerder nu verbonden is. Een ongeldige regel wordt geweigerd met de vermelding welke regel fout is.
  - De beperking geldt bij het inloggen en bij elke actie: valt het adres er (na een wijziging) buiten, dan vervalt de sessie direct.
  - Zolang er geen eigen range is, staat er buiten een ontwikkelomgeving een duidelijke waarschuwing: "Let op: er is geen IP-beperking ingesteld. Lokaal inloggen is nu vanaf elk adres mogelijk. Stel de IP-range van het beheernetwerk in voordat de applicatie in gebruik wordt genomen."
  - Sluit een nieuwe range het eigen adres uit, dan waarschuwt de pagina vóór het opslaan en moet de beheerder dat bewust aanvinken.
  - Lokaal inloggen uitzetten weigert de app: de lokale beheerlogin blijft altijd beschikbaar als noodtoegang.
  - Achter een ZTNA-firewall of proxy kan de app alle gebruikers één IP-adres zien geven; de IP-beperking kan ze dan niet van elkaar onderscheiden.
- **Organisatienaam** (hooguit 60 tekens, standaard "Reserveringssysteem"), in de kopbalk, de paginatitel en de kop van de e-mails.
- **Webadres van de app:** het adres achter de link in de afspraak en alle e-mails, en de directe link van een dienst. Alleen `https://` met de volledige hostnaam, zonder IP-adres of pad. Leeg = de zin met de link valt weg, en dat zegt het tabblad. Is het webadres niet de naam waarop het beheer nu is geopend, dan waarschuwt het tabblad ("Het webadres van de app (…) is niet de naam waarop je dit beheer gebruikt (…). De links in de e-mails en de aanmelding met SSO moeten dezelfde naam gebruiken."); opslaan kan toch. Dezelfde hostnaam hoort op drie plekken: de binding in IIS, de terugkeeradressen bij de aanbieder van SSO en dit veld.
- **Tijdzone**, te kiezen uit een lijst (standaard die van de server). Bij een wijziging zegt het scherm dat bestaande afspraken op hetzelfde moment blijven staan, maar dat de tijden verschuiven.
- **Versie** van de app en van .NET.

**Tabblad Logo**
- Een logo van de organisatie uploaden, vervangen en verwijderen. Het staat rechtsboven op elke pagina van alle PDF-rapporten, in een vaste ruimte van hooguit 4 × 1,1 cm met dezelfde verhouding; zonder logo verandert de PDF niet. Niet in de e-mails.
- PNG of JPEG, hooguit 512 KB en 16 tot 4000 pixels per zijde; het type wordt aan de inhoud gecontroleerd. SVG niet: zet een SVG-logo eerst om naar PNG. Het logo staat in de database (dus in de back-ups).

**Tabblad Back-up**
- De dagelijkse back-up aan of uit, het tijdstip (standaard 01:30) en de bewaartermijnen: een dagelijkse back-up 14 dagen (1 tot en met 90), een kopie vóór een migratie of update 30 dagen (1 tot en met 365). Na elke back-up ruimt de app oudere kopieën op; de nieuwste dagelijkse blijft altijd.
- Het tabblad toont de laatste back-up met de uitkomst (of de reden), de volgende en de nieuwste 10 back-ups (naam, datum, grootte), met een waarschuwing als er al meer dan 36 uur geen geslaagde back-up is of als de back-up uit staat.
- Mislukt een geplande back-up, dan probeert de app het tot drie keer opnieuw, met een uur ertussen; pas daarna een regel in de auditlog en een melding in het Windows-logboek.
- **Nu back-up maken** maakt er direct een.
- Een back-up is via het beheer **niet te downloaden**, omdat een kopie alle persoonsgegevens bevat.

**Tabblad Bewaartermijn** (12.3)
- *Automatisch opruimen* aan of uit (standaard uit), het tijdstip (standaard 02:30), de bewaartermijn van afspraken en gebruikers, die van de auditlog (beide standaard 12 maanden, 3 tot en met 60) en die van de deelnemers van campagnes (standaard 3 maanden, 1 tot en met 12).
- **Voorbeeld** toont wat er nu zou worden opgeruimd, per soort, zonder namen; **Nu uitvoeren** pas na een voorbeeld, met een bevestiging. Voorbeeld en uitvoering gebruiken dezelfde selectie: wat je ziet, gebeurt.
- Het tabblad toont de laatste run met uitkomst en aantallen, en de volgende.

### 11.3 Lokale accounts en de opdrachtregel
- Lokale accounts zijn alleen voor de eerste inrichting en voor noodtoegang; alle baliemedewerkers en beheerders melden zich bij voorkeur aan met SSO. Hooguit 10 lokale accounts.
- **De eerste beheerder** maakt de systeembeheerder op de server met `--create-admin [gebruikersnaam]`; het wachtwoord wordt gevraagd en moet bij de eerste login worden gewijzigd. Er bestaat geen standaardwachtwoord in de software. Een naam met `:` of haakjes wordt geweigerd.
- **Wachtwoorden:** minimaal 14 tekens, versleuteld opgeslagen (gehasht), nooit leesbaar.
- **Blokkade:** na 5 foute pogingen is een account 15 minuten geblokkeerd, met één regel in de auditlog. De melding op het scherm is bij een foute combinatie, een onbekende gebruiker en een geblokkeerd account gelijk, zodat niet te zien is of een naam bestaat. Een blokkade beëindigt een lopende sessie bewust niet, omdat iedereen die het inlogscherm bereikt, een blokkade kan veroorzaken.
- **Te veel pogingen:** de limieten tellen per gebruikersnaam (en per gebruikersnaam en adres), zodat foute pogingen van één persoon het inloggen van een ander account niet blokkeren, ook niet als iedereen via de ZTNA-firewall hetzelfde adres heeft. Pogingen vanaf een adres buiten de IP-beperking tellen daarvoor niet mee, zodat niemand van buitenaf de noodtoegang kan dichthouden. Pogingen zonder geldig account worden begrensd vastgelegd (hooguit 20 regels per minuut, daarna een samenvatting).
- **Wachtwoord wijzigen** in de kopbalk (alleen bij een lokaal account): het huidige wachtwoord en het nieuwe twee keer. **Opslaan** zegt "Je wachtwoord is gewijzigd. Je andere sessies zijn beëindigd." en gaat terug naar de vorige pagina.
- **Lopende sessies:** een gewijzigd of opnieuw gezet wachtwoord, een andere rol, of een account dat niet meer actief is, beëindigt elke andere sessie van dat account bij het volgende verzoek.
- **Noodcommando's op de server**, zonder browser: `--create-admin` zet een beheerder en wachtwoord opnieuw, en `--reset-ip-restriction` zet de IP-beperking terug naar `0.0.0.0` en lokaal inloggen aan, met een auditregel (bron "opdrachtregel"). Ze werken ook als de app draait. De volledige lijst staat in de README en TO 12.4.
- Elke lokale login (gelukt en mislukt) en elke wijziging aan een lokaal account komt in de auditlog.

### 11.4 Auditlog
Alleen beheerders. Wie heeft wat wanneer gedaan: beheeracties, aanmeldingen, wijzigingen van afspraken door de balie, exports en rapporten, en wat de achtergrondtaken deden. In de tijdzone van de organisatie.

- Alle regels binnen de bewaartermijn, nieuwste eerst, 50 per pagina met het totaal en **Vorige** en **Volgende**. De pagina opent op de laatste 30 dagen.
- **Filters:** **Periode** (*Eén dag*, *Van – tot en met*, *Alles*), **Soort** (de soorten met hun Nederlandse naam, per gebied, met *Alles in …* per gebied en *Oudere regels (van vóór de vaste soorten)*), **Wie** (*Iedereen*, systeem, opdrachtregel, SSO, onbekend) met **Naam bevat**, en **Zoeken in de tekst** (in wie, soort, details, gebruiker en afspraak; hoofdletters tellen niet). Klik **Zoeken**.
- **Gebruiker:** bij een regel over een gebruiker (rol gewijzigd, geblokkeerd, gedeblokkeerd, aangemaakt, aangemeld met rechten, geweigerd omdat geblokkeerd) de gebruikersnaam (anders de naam) met het begin van de interne id, bijvoorbeeld "jan.jansen (id 1592b1e5)", of "(bestaat niet meer)".
- **Afspraak:** bij een regel over één afspraak de dienst, datum en tijd, zonder naam, of "(bestaat niet meer)"; bij meer afspraken op één dag die dag met het aantal.
- **Aangemeld met SSO met rechten:** bij elke aanmelding van een baliemedewerker of beheerder een regel met de rol en of de rechten gelden ("als Beheerder; rechten actief", of "geen rechten (buiten de IP-beperking voor beheer)").
- Een beheerder via SSO staat als wie met gebruikersnaam en interne id, bijvoorbeeld `sso:jan.jansen (id …)`.
- **Exporteren naar Excel** en **CSV** van de selectie, met dezelfde kolommen, hooguit 50.000 regels. Het bestand bevat namen van beheerders en baliemedewerkers, gebruikersnamen en IP-adressen; de app bewaart het niet. Elke export komt in de auditlog (nooit de zoekterm).
- Regels zijn vast: een regel wordt nooit gewijzigd; na de eigen bewaartermijn verwijdert de opschoontaak hem.

### 11.5 Gegevensoverzicht
Alleen beheerders. Een feitelijke bron voor de functionaris gegevensbescherming (FG): per verwerking de categorieën persoonsgegevens, de betrokkenen, het doel, wie het ziet, ontvangers buiten de app, de bewaartermijn (de ingestelde waarde) en hoe er wordt opgeruimd; de beveiligingsmaatregelen; een blok *Door de organisatie in te vullen* (rechtsgrond, verwerkingsverantwoordelijke en verwerker, verwerkingsregister, DPIA) en een blok *Wat de applicatie (nog) niet kan*. Geen juridisch advies. Met **Afdrukken**, leesbaar in zwart-wit. Dezelfde inhoud staat met de standaardwaarden in `docs/GEGEVENSOVERZICHT.md`.

---

## 12. Gegevens en privacy

### 12.1 Welke gegevens
- Van een gebruiker: naam, e-mailadres, organisatie, afdeling, gebruikersnaam (als de organisatie die claim instelt) en eventueel de voornaam (alleen voor de aanhef). **Geen telefoonnummers**, geen SID's of andere claims.
- Bij een afspraak: dienst, datum, tijd, status, wie annuleerde, naam, e-mailadres, organisatie en gebruikersnaam van het moment van boeken, en eventueel de middelen.
- Van een deelnemer van een campagne, ook als die zich nooit aanmeldde: de id in TOPdesk, gebruikersnaam, naam, het adres van de laatste mail, dienst, middelen, de stand en datums. Niet de organisatie, afdeling of voornaam.
- Wat per tabel en per veld wordt bewaard, door wie het wordt gezien en hoe lang, staat in het gegevensoverzicht (11.5, `docs/GEGEVENSOVERZICHT.md`); het technisch overzicht in TO 3.2.

### 12.2 Waar persoonsgegevens buiten de app komen
- De afspraak in de Exchange-agenda van de balie, en de e-mails aan gebruikers.
- PDF's en exports die een baliemedewerker of beheerder downloadt; de app bewaart ze niet, en elke aanvraag staat in de auditlog.
- De back-ups (12.4) en de logbestanden van de server.

### 12.3 De bewaartermijn en de opschoontaak
Persoonsgegevens worden niet langer bewaard dan nodig. Standaard is de termijn **12 maanden**, instelbaar van 3 tot en met 60; een andere termijn is een bewuste keuze van de organisatie. De auditlog heeft een eigen termijn (ook standaard 12 maanden), de deelnemers van campagnes ook (standaard 3 maanden na *Beëindigd*, nooit langer dan de termijn van de afspraken). De opschoontaak doet het werk (instellen: 11.2); hij staat standaard uit.

- **Afspraken** waarvan het einde langer dan de termijn geleden is, worden **geanonimiseerd**, niet verwijderd: de persoonsgegevens en middelen verdwijnen, de dienst, datum, tijd, status en wie annuleerde blijven, zodat de tellingen per dienst en dag kloppen. Op het scherm en in de PDF staat zo'n afspraak als "(geanonimiseerd)".
- **Verwijderd** worden onder meer: oude vastgehouden tijden, afgehandelde gegevens van de agendakoppeling, opgeslagen adressen die niet meer worden gebruikt, oude auditregels, deelnemers van een campagne na hun termijn, en **gebruikers** die zich langer dan de termijn niet hebben aangemeld, alleen als ze geen rol hebben, niet geblokkeerd zijn, geen persoonlijke uitzondering hebben en geen afspraak die nog niet is geanonimiseerd. Zo'n gebruiker wordt bij een volgende aanmelding gewoon opnieuw aangemaakt.
- **Nooit opgeruimd:** persoonlijke uitzonderingen (dat zijn toegangsregels), lokale accounts en de back-ups.
- Elke run geeft één regel in de auditlog met alleen aantallen per soort. Mislukt een run, dan blijft wat klaar was staan en volgt de rest bij de volgende run. De taak loopt nooit tegelijk met de back-up.
- Wat de taak opruimt, blijft staan in de Exchange-agenda en in de back-ups.
- De precieze lijst per soort gegeven staat in het gegevensoverzicht.

### 12.4 Back-ups
Een back-up bevat alle persoonsgegevens, ook wat in de database al is opgeruimd. Daarom ruimt de app zijn eigen kopieën op (11.2) en kunnen ze niet via het beheer worden gedownload. De serverback-up van de organisatie heeft haar eigen termijn; die hoort in het gegevensoverzicht en wordt door de organisatie ingevuld.

### 12.5 Wat de app (nog) niet kan
Geen export van alle gegevens van één persoon, geen verwijderen of anonimiseren van één persoon vóór het einde van de termijn (wel blokkeren), en geen registratie van wie gegevens heeft ingezien. Een gebruiker ziet alleen zijn toekomstige afspraken. Zie ook het gegevensoverzicht.

---

## 13. Meldingen en foutsituaties

**Voor gebruikers**

| Situatie | Melding |
|---|---|
| Tijd net door een ander gekozen | "Deze tijd is zojuist door iemand anders gekozen. Kies een andere tijd." |
| Vasthoudtijd verlopen | "Je tijd is verlopen. Kies opnieuw." |
| Tijd niet meer vastgehouden (te lang gewacht, of in een ander tabblad een tijd gekozen) | "Deze tijd wordt niet meer voor je vastgehouden: je hebt te lang gewacht, of je hebt in een ander tabblad een tijd gekozen. Kies opnieuw." |
| Tijd begonnen of te snel | "Deze tijd is al begonnen of begint te snel om nog te boeken. Kies een andere tijd." |
| Dag niet meer beschikbaar | "Deze dag is niet beschikbaar. Kies een andere dag." |
| Al een afspraak voor deze dienst | Normaal opent de tegel het scherm met de afspraak. Meldt de server het toch: "Je hebt al een afspraak voor deze dienst. Wil je die wijzigen?" |
| Wijzigtermijn voorbij | "Wijzigen of annuleren kan niet meer: dat kan tot [termijn] voor de afspraak. Neem contact op met de Servicedesk." |
| Dienst niet meer te boeken | "Voor deze dienst kun je nu geen afspraak maken of verzetten. Neem contact op met de Servicedesk." |
| Geen toegang | "Geen toegang tot deze dienst." |
| Gegevens niet compleet | "Je gegevens zijn niet compleet; neem contact op met de Servicedesk." |
| Toegang nu niet te controleren | "Je toegang tot deze dienst kan nu niet worden gecontroleerd. Probeer het later opnieuw." |
| Geen tegel | "Er is op dit moment geen afspraak voor je te maken. Denk je dat dit niet klopt? Neem contact op met de Servicedesk." |
| Te veel verzoeken | "Je hebt in korte tijd te veel verzoeken gedaan. Wacht een minuut en probeer het dan opnieuw." |
| Verzoek niet van deze pagina | "Dit verzoek is geweigerd, omdat het niet van deze pagina leek te komen. Vernieuw de pagina (F5) en probeer het opnieuw." |
| Andere fout | "Er ging iets mis. Probeer het zo opnieuw." |

**Bij het aanmelden**

| Situatie | Melding |
|---|---|
| Sleutel ontbreekt | Kop "Aanmelden is niet gelukt": "De aanbieder stuurde niet het gegeven waaraan de app je herkent. Je bent niet aangemeld. Neem contact op met de Servicedesk." |
| Geen e-mailadres | "Aanmelden is niet gelukt: er is geen e-mailadres bekend voor je account. Neem contact op met de Servicedesk." |
| Organisatie niet toegestaan | "Je organisatie heeft op dit moment geen toegang tot deze dienst. Neem contact op met de Servicedesk." |
| Account geblokkeerd | "Je account heeft op dit moment geen toegang tot deze dienst. Neem contact op met de Servicedesk." |
| Fout bij de aanbieder | Kop "Aanmelden met SSO is mislukt", een vaste zin (opnieuw proberen, de browser sluiten, contact met de Servicedesk) en het tijdstip, zodat de beheerder de regel in het logboek van de server vindt |
| SSO niet ingesteld of uit | "Aanmelden met SSO is (nog) niet ingesteld of staat uit. Een beheerder stelt het in op de tab SSO in het beheer." |
| Lokaal inloggen mislukt (beheer) | "Inloggen is niet gelukt. Controleer je gebruikersnaam en wachtwoord. Na 5 foute pogingen is een account 15 minuten geblokkeerd." |

**In het beheer** staan de meldingen bij de knop (hoofdstuk 7). Meldingen over een verbinding of een mislukte e-mail zijn vaste zinnen van de app; de technische tekst van Exchange, Windows of de aanbieder staat alleen in het log van de server.

---

## 14. Niet-functionele eisen en bewaking

### 14.1 Gebruik en schaal
- Tot ongeveer 2000 gebruikers, met pieken van tientallen tegelijk, alleen tijdens acties. Ook 2000 gebruikers tegelijk geven geen dubbele boeking en blijven binnen de limieten.
- Eén proces op één server; de bezetting wordt in dat proces bewaakt (TO 2.1).

### 14.2 Responsive
De gebruikerspagina werkt op een pc, tablet en telefoon; het beheer is gemaakt voor een pc en werkt op een smal scherm met het menu achter de knop **Menu**.

### 14.3 Toegankelijkheid
Toetsenbordbediening, zichtbare focus, voldoende contrast (minstens 4,5:1 voor tekst, 3:1 voor grote tekst en voor de randen van velden en andere bedieningselementen; een test meet elk gebruikt paar van kleuren, licht en donker), en status nooit alleen met kleur: groen en grijs in de kalender hebben ook een tekst voor de schermlezer, de mededeling een woord, een fout een rode rand én tekst. Het streven is WCAG 2.1 AA; er is geen wettelijke plicht.

### 14.4 Taal en notaties
De schermen zijn Nederlands. De teksten staan per onderdeel op één plek, zodat later een andere taal kan worden toegevoegd (16). Tijden staan altijd in 24 uur (`HH:mm`).

### 14.5 Beveiliging
- Alleen https. Elke wijzigende aanvraag wordt gecontroleerd op herkomst, en de pagina's laden alleen eigen scripts en stijlen (TO 13).
- Limieten per gebruiker en per adres tegen een op hol geslagen script; achter een ZTNA-firewall delen alle gebruikers één adres, daarom zijn de limieten per adres ruim en zijn er limieten per gebruiker (TO 13.3).
- De link in de uitnodiging bevat geen token; hij opent alleen de app, achter SSO.
- Geheimen (het clientgeheim van SSO, het applicatiewachtwoord van TOPdesk) worden versleuteld bewaard, nooit teruggetoond en nooit gelogd.
- Een verzoek is hooguit 2 MB; inloggen hooguit 4 KB.

### 14.6 Geen internet nodig
De app werkt op een server zonder internet. Lettertypen, scripts, stijlen en iconen worden meegeleverd; er is geen telemetrie, licentiecontrole of automatische update. Alleen verbindingen met de interne aanbieder van SSO en Exchange, plus de TOPdesk-API van de organisatie (ook in de cloud, poort 443 naar alleen die host), zijn nodig. De app werkt zonder TOPdesk. Koppelingen die een beheerder zelf in een tekst zet, zijn inhoud: de app heeft ze niet nodig. De verbindingen en poorten staan in `docs/NETWERKBENODIGHEDEN.md`.

### 14.7 Updates
Na een update van de app gebruikt de browser bij het volgende bezoek vanzelf de nieuwe schermen; de cache legen is niet nodig. Een update neemt eerst een kopie van de database. Hoe een update gaat, staat in de handleiding installatie.

### 14.8 Achtergrondtaken
De agenda, de herinneringen, het dagrapport, de e-mails, de campagnes, de back-up en de opschoontaak lopen ook als niemand de site gebruikt. De app draait daarom altijd (in IIS met *AlwaysRunning*). Een back-up, de opschoontaak en een ronde e-mails lopen nooit tegelijk. Het overzicht staat in TO 11.

### 14.9 Bewaking
- `https://[hostnaam]/health` geeft zonder account alleen `ok` of `fout` (de database of de datamap is niet beschikbaar), voor een bewakingssysteem.
- Ernstige problemen komen als vaste meldingen met een nummer in het Windows-logboek *Toepassing*, bron *DeskSlot*, zodat de serverbewaking van de organisatie kan alarmeren: bijvoorbeeld een mislukte back-up of opschoontaak, een database die niet beschikbaar is, afspraken die al uren op Exchange wachten, een herinnering, dagrapport of campagne zonder Send As, en een storing van TOPdesk. Een probleem wordt gemeld bij het begin en elke 4 uur zolang het duurt; als het over is, volgt een herstelmelding. Zonder persoonsgegevens. De lijst met nummers staat in TO 14.6 en de handleiding inrichting en overdracht.
- Een storing van TOPdesk kan ook per e-mail (10.2).
- **Logging:** fouten, aanroepen naar Exchange en TOPdesk en boekingen worden gelogd, zonder wachtwoorden, tokens of geheimen.

---

## 15. Huisstijl en herbruikbaarheid

### 15.1 Visuele stijl
- Een rustige, overzichtelijke opmaak met **blauw als hoofdkleur**, veel wit, duidelijke koppen en grote, goed aanklikbare onderdelen. De tegels in de dienstkeuze volgen dezelfde stijl.
- De stijl in woorden, zodat hij te volgen is zonder een website te raadplegen. De waarden staan in één bestand met design tokens (`tokens.css`), met een eigen set voor de donkere weergave:
  - **Hoofdkleur** blauw `#0b4a8f` voor knoppen, koppen en de kopbalk, met de tint `#e6eef9` voor geselecteerde en lichte vlakken; witte tekst op blauw.
  - **Achtergrond en vlakken:** pagina `#f4f7fb`, kaarten en tegels wit, randen `#cfd9e6`, de onderrand van een veld donkerder `#7f8a9b`; tekst `#1b2430`, gedempte tekst `#556070`.
  - **Status, nooit alleen met kleur:** beschikbaar groen `#1f7a3d` op `#dcf2e4`; niet beschikbaar de gedempte tekst `#556070` op grijs `#eceff3`; fout rood `#a4262c` op `#fde7e9`; waarschuwing `#7a4b00` op `#fff4e0` met rand `#d9780f`. De mededeling heeft drie niveaus (blauw, oranje `#f5a524` met donkere tekst, rood), elk met minstens 4,5:1 contrast.
  - **Lettertype:** het systeemlettertype (Segoe UI, anders Helvetica Neue of Arial); geen webfonts. De PDF's gebruiken het meegeleverde Liberation Sans.
  - **Vorm:** afgeronde hoeken van 10 pixels, ruime witruimte, grote aanklikbare tegels met een icoon uit de vaste bibliotheek, knoppen met ruime binnenmarge en een duidelijke focusrand.
  - **Afdrukken:** de PDF's en de afdrukweergave zijn leesbaar in zwart-wit; afdrukken vanuit een donkere weergave gebruikt de lichte waarden.
- Het icoon in de tabbalk van de browser komt uit dezelfde bibliotheek en kleuren, licht en donker.
- De kleuren en het lettertype zijn een tijdelijke invulling tot de opdrachtgever de echte huisstijl aanlevert; dan veranderen alleen de waarden in `tokens.css`. Het logo levert de opdrachtgever aan; er wordt geen logo nagetekend. In de PDF's kan het nu al (11.2).

### 15.2 Reproduceerbaarheid
- Eén stylesheet met design tokens; iconen en afbeeldingen als bestanden in het project.
- Geautomatiseerde tests voor de regels van de beschikbaarheid, de toegang, de rechten en de schermen.
- De afbeeldingen in de handleidingen worden met voorbeeldgegevens gemaakt en zijn met één opdracht opnieuw te maken.
- De code in Git is leidend.

### 15.3 Herbruikbaarheid voor andere organisaties
Een andere organisatie kan de app zonder codewijziging gebruiken.
- **In het beheerportaal:** organisatienaam, webadres, tijdzone, logo in de PDF's, teksten van de startpagina en de mededeling, de regels en diensten, de SSO-koppeling met de claimnamen, de agendakoppeling, TOPdesk en alle teksten van de e-mails.
- **De aanbieder van SSO** is vrij (elke aanbieder van OpenID Connect), de rollen staan in de app.
- **TOPdesk** is optioneel.
- **Bewust vast:** de agendakoppeling via EWS voor Exchange on-premises. Die zit in de app achter een eigen onderdeel, zodat een andere koppeling (Microsoft Graph voor Exchange Online) later kan.

---

## 16. Nog niet gebouwd

- **Een andere schermtaal.** De teksten komen in taalbestanden, eerst met de gebruikerspagina in het Engels, daarna het beheer; later eventueel een taal per gebruiker.
- **Lokaal gebruikersbeheer in het portaal:** lokale accounts aanmaken, wijzigen, blokkeren en verwijderen, een tijdelijk wachtwoord bij een reset, een lokaal account met de rol Baliemedewerker, tweestapsverificatie (TOTP) en een waarschuwing bij lokale accounts die lang niet zijn gebruikt. Nu maakt alleen `--create-admin` een lokaal account, altijd beheerder.
- **Lokaal inloggen helemaal uitzetten** voor organisaties die alleen SSO willen.
- **Een tweede factor** voor baliemedewerkers en beheerders via SSO, anders dan wat de aanbieder zelf afdwingt.
- **Verplaatsen door de balie** (annuleren door de balie kan wel).
- **Blokkades uit de balie-agenda:** de balie sluit een dag of dagdeel met een agenda-item, en de app leest dat en noemt geboekte afspraken in die periode als conflict; ook een dagelijkse controle op afspraken die iemand rechtstreeks in Exchange heeft verwijderd.
- **Exchange Online** via Microsoft Graph.
- **Een dashboard** met aantallen per dag en de bezetting, en een statusblok met de back-up, Exchange, SSO en de opschoontaak; een regel over de status in het dagrapport.
- **"Nog niet ingepland"** in *Bezetting en voortgang*: wie volgens TOPdesk nog een afspraak moet maken.
- **Capaciteitsgroepen:** meer dan één tafel, elk met eigen plekken.
- **Een knop Afspraak wijzigen** op het bevestigingsscherm.
- **Een geplande wissel van de startpagina** ("vanaf datum").
- **Openingstijden per weekdag** en instelbare werkdagen.
- **Eigen iconen uploaden** (alleen SVG, opgeschoond) en een logo in de e-mails en op de gebruikerspagina.
- **Een begeleide eerste start** in de app voor een nieuwe organisatie.
- **De diagnosepagina voor claims** voor beheerders, tijdelijk en uitdrukkelijk aan te zetten.
- **Zoeken op jaar** in het blok Niet actief van Diensten, als dat in de praktijk nodig wordt.
- **Een export en verwijdering per persoon** (12.5).
- **Ondersteuning voor SQL Server** naast SQLite, als een organisatie erom vraagt.
