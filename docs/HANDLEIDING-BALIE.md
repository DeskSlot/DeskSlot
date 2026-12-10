# Handleiding balie

**Stand:** 8 december 2026, versie 0.2.0. **Voor wie:** baliemedewerkers die de afspraken van een dag afhandelen. **Duur:** ongeveer een half uur lezen; daarna gebruik je hem als naslag.

**De naam van de app.** In deze handleiding heet de app DeskSlot. Je organisatie kan een andere naam gebruiken.

**Wat je na afloop kunt:** de afspraken van een dag bekijken, aanwezigheid vastleggen, gebruikers opnieuw uitnodigen, afspraken annuleren, de PDF en de rapporten maken, en weten wat je doet als de app of de agenda niet werkt.

De app inrichten staat in de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md). Het dagelijks beheer (diensten, regels, gebruikers) staat in de [Handleiding functioneel beheer](HANDLEIDING-FUNCTIONEEL-BEHEER.md).

## Gegevens die je nodig hebt

| Plaatshouder | Wat | Voorbeeld | Jouw waarde |
|---|---|---|---|
| `<hostnaam>` | De vaste naam van de app | `deskslot.example.nl` | |
| Je account | Je eigen account voor SSO (zoals voor je mail) | `j.devries` | |
| `<beheerder>` | De functioneel beheerder van de app | Team applicatiebeheer | |
| `<balie-adres>` | Het interne adres waar de PDF heen kan | `balie@example.nl` | |

## 1. Aanmelden

**Wie:** Baliemedewerker.

1. Open `https://<hostnaam>/admin/` in de browser.
2. Klik **Aanmelden met SSO** en meld je aan met je eigen account.
   Verwacht: de pagina **Afspraken** opent. Het menu links toont alleen **Afspraken** en **Rapporten**.
3. Klaar? Klik rechtsboven **Uitloggen**.

![Het inlogscherm van het beheer met de knop Aanmelden met SSO bovenaan en daaronder het formulier voor een lokaal account](images/desk-login-1366-light.png)

Het formulier onder de knop is de noodtoegang van de beheerder. Je hebt het als baliemedewerker niet nodig.

**Gaat het mis?**
- *Je ziet "Je bent met SSO aangemeld, maar hebt nu geen rechten".* Je hebt nog geen rol, of je werkt niet vanaf een toegestaan netwerk. Vraag `<beheerder>` om de rol Baliemedewerker, of werk vanaf je werkplek op kantoor.
- *Na een tijd niets doen zie je weer het inlogscherm.* Na 30 minuten zonder klikken vervallen je rechten. Klik opnieuw **Aanmelden met SSO**.

## 2. De afspraken van een dag

**Wie:** Baliemedewerker.

De pagina **Afspraken** toont alle afspraken van één dag, van vroeg naar laat.

1. Kies de dag. Gebruik in de werkbalk **Vandaag**, **Morgen** of **Volgende werkdag**, of kies een dag bij **Datum**.
2. Wil je alleen een paar diensten zien? Vink ze aan bij **Diensten**. Geen vinkje betekent: alle diensten.
   Verwacht: boven de lijst staat de dag met het aantal afspraken, en daaronder het aantal per dienst.

![De pagina Afspraken met de werkbalk, de keuze van de dag en de diensten, en de eerste afspraken van de dag](images/desk-day-1366-light.png)

Per afspraak zie je de tijd, de naam, de organisatie, de dienst, de status en de knoppen voor de aanwezigheid. Gebruikt de Servicedesk het TOPdesk-filter, dan staat er ook een kolom *Middelen*: de apparaten waarvoor de afspraak is, met hun Middel-ID (bijvoorbeeld *Laptop W22001*). Leg die apparaten klaar of controleer ze bij de balie. Meer gegevens van de gebruiker toont de app niet.

- *nog niet in de agenda* bij een afspraak: de afspraak staat in de app, maar nog niet in de agenda van de balie-postbus. Dat komt vanzelf. Staat er *niet in de agenda: versturen mislukt*, meld het dan aan `<beheerder>`.
- *De balie is gesloten* boven de lijst: op die dag is de balie dicht. Staan er toch afspraken, dan heeft de beheerder de dag gesloten nadat ze waren geboekt. Overleg met `<beheerder>` of je ze annuleert (hoofdstuk 5).
- Bovenaan staat soms een regel over eerdere dagen zonder registratie. Klik op de dag en leg de aanwezigheid alsnog vast (hoofdstuk 3).
- Geannuleerde afspraken staan niet in de lijst. Wat de balie heeft geannuleerd, staat onderaan (hoofdstuk 5).

## 3. Aanwezigheid vastleggen

**Wie:** Baliemedewerker.

Je legt per afspraak vast of de gebruiker is gekomen. Dat kan pas vanaf het begin van de afspraak. Daarvoor staat er *Vanaf het begin van de afspraak* bij de afspraak.

1. Komt de gebruiker? Klik **Verschenen** in de rij van die afspraak.
2. Komt de gebruiker niet? Klik **Niet verschenen**. De app vraagt dan of je opnieuw wilt uitnodigen (hoofdstuk 4).
3. Verkeerd geklikt? Klik **Terugzetten**. De afspraak staat dan weer op *Geboekt*.
4. Zijn alle gebruikers tot nu toe gekomen? Klik in de werkbalk **Alles verschenen** en bevestig met **Op Verschenen zetten**.
   Verwacht: alle afspraken die zijn begonnen en nog op *Geboekt* stonden, staan op *Verschenen*. Afspraken die je al had vastgelegd, veranderen niet.

**Niet geregistreerd.** Een afspraak die voorbij is zonder registratie, krijgt soms de status *Niet geregistreerd*. Dat gebeurt als de gebruiker daarna een nieuwe afspraak voor dezelfde dienst maakt. Weet je nog wat er gebeurde? Klik dan alsnog **Verschenen** of **Niet verschenen**.

**Niet verschijnen heeft geen gevolgen.** Een gebruiker die niet kwam, mag altijd opnieuw een afspraak maken. De app houdt alleen bij hoe vaak het gebeurde.

## 4. Opnieuw uitnodigen

**Wie:** Baliemedewerker.

Na **Niet verschenen** vraagt de app of je de gebruiker opnieuw wilt uitnodigen.

![De dialoog Opnieuw uitnodigen met de knoppen Uitnodigen en Niet uitnodigen](images/desk-noshow-1366-light.png)

1. Klik **Uitnodigen**. De gebruiker krijgt een e-mail vanuit de balie-postbus met een link om zelf een nieuwe afspraak te maken. De mail noemt alleen de dienst en de datum.
   Verwacht: in de rij staat *Uitnodiging wacht op versturen*, en kort daarna *Uitgenodigd op* met de datum en de tijd.
2. Klik **Niet uitnodigen** als je dat niet wilt. Later kan het alsnog met de knop **Opnieuw uitnodigen** in de rij.
3. Staat er *Uitnodiging mislukt*? Klik **Opnieuw proberen**. Lukt het weer niet, meld het dan aan `<beheerder>`.

Je kunt per afspraak maar één keer uitnodigen. Komt de vraag niet? Dan is de e-mail niet ingesteld. Onder de lijst staat waarom. Meld het aan `<beheerder>`.

## 5. Annuleren door de balie

**Wie:** Baliemedewerker.

Je kunt een afspraak annuleren die nog niet is begonnen en op *Geboekt* staat. Dat is bijvoorbeeld nodig als de balie onverwacht dicht is. De wijzigtermijn voor gebruikers geldt niet voor de balie.

### Eén afspraak

1. Klik **Annuleren** in de rij van de afspraak.
2. Typ de **Reden**. Die is verplicht, hooguit 200 tekens. Schrijf geen namen of andere persoonsgegevens: de gebruiker leest de reden in de e-mail.
3. Klik **Afspraak annuleren**. Twijfel je, klik dan **Niet annuleren**.

![De dialoog Afspraak annuleren met het veld voor de reden en de knoppen Afspraak annuleren en Niet annuleren](images/desk-cancel-1366-light.png)

### Alle afspraken van een dag

1. Kies de dag. Heb je diensten aangevinkt, dan annuleer je alleen de afspraken van die diensten.
2. Klik in de werkbalk **Alle afspraken van deze dag annuleren**.
3. Typ één reden voor alle afspraken. Op een gesloten dag staat er al *De balie is op deze dag gesloten.* in.
4. Klik de knop met het aantal, bijvoorbeeld *12 afspraken annuleren*.

**Wat de gebruiker krijgt:** een afzegging in de agenda en, als de e-mail aan staat, een e-mail met de reden en een link om een nieuwe afspraak te maken. Annuleren kun je niet terugdraaien. De gebruiker maakt zelf een nieuwe afspraak.

**Geannuleerd door de balie.** Onder de lijst staat een blok met de afspraken die de balie die dag heeft geannuleerd, met de reden en de stand van de e-mail. Staat er *E-mail mislukt*, klik dan **Opnieuw proberen**.

## 6. De PDF en Nu mailen

**Wie:** Baliemedewerker.

### De PDF Afspraken per dag

1. Kies de dag (en eventueel de diensten).
2. Klik in de werkbalk **PDF maken**.
   Verwacht: de browser downloadt `afspraken-<datum>.pdf`.

De PDF heeft twee delen: per dienst de afspraken op tijd (met de kolom *Middelen* als een afspraak van die dag middelen heeft), met een leeg vakje *Aanwezig* om op papier af te vinken, en een raster met de tijden en de diensten. In het raster staat de naam bij de begintijd; zolang de afspraak duurt, staat in de rijen eronder een pijl (↓) met de naam, cursief op een lichte achtergrond. Die plek is dan dus bezet. Een lege cel betekent dat daar niemand zit. De app bewaart de PDF niet. Het bestand bevat namen: gooi het weg als je het niet meer nodig hebt.

### Nu mailen

1. Kies de dag.
2. Klik op **Nu mailen** onder de keuze van de diensten. Er komt een veld bij.
3. Vul bij **E-mailadres** één intern adres in, bijvoorbeeld `<balie-adres>`.
4. Klik de knop **Nu mailen**.
   Verwacht: de PDF van die dag (alle diensten) komt als bijlage vanuit de balie-postbus. Is de dag gesloten of leeg, dan zegt de e-mail dat.

Alleen adressen van de eigen organisatie werken. Een ander adres weigert de app met een melding.

## 7. Rapporten

**Wie:** Baliemedewerker.

Op de pagina **Rapporten** maak je overzichten als PDF. Elk rapport komt vers uit de app en wordt niet bewaard.

![De pagina Rapporten met het weekoverzicht en de keuze van de week, en het rapport Bezetting en voortgang met de periode](images/desk-reports-1366-light.png)

| Rapport | Wat erin staat | Wat je kiest |
|---|---|---|
| Weekoverzicht | Per dag het aantal afspraken per dienst en hoe vol de balie is (in procenten) | **Vorige week**, **Deze week** of **Volgende week** |
| Bezetting en voortgang | Per dienst hoeveel afspraken geboekt, verschenen, niet verschenen, geannuleerd (door de gebruiker of door de balie) en verzet zijn | **Van** en **Tot en met** |
| Niet verschenen | Wie niet kwam, hoe vaak, of er een uitnodiging is gestuurd en of er een nieuwe afspraak is | **Van** en **Tot en met** |
| Conflicten | Afspraken die nog komen maar niet meer passen: op een gesloten dag, in een pauze of met te weinig plekken | Niets |

1. Kies de week of de periode.
2. Klik **PDF maken** bij het rapport.
   Verwacht: de browser downloadt de PDF.

**Gaat het mis?** Ligt *Tot en met* vóór *Van*, dan zegt de app dat. Een lijst heeft hooguit 1.000 regels; kies anders een kortere periode.

Staat er iets in het rapport **Conflicten**? Meld het aan `<beheerder>`. Die beslist of de afspraken blijven of dat je ze annuleert.

## 8. De noodprocedure

**Wie:** Baliemedewerker, met `<beheerder>`.

Spreek met `<beheerder>` af wie wat doet. Vul de namen hieronder in.

| Rol | Naam en telefoon |
|---|---|
| `<beheerder>` | |
| Wie de server beheert | |

### Elke werkdag

Zorg dat je de lijst van de volgende werkdag op papier hebt. Maak aan het eind van de dag de PDF van **Volgende werkdag** (hoofdstuk 6) en druk hem af. Komt het dagrapport per e-mail? Druk dan die bijlage af.

### De app werkt niet

De pagina opent niet of geeft een fout.

1. Werk met de papieren lijst van vandaag. Vink de aanwezigheid af in het vakje *Aanwezig*.
2. Bel `<beheerder>`.
3. Werkt de app weer? Leg de aanwezigheid alsnog vast (hoofdstuk 3). De regel over eerdere dagen zonder registratie helpt je daarbij.

### De agenda of de e-mail werkt niet

Afspraken staan op *nog niet in de agenda*, of uitnodigingen komen niet aan.

- De afspraken staan wel in de app. Werk gewoon met de pagina **Afspraken**.
- De app stuurt de afspraken en e-mails later alsnog. Er gaat niets verloren.
- Duurt het langer dan een paar uur? Meld het aan `<beheerder>`.

### Aanmelden met SSO lukt niet

- Je kunt het beheer dan niet in. Werk met de papieren lijst.
- Bel `<beheerder>`. Die heeft een noodtoegang en kan de PDF voor je maken.

## 9. Uitnodigingscampagnes: wat de balie merkt

Met een uitnodigingscampagne stuurt de beheerder iedereen die volgens TOPdesk een apparaat heeft dat aan vervanging toe is, een mail met een link om zelf een tijd te kiezen. De balie stelt niets in; dit merk je ervan:

- **Drukte in golven.** De mails gaan uit op vaste verzenddagen, verspreid over een venster in de ochtend. Een paar dagen na elke verzenddag komen er meer afspraken. Na een herinnering gebeurt dat opnieuw.
- **De kolom Middelen en "Neem mee".** Bij een afspraak uit een campagne staan op de pagina Afspraken (en in de PDF) de apparaten met hun Middel-ID. De gebruiker zag bij het boeken *Neem mee: …* met dezelfde apparaten. Controleer bij de balie of hij die bij zich heeft.
- **Is deze mail echt?** De mail komt van de balie-postbus en heeft een gewone link naar de app (het bekende interne adres). Hij vraagt nooit om een wachtwoord; aanmelden gaat zoals altijd. Twijfelt iemand, dan kan hij ook zelf naar de app gaan en de tegel kiezen.
- **De link werkt niet op de telefoon.** Is de app niet vanaf een telefoon bereikbaar, dan opent de gebruiker de link op zijn laptop of pc.
- **Boeken na de uiterste datum is normaal.** Na de uiterste datum gaan er geen mails meer uit, maar boeken blijft gewoon mogelijk.
- **Annuleren door de balie brengt de herinneringen terug.** Annuleer je een afspraak uit een campagne, dan krijgt de gebruiker weer herinneringen, zolang het maximum aantal herinneringen en de uiterste datum dat toelaten. Zeg dat erbij als je hem spreekt.
- **Niet verschijnen heeft geen gevolgen voor de campagne.** De afspraak blijft voor de campagne gewoon geboekt: de gebruiker krijgt geen herinneringen van de campagne meer en wordt niet opnieuw uitgenodigd door de campagne. Wil je dat hij een nieuwe afspraak maakt, gebruik dan *Opnieuw uitnodigen* (kopje *4. Opnieuw uitnodigen*). Boekt hij opnieuw, dan gaat dat gewoon.
- **"Ik kreeg geen mail" of "ik viel af".** Wie een mail krijgt, wie afvalt en waarom, ziet alleen de beheerder (pagina Campagnes). Verwijs de gebruiker naar `<beheerder>`. Hij kan wel altijd zelf een afspraak maken als hij de tegel ziet.

## 10. Wat de balie niet kan

Voor deze dingen ga je naar `<beheerder>`.

| Wat | Waarom of hoe |
|---|---|
| Een afspraak verplaatsen | Kan niet door de balie. De gebruiker wijzigt de afspraak zelf, of je annuleert en de gebruiker boekt opnieuw |
| Een dag sluiten of het aantal plekken wijzigen | Alleen de beheerder (pagina Regels en capaciteit). De balie kan wel alle afspraken van een dag annuleren |
| Iemand toegang geven tot een dienst | De beheerder maakt een persoonlijke uitzondering |
| Een gebruiker ziet de dienst voor zijn apparaat niet | Met het TOPdesk-filter ziet een gebruiker alleen de diensten die bij zijn apparaten in TOPdesk passen. De beheerder kijkt het na met Test een gebruiker (pagina TOPdesk) en corrigeert TOPdesk of de dienst, of maakt een persoonlijke uitzondering |
| Een afspraak maken namens een gebruiker | Kan niet. De gebruiker boekt zelf; je kunt wel opnieuw uitnodigen |
| Een export naar Excel of CSV | Alleen de beheerder (pagina Overzicht en export) |
| Gebruikers, rollen, diensten, teksten | Alleen de beheerder |

## Meer weten

- Het dagelijks beheer: de [Handleiding functioneel beheer](HANDLEIDING-FUNCTIONEEL-BEHEER.md), ook de uitnodigingscampagnes (kopje *3g. Uitnodigingscampagnes*).
- Het inrichten van de app: de [Handleiding inrichting en overdracht](HANDLEIDING-INRICHTING-EN-OVERDRACHT.md).
