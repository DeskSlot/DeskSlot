using System.Globalization;
using System.Text;

namespace DeskSlot.Core;

/// <summary>
/// The data inventory: which personal data the app keeps, for what, who sees it, for how
/// long and how it is cleaned up. The single source for the admin page (/api/admin/privacy) and for the generated
/// document docs/GEGEVENSOVERZICHT.md (tools/MakePdf). The test DataInventoryTests compares the tables and columns with
/// the EF model, so a new table or column fails until it is listed here. Texts are Dutch (screen texts) and
/// in one place; {Name} placeholders are filled from the settings (InventoryValues).
/// </summary>
public static class DataInventory
{
    // ---------- texts ----------

    public const string Title = "Gegevensoverzicht";
    public const string Subtitle = "Verwerking van persoonsgegevens door het reserveringssysteem";

    public static readonly string[] Intro =
    {
        "Dit overzicht beschrijft per verwerking welke persoonsgegevens de applicatie verwerkt, van welke betrokkenen, voor welk doel, wie ze binnen de applicatie kan inzien, aan welke ontvangers buiten de applicatie ze worden verstrekt, hoe lang ze worden bewaard en hoe ze worden verwijderd of geanonimiseerd. Het is opgesteld uit de werking van de software en bedoeld als feitelijke bron voor de functionaris gegevensbescherming (FG) en het verwerkingsregister van de organisatie.",
        "Het overzicht is geen juridisch advies. De rechtsgrond, de rolverdeling (verwerkingsverantwoordelijke en verwerker), de opname in het verwerkingsregister en de afweging over een DPIA zijn aan de organisatie (zie het blok \"Door de organisatie in te vullen\").",
        "Rollen in de applicatie: Gebruiker (wie een afspraak boekt), Baliemedewerker (Desk) en Beheerder (Admin). Een gebruiker die zich met SSO aanmeldt, heeft altijd de rol Gebruiker, tenzij een beheerder in de applicatie een andere rol toekent; rollen komen nooit uit het token van de aanbieder."
    };

    public const string DocumentNote = "Dit document is gegenereerd uit de broncode en toont de standaardwaarden van de instellingen. De pagina Gegevensoverzicht in het beheer (alleen voor beheerders) toont dezelfde inhoud met de waarden die de beheerder op dat moment heeft ingesteld. Wijzig dit bestand niet met de hand: het wordt opnieuw gemaakt met `dotnet run --project tools/MakePdf`.";

    public const string RetentionDefaultNote = "De bewaartermijn is standaard 12 maanden, instelbaar van 3 tot en met 60 maanden; een andere termijn dan 12 maanden is een bewuste keuze van de organisatie.";

    // ---------- the processing activities ----------

    public static readonly IReadOnlyList<Processing> Processings = new[]
    {
        new Processing("reserveringen", "Afspraken (reserveringen)",
            Data: "Per afspraak: de gebruikerssleutel (de interne gebruikers-id; in Development voor een testgebruiker de testnaam), naam, e-mailadres en organisatie zoals bekend op het moment van boeken, de dienst, begin- en eindtijd, de status (geboekt, verschenen, niet verschenen, geannuleerd, niet geregistreerd), bij een geannuleerde afspraak wie annuleerde (de gebruiker, de balie, of de gebruiker door te verzetten), het moment van aanmaken en van de laatste wijziging, en de hash van een wijzigtoken (de wijzig-link per e-mail is nog niet gebouwd). Met het TOPdesk-filter aan bovendien de middelen waarvoor de dienst bij het boeken paste, als Soort en Middel-ID (bijvoorbeeld Laptop W22001), zonder aanschafdatum of andere velden; bij verzetten neemt de nieuwe afspraak ze over. Geen telefoonnummer, geen afdeling en geen vrije tekst.",
            Subjects: "Gebruikers die een afspraak boeken.",
            Purpose: "Plannen en uitvoeren van afspraken bij de balie tijdens vervangingsacties: de capaciteit bewaken, één actieve afspraak per gebruiker per dienst afdwingen, het dagoverzicht en de PDF voor de balie, en de afspraak in de agenda van de balie (zie \"Agendakoppeling\").",
            Source: "De gegevens van de gebruiker op het moment van boeken; die komen uit de SSO-aanmelding (zie \"Gebruikers\").",
            VisibleTo: "Gebruiker: alleen de eigen afspraken die nog niet voorbij zijn, en de middelen op de bevestiging, in de afspraak en in de herinnering (de invulplaats middelen in de tekst). Baliemedewerker: per dag naam, organisatie, dienst, tijd, status en de middelen (pagina Afspraken en de PDF \"Afspraken per dag\"); zet vanaf het begin van een afspraak de status op verschenen of niet verschenen, of terug (aanwezigheid; geen nieuw gegeven, alleen de status, met een auditregel met alleen de id, de oude en de nieuwe status en wie). Beheerder: hetzelfde, en daarnaast namen in de impactmelding bij een wijziging van de toegangsregels (datum, tijd, naam) en in de lijst met problemen van de agendakoppeling.",
            Recipients: "Exchange (de agenda van de balie), alleen als de agendakoppeling aan staat; nu: {CalendarLink}. Zie \"Agendakoppeling\".",
            Retention: "Tot {RetentionMonths} maanden na het einde van de afspraak; daarna geanonimiseerd. Dat geldt voor alle statussen, ook voor geannuleerde afspraken.",
            Cleanup: "Opschoontaak voor de bewaartermijn: naam, e-mailadres, organisatie, gebruikerssleutel en de middelen worden leeg en het wijzigtoken wordt een willekeurige waarde; dienst, datum, tijdvak, status en wie annuleerde (de gebruiker, de balie, of verzet) blijven staan voor de tellingen per dienst en dag. Een verstreken afspraak die nog op \"geboekt\" stond, wordt daarbij eerst \"niet geregistreerd\". Automatisch opruimen: {RetentionAuto}. Daarnaast verwijdert een beheerder een dienst die niet actief is en geen toekomstige afspraken heeft, dan worden alle afspraken van die dienst uit het verleden helemaal verwijderd (niet geanonimiseerd), met hun rijen van de agenda-koppeling, herinneringen, uitnodigingen en holds, en met de toegangsregels en persoonlijke uitzonderingen van de dienst; vooraf toont het scherm de aantallen en herinnert het eraan eerst te exporteren. Eén auditregel met alleen de naam van de dienst en aantallen. Afspraken in de Exchange-agenda blijven staan; back-ups worden niet aangepast.",
            Basis: "Reservation (Models.cs), BookingService (ook de aanwezigheid, AttendanceRules in Attendance.cs), RetentionService, DeskApi en DayOverviewStore.",
            Storage: new[] { new StoredColumns("Reservations", "Id", "Sam", "Name", "Email", "Organization", "ServiceId", "StartUtc", "EndUtc", "Status", "CancelledBy", "TokenHash", "Assets", "CreatedUtc", "ModifiedUtc") }),

        new Processing("holds", "Tijdelijke reserveringen (holds)",
            Data: "De gebruikerssleutel, de dienst, het tijdvak, het moment waarop de hold verloopt en, bij verzetten, de id van de afspraak die wordt vervangen.",
            Subjects: "Gebruikers die een afspraak boeken of verzetten.",
            Purpose: "Een tijdvak kort vasthouden ({HoldMinutes} minuten) terwijl de gebruiker de samenvatting bekijkt, zodat niemand anders het intussen boekt.",
            Source: "De boekstappen van de gebruiker.",
            VisibleTo: "Niemand in een scherm; alleen de gebruiker zelf ziet de samenvatting van het vastgehouden tijdvak.",
            Recipients: "Geen.",
            Retention: "Tot het boeken, tot een volgende hold van dezelfde gebruiker, of tot het verlopen.",
            Cleanup: "Verwijderd bij het boeken; bij elke nieuwe hold worden de eigen eerdere hold en alle verlopen holds verwijderd; de opschoontaak verwijdert ook alle verlopen holds.",
            Basis: "Hold (Models.cs), BookingService.HoldAsync en BookAsync, RetentionService.",
            Storage: new[] { new StoredColumns("Holds", "Id", "Sam", "ServiceId", "StartUtc", "EndUtc", "ExpiresUtc", "ReplaceReservationId") }),

        new Processing("gebruikers", "Gebruikers via SSO en gekoppelde identiteiten",
            Data: "Per gebruiker: een interne gebruikers-id, de weergavenaam, het laatst bekende e-mailadres, de organisatie en de afdeling (als de aanbieder die levert), optioneel een leesbare gebruikersnaam (alleen voor weergave) en de voornaam (alleen voor de aanhef in de e-mails; de voornaam staat ook al in de weergavenaam), de rol in de applicatie, of de gebruiker is geblokkeerd, en het moment van de eerste en de laatste aanmelding. Per gekoppelde identiteit: de aanbieder (de uitgever van het token) en de waarde van de sleutelclaim (in deze omgeving de objectGUID, als ondoorzichtige tekst) met het moment van koppelen. Geen SID, UPN of andere claims.",
            Subjects: "Gebruikers die zich met SSO aanmelden, ook als ze niets boeken; baliemedewerkers en beheerders die via SSO werken.",
            Purpose: "Een gebruiker herkennen bij elke aanmelding, de rol en een blokkade toepassen, de toegang per dienst beoordelen (organisatie en afdeling), naam, e-mailadres en organisatie bij een afspraak vastleggen, en de aanhef in de e-mails maken (voornaam).",
            Source: "De claims in het id_token van de SSO-aanbieder (ADFS of Entra ID), bij elke aanmelding bijgewerkt; de rol en de blokkade door een beheerder.",
            VisibleTo: "Beheerder: pagina Gebruikers (zoeken op naam, gebruikersnaam, e-mailadres, organisatie, afdeling en de interne id; de interne id staat alleen in het paneel van een gebruiker), op de pagina Auditlog en in de export ervan de gebruikersnaam (anders de naam) met het begin van de interne id bij een regel over die gebruiker (rol, blokkeren, aangemaakt, geweigerd), \"Test deze gebruiker\" bij de toegangsregels en het zoeken van een persoon bij de persoonlijke uitzonderingen. De gebruiker ziet de eigen naam in de kop van de pagina.",
            Recipients: "Geen. De gegevens komen van de SSO-aanbieder; de applicatie stuurt ze niet terug.",
            Retention: "Zolang de gebruiker zich binnen {RetentionMonths} maanden heeft aangemeld; daarna verwijderd als aan alle voorwaarden is voldaan.",
            Cleanup: "Opschoontaak voor de bewaartermijn verwijdert een gebruiker met de gekoppelde identiteiten alleen als: de rol Gebruiker (nooit Baliemedewerker of Beheerder), niet geblokkeerd, geen persoonlijke uitzondering, geen afspraak die nog niet is geanonimiseerd (een afspraak die nog moet komen of binnen de termijn is afgelopen, met elke status), en de laatste aanmelding (anders de eerste) langer dan de termijn geleden. Bij een volgende aanmelding ontstaat een nieuwe gebruiker met een nieuwe interne id. Automatisch opruimen: {RetentionAuto}. Een beheerder kan een gebruiker blokkeren, niet verwijderen.",
            Basis: "AppUser en UserIdentity (AppUsers.cs), SsoUsers, OidcClaimMap, UsersApi, RetentionSelection.",
            Storage: new[]
            {
                new StoredColumns("Users", "Id", "DisplayName", "Email", "Organization", "Department", "Username", "GivenName", "Role", "FirstLoginUtc", "LastLoginUtc", "Blocked"),
                new StoredColumns("UserIdentities", "Id", "UserId", "Provider", "Value", "CreatedUtc")
            }),

        new Processing("people", "Opgeslagen e-mailadressen (People)",
            Data: "Per gebruikerssleutel het laatst bekende e-mailadres en het moment waarop de adreslijst van Exchange voor dat adres voor het laatst antwoordde.",
            Subjects: "Gebruikers die zich hebben aangemeld of een afspraak hebben.",
            Purpose: "Het actuele adres voor de uitnodiging in de agenda: vlak voor het aanmaken van een afspraak in Exchange wordt het adres opgezocht in de adreslijst; zonder resultaat geldt het laatst bekende adres.",
            Source: "Het e-mailadres uit de SSO-aanmelding, en het antwoord van de adreslijst van Exchange.",
            VisibleTo: "Niemand in een scherm.",
            Recipients: "Exchange: het e-mailadres wordt naar de adreslijst gestuurd om het actuele adres op te zoeken (alleen met de agendakoppeling aan; nu: {CalendarLink}).",
            Retention: "Zolang het adres binnen {RetentionMonths} maanden is gebruikt: een afspraak die binnen de termijn is geëindigd of nog komt, een aanmelding of een opzoeking in de adreslijst.",
            Cleanup: "Opschoontaak voor de bewaartermijn verwijdert rijen die langer dan de termijn niet zijn gebruikt. Automatisch opruimen: {RetentionAuto}.",
            Basis: "Person (AddressDirectory.cs), PeopleStore, CalendarOutbox, EwsAddressDirectory, RetentionSelection.",
            Storage: new[] { new StoredColumns("People", "Sam", "Email", "CheckedUtc") }),

        new Processing("agenda", "Agendakoppeling: rijen van de agenda-koppeling (CalendarSync) en afspraken in de Exchange-agenda",
            Data: "In de applicatie, per afspraak: de stand van het versturen, versies en pogingen, de id van het agenda-item in Exchange, het e-mailadres waarmee de deelnemer is uitgenodigd, een eventuele foutcode met een vaste Nederlandse reden van de applicatie (nooit de tekst van Exchange, Windows of het netwerk, die een hostnaam, IP-adres of e-mailadres kan bevatten; die staat alleen in het log, zie \"Logregels\") en een opmerking voor de beheerder. In Exchange, in de agenda van de balie-postbus: een agenda-item met als onderwerp de dienst en de naam van de gebruiker, in de tekst (opgemaakte tekst uit het sjabloon van de dienst of de standaardtekst) de aanhef (met de voornaam, of anders uit de naam), naam, dienst, datum, tijd, de instructies van de dienst en een gewone link naar de app (zonder code of persoonsgegevens), en de gebruiker als deelnemer met naam en e-mailadres; de gebruiker krijgt een uitnodiging.",
            Subjects: "Gebruikers met een afspraak.",
            Purpose: "De afspraak in de agenda van de balie zetten en de gebruiker uitnodigen, ook bij verzetten en annuleren; betrouwbaar versturen met herhaalpogingen (outbox).",
            Source: "De afspraak en het adres uit \"Opgeslagen e-mailadressen\".",
            VisibleTo: "Beheerder: tab Agenda en e-mail (aantallen, mislukte afspraken met naam, dienst, tijd en reden, opmerkingen). In Exchange: wie toegang heeft tot de balie-postbus (de baliemedewerkers, buiten de applicatie geregeld), en de gebruiker zelf in de eigen agenda.",
            Recipients: "Exchange (on-premises, via EWS) van de eigen organisatie, alleen met de agendakoppeling aan; nu: {CalendarLink}. Via de uitnodiging de postbus van de gebruiker, ook bij een andere organisatie als het domein bij de toegestane ontvangstdomeinen staat.",
            Retention: "In de applicatie: zoals de afspraak ({RetentionMonths} maanden na het einde); een rij die nog moet worden verstuurd, blijft staan. In Exchange: de applicatie verwijdert een agenda-item alleen bij het annuleren van de afspraak (naar Verwijderde items van de balie-postbus); verder geldt het bewaarbeleid van de organisatie voor de postbussen.",
            Cleanup: "Opschoontaak voor de bewaartermijn verwijdert de afgehandelde rijen (verstuurd, mislukt of niet nodig) van afspraken die worden geanonimiseerd; rijen die nog wachten, blijven staan en worden apart geteld. De opschoontaak verandert niets in Exchange. Automatisch opruimen: {RetentionAuto}.",
            Basis: "CalendarSync en CalendarAppointment.Build (Calendar.cs), AppointmentHtml (AppointmentHtml.cs), CalendarOutbox, EwsCalendarService, CalendarApi, RetentionService.",
            Storage: new[] { new StoredColumns("CalendarSync", "ReservationId", "State", "DesiredVersion", "SyncedVersion", "ExternalId", "ExternalVersion", "Attempts", "FirstFailureUtc", "NextAttemptUtc", "LockedUntilUtc", "LastErrorCode", "LastErrorText", "Warning", "AttendeeEmail", "UpdatedUtc") }),

        new Processing("herinneringen", "Herinneringsmail",
            Data: "In de applicatie, per afspraak die een herinnering krijgt: alleen de verzendstatus (wacht, verstuurd, mislukt of overgeslagen), het geplande moment, het aantal pogingen, de id van een concept in de balie-postbus, een foutcode en een vaste Nederlandse reden van de applicatie (nooit een naam, e-mailadres of tekst van Exchange) en het moment van versturen; geen persoonsgegevens. In de e-mail aan de gebruiker: de aanhef (met de voornaam, of anders uit de naam), naam, dienst, dag, tijd, de instructies van de dienst en een gewone link naar de app (zonder code of persoonsgegevens).",
            Subjects: "Gebruikers met een afspraak bij een dienst met een herinnering.",
            Purpose: "De gebruiker een paar dagen vooraf aan de afspraak herinneren, zodat minder mensen niet verschijnen.",
            Source: "De afspraak, de dienst en het adres uit \"Opgeslagen e-mailadressen\" (opgezocht in de adreslijst van Exchange, zoals bij de uitnodiging).",
            VisibleTo: "Beheerder: tabblad Herinneringen op de pagina Agenda en e-mail (aantallen, en bij een mislukte herinnering dag, tijd, dienst en reden; geen namen of adressen).",
            Recipients: "Exchange (on-premises, via EWS) van de eigen organisatie, alleen met de agendakoppeling en de herinneringen aan; nu: {CalendarLink}. De e-mail gaat vanuit de balie-postbus naar het eigen adres van de gebruiker (alleen in de toegestane ontvangstdomeinen), zonder Cc, Bcc of bijlagen; er blijft geen kopie in Verzonden items van de balie-postbus.",
            Retention: "In de applicatie: de verzendstatus blijft bij de afspraak staan (geen persoonsgegevens). De applicatie bewaart de e-mail zelf niet; in Exchange geldt het bewaarbeleid van de organisatie (de postbus van de gebruiker, en de logboeken van de berichtentracering).",
            Cleanup: "Geen: de rij bevat geen persoonsgegevens. Een concept dat niet meer wordt verstuurd, verwijdert de applicatie uit de balie-postbus.",
            Basis: "Reminder, ReminderRules en ReminderMail (Reminders.cs), ReminderService, EwsMailService.",
            Storage: new[] { new StoredColumns("Reminders", "ReservationId", "State", "PlannedUtc", "Attempts", "FirstFailureUtc", "NextAttemptUtc", "LockedUntilUtc", "LastErrorCode", "LastErrorText", "DraftId", "SentUtc", "UpdatedUtc") }),

        new Processing("uitnodigingen", "Opnieuw uitnodigen na niet verschijnen",
            Data: "In de applicatie, per afspraak met de status niet verschenen die de balie opnieuw uitnodigt: alleen de verzendstatus (wacht, verstuurd, mislukt of overgeslagen), het moment van de vraag, het aantal pogingen, de id van een concept in de balie-postbus, een foutcode en een vaste Nederlandse reden van de applicatie (nooit een naam, e-mailadres of tekst van Exchange) en het moment van versturen; geen persoonsgegevens. In de e-mail aan de gebruiker: de aanhef (met de voornaam, of anders uit de naam), naam, de dienst en de datum van de gemiste afspraak en een gewone link naar de app; geen tijd en niets over eerdere gemiste afspraken.",
            Subjects: "Gebruikers die niet op hun afspraak zijn verschenen en die de balie opnieuw uitnodigt.",
            Purpose: "De gebruiker uitnodigen een nieuwe afspraak te maken; alleen een uitnodiging, geen sanctie.",
            Source: "De afspraak, de dienst en het adres uit \"Opgeslagen e-mailadressen\" (opgezocht in de adreslijst van Exchange, zoals bij de herinnering).",
            VisibleTo: "Baliemedewerker en beheerder: per afspraak op de pagina Afspraken of er een uitnodiging wacht, is verstuurd (met datum en tijd), mislukt of is overgeslagen, met de reden. Beheerder: de tekst van de uitnodiging op de pagina Agenda en e-mail, tabblad Opnieuw uitnodigen.",
            Recipients: "Exchange (on-premises, via EWS) van de eigen organisatie, als de EWS-URL, de balie-postbus en het webadres van de app zijn ingevuld; nu: {CalendarLink}. De e-mail gaat vanuit de balie-postbus naar het eigen adres van de gebruiker (alleen in de toegestane ontvangstdomeinen), zonder Cc, Bcc of bijlagen; er blijft geen kopie in Verzonden items van de balie-postbus.",
            Retention: "In de applicatie: de verzendstatus blijft bij de afspraak staan (geen persoonsgegevens); hooguit één uitnodiging per afspraak. De applicatie bewaart de e-mail zelf niet; in Exchange geldt het bewaarbeleid van de organisatie.",
            Cleanup: "Geen: de rij bevat geen persoonsgegevens. Een concept dat niet meer wordt verstuurd, verwijdert de applicatie uit de balie-postbus.",
            Basis: "Invitation, InvitationRules en InvitationMail (Invitations.cs), InvitationService, EwsMailService, DeskApi.",
            Storage: new[] { new StoredColumns("Invitations", "ReservationId", "State", "RequestedUtc", "Attempts", "FirstFailureUtc", "NextAttemptUtc", "LockedUntilUtc", "LastErrorCode", "LastErrorText", "DraftId", "SentUtc", "UpdatedUtc") }),

        new Processing("annuleren-balie", "Annuleren door de balie",
            Data: "In de applicatie, per afspraak die een baliemedewerker of beheerder annuleert: de reden die de balie heeft getypt (platte tekst, hooguit 200 tekens; de hint vraagt geen namen of persoonsgegevens, maar het is vrije tekst), het moment van annuleren, de verzendstatus van de e-mail (wacht, verstuurd, mislukt of overgeslagen), het aantal pogingen, de id van een concept in de balie-postbus, een foutcode en een vaste Nederlandse reden van de applicatie (nooit een naam, e-mailadres of tekst van Exchange) en het moment van versturen. In de e-mail aan de gebruiker: de aanhef (met de voornaam, of anders uit de naam), naam, de dienst, de datum en tijd van de afspraak, de reden en een gewone link naar de app.",
            Subjects: "Gebruikers van wie de balie een afspraak annuleert; de baliemedewerker of beheerder die annuleert (alleen in de auditlog).",
            Purpose: "De gebruiker laten weten dat de balie de afspraak heeft geannuleerd en waarom, zodat die een nieuwe afspraak kan maken (bijvoorbeeld als de balie op die dag gesloten is).",
            Source: "De baliemedewerker of beheerder (de reden), de afspraak, de dienst en het adres uit \"Opgeslagen e-mailadressen\" (opgezocht in de adreslijst van Exchange, zoals bij de herinnering).",
            VisibleTo: "Baliemedewerker en beheerder: op de pagina Afspraken, onder Geannuleerd door de balie, per afspraak van die dag de tijd, dienst, naam, organisatie, reden en de stand van de e-mail. Beheerder: de schakelaar en de tekst van de e-mail op de pagina Agenda en e-mail, tabblad Annuleren door de balie. De auditlog noemt alleen de id's van de afspraken en wat er met de e-mail gebeurt, nooit de reden.",
            Recipients: "Exchange (on-premises, via EWS) van de eigen organisatie, als de e-mail bij annuleren aan staat en de EWS-URL en de balie-postbus zijn ingevuld; nu: {CalendarLink}. De e-mail gaat vanuit de balie-postbus naar het eigen adres van de gebruiker (alleen in de toegestane ontvangstdomeinen), zonder Cc, Bcc of bijlagen; er blijft geen kopie in Verzonden items van de balie-postbus. Met de agendakoppeling aan krijgt de gebruiker daarnaast de afzegging van de afspraak in de agenda.",
            Retention: "In de applicatie: zolang de afspraak bestaat; hooguit één e-mail per afspraak. De applicatie bewaart de e-mail zelf niet; in Exchange geldt het bewaarbeleid van de organisatie.",
            Cleanup: "De opschoontaak verwijdert de rij met de reden zodra de afspraak wordt geanonimiseerd ({RetentionMonths} maanden na het einde van de afspraak); verwijderen van de dienst verwijdert hem ook. Een concept dat niet meer wordt verstuurd, verwijdert de applicatie uit de balie-postbus.",
            Basis: "DeskCancellation, CancellationRules en CancellationMail (Cancellations.cs), BookingService.CancelByDeskAsync, CancellationService, EwsMailService, DeskApi, RetentionService.",
            Storage: new[] { new StoredColumns("DeskCancellations", "ReservationId", "Reason", "RequestedUtc", "State", "Attempts", "FirstFailureUtc", "NextAttemptUtc", "LockedUntilUtc", "LastErrorCode", "LastErrorText", "DraftId", "SentUtc", "UpdatedUtc") }),

        new Processing("uitzonderingen", "Persoonlijke uitzonderingen",
            Data: "Per dienst en persoon: de koppeling met een gebruiker (interne id) of een getypt e-mailadres, de soort (altijd toelaten of altijd weigeren), een verplichte opmerking van de beheerder (hooguit 200 tekens, vrije tekst), een optionele einddatum, wie de uitzondering heeft gemaakt en wanneer, en of het verlopen al in de auditlog staat.",
            Subjects: "Gebruikers voor wie een beheerder een uitzondering op de toegangsregels van een dienst maakt; de beheerder die de uitzondering maakt.",
            Purpose: "Toegang tot een dienst toestaan of weigeren voor één persoon, los van de regels op organisatie en afdeling.",
            Source: "De beheerder; een getypt adres wordt gekoppeld bij de eerste aanmelding met precies dat adres uit de SSO-aanbieder.",
            VisibleTo: "Beheerder: blok Persoonlijke uitzonderingen op het dienstscherm (naam, e-mailadres, organisatie, soort, opmerking, einddatum, gemaakt door).",
            Recipients: "Geen.",
            Retention: "Tot een beheerder de uitzondering verwijdert; een verlopen uitzondering blijft staan (gemarkeerd als verlopen).",
            Cleanup: "Geen automatische verwijdering; de opschoontaak raakt uitzonderingen bewust niet (het zijn toegangsregels, geen historie). Een gebruiker met een uitzondering wordt door de opschoontaak niet verwijderd. De uitzonderingen van een dienst verdwijnen met de dienst als een beheerder die verwijdert.",
            Basis: "PersonalAccess (PersonalAccess.cs), PersonalAccessStore, ServiceAccessApi.",
            Storage: new[] { new StoredColumns("PersonalAccess", "Id", "ServiceId", "UserId", "Email", "PersonKey", "Kind", "Remark", "EndDate", "CreatedBy", "CreatedUtc", "ExpiryLogged") }),

        new Processing("auditlog", "Auditlog",
            Data: "Per regel: het moment, wie (de naam van een lokaal account, \"sso:\" met de gebruikersnaam of interne id van een SSO-gebruiker met rechten, of een vaste sleutel die op de pagina Auditlog als \"systeem\", \"SSO\", \"opdrachtregel\" of \"onbekend\" wordt getoond), de handeling als vaste sleutel (bijvoorbeeld login.failed) en de details als gegevens (JSON); de Nederlandse tekst maakt de applicatie pas bij het tonen, en de details bevatten dezelfde gegevens als de tekst die vroeger werd opgeslagen. Oudere regels staan nog als Nederlandse tekst en worden zo getoond. In de details kunnen staan: de gebruikersnaam die bij een mislukte lokale inlogpoging is getypt, IP-adressen (bij te veel inlogpogingen en bij een sessie die eindigt omdat het adres buiten de toegestane ranges valt), interne gebruikers-ids (aangemaakt, aangemeld met SSO met de rol Baliemedewerker of Beheerder, met de rol en of de rechten vanaf dat adres gelden maar zonder het adres zelf, rol gewijzigd, geblokkeerd), een organisatienaam (aanmelding geweigerd), de gebruikersnaam of het e-mailadres bij een persoonlijke uitzondering (nooit de opmerking), de id van een afspraak en de vorige reden als vaste zin (opnieuw proberen), en aantallen zonder namen (rapport gemaakt, opschoontaak, verstreken afspraken).",
            Subjects: "Beheerders en baliemedewerkers; gebruikers die zich aanmelden of over wie een beheerder iets wijzigt; iedereen die een lokale inlogpoging doet.",
            Purpose: "Verantwoording en beveiliging: vastleggen wie wat heeft gewijzigd in het beheer, aanmeldingen en geweigerde aanmeldingen, het maken van rapporten en de uitkomst van achtergrondtaken.",
            Source: "De applicatie zelf.",
            VisibleTo: "Beheerder: pagina Auditlog, alle regels van de bewaartermijn, met filters op periode, soort, wie en een zoekterm (zoekterm en naam alleen in de body van het verzoek, nooit in het adres). Bij een regel over één afspraak toont de pagina ook de dienst, de datum en de tijd van die afspraak (geen naam), bij meer afspraken op één dag die dag met het aantal, zolang de afspraken bestaan; bij een regel over een gebruiker de gebruikersnaam (anders de naam) met het begin van de interne id, zolang de gebruiker bestaat. Die gegevens komen bij het tonen uit de afspraken en de gebruikers; in de auditlog zelf verandert niets.",
            Recipients: "Een exportbestand (CSV of Excel) dat de beheerder zelf downloadt: precies de regels van de selectie, met dezelfde kolommen als de pagina, dus ook namen van beheerders en baliemedewerkers, getypte gebruikersnamen en IP-adressen; hooguit 50.000 regels. De applicatie bewaart het bestand niet; wat ermee gebeurt, is aan de organisatie. Elke export staat zelf in de auditlog (periode, soorten, aantal en formaat; nooit de zoekterm of de naam waarop is gefilterd).",
            Retention: "{AuditMonths} maanden (een eigen termijn, los van die van de afspraken).",
            Cleanup: "Opschoontaak voor de bewaartermijn verwijdert regels ouder dan de termijn van de auditlog. Automatisch opruimen: {RetentionAuto}. Pogingen zonder geldig account worden begrensd: hooguit 20 regels per minuut, de rest als aantal.",
            Basis: "AuditEntry (Models.cs), AuditEvent, AuditKeys en AuditTexts (AuditTexts*.cs), AuditView, AuditWho, Audit.Add en alle aanroepen daarvan, LocalAccounts, SsoUsers, PersonalAccessStore, RetentionService; doorzoeken en exporteren: AuditSearchRules (AuditSearch.cs), AuditLogStore, AuditLogApi.",
            Storage: new[] { new StoredColumns("AuditLog", "Id", "WhenUtc", "Who", "Action", "Details") }),

        new Processing("lokaal", "Lokale accounts (noodtoegang)",
            Data: "Gebruikersnaam, weergavenaam, e-mailadres (als ingevuld), rol, het wachtwoord als hash (PBKDF2-SHA256, 600.000 iteraties, eigen salt; nooit leesbaar), of het account actief is, of het wachtwoord moet worden gewijzigd, het aantal mislukte pogingen, een blokkade tot een moment, de laatste aanmelding en een willekeurige beveiligingsstempel (geen persoonsgegeven; een nieuwe waarde bij een ander wachtwoord, een andere rol of een andere status beëindigt lopende sessies). De kolom voor een TOTP-geheim bestaat, maar TOTP is niet gebouwd en de kolom wordt niet gevuld.",
            Subjects: "Beheerders (en later baliemedewerkers) met een lokaal account; hooguit 10.",
            Purpose: "Eerste inrichting en noodtoegang tot het beheer als SSO niet beschikbaar is.",
            Source: "Het commando --create-admin op de server (de beheerder kiest het wachtwoord) en de applicatie (pogingen, blokkade, laatste aanmelding).",
            VisibleTo: "Niemand in een scherm; een lokaal account ziet de eigen naam in de kop van het beheer.",
            Recipients: "Geen.",
            Retention: "Zolang het account bestaat.",
            Cleanup: "Geen automatische verwijdering; de opschoontaak raakt lokale accounts nooit. Een scherm om lokale accounts te beheren is nog niet gebouwd.",
            Basis: "LocalUser (Models.cs), LocalAccounts, PasswordHasher, CommandLine.",
            Storage: new[] { new StoredColumns("LocalUsers", "Id", "Username", "DisplayName", "Email", "Role", "PasswordHash", "Active", "MustChangePassword", "FailedCount", "LockedUntilUtc", "LastLoginUtc", "TotpSecret", "SecurityStamp") }),

        new Processing("instellingen", "Instellingen en de uitkomst van taken",
            Data: "Overwegend configuratie zonder persoonsgegevens. Wel: de naam van de beheerder die de opschoontaak het laatst met \"Nu uitvoeren\" startte (of \"systeem\"); de tekst van de startpagina met tien vorige versies (vrije tekst van de beheerder); de mededeling voor bezoekers (platte tekst van de beheerder met niveau en periode; zolang hij actief is leesbaar voor iedereen die de site bereikt, ook zonder aanmelding; het veld zegt: geen namen of persoonsgegevens); de lijst met toegestane organisaties (organisatienamen, geen personen); de ontvangers van het dagrapport per e-mail en van de meldingen per e-mail (interne e-mailadressen); het logo van de organisatie voor de PDF's (een afbeelding, geen persoonsgegeven). Het SSO-clientgeheim staat versleuteld in deze tabel en is geen persoonsgegeven. Voor de TOPdesk-koppeling: het adres van TOPdesk en de loginnaam van het API-account (een account, geen persoon), en het applicatiewachtwoord van dat account, versleuteld, nooit teruggetoond en nooit gelogd.",
            Subjects: "Beheerders.",
            Purpose: "De werking van de applicatie instellen en de laatste uitkomst van de back-up en de opschoontaak tonen.",
            Source: "De beheerder en de achtergrondtaken.",
            VisibleTo: "Beheerder: de pagina's Instellingen, Startpagina, Gebruikers, SSO, TOPdesk en Agenda en e-mail.",
            Recipients: "Geen.",
            Retention: "Tot de volgende wijziging (de startpagina: de huidige tekst en tien vorige versies).",
            Cleanup: "Overschreven bij een volgende wijziging of run.",
            Basis: "Setting (Models.cs), RetentionSettings (retentionStatus), StartPageSettings, AnnouncementSettings, AccessSettings, SsoSettings, TopdeskSettings, DayReportSettings, AlertSettings, LogoSettings.",
            Storage: new[] { new StoredColumns("Settings", "Key", "Value") }),

        new Processing("sessies", "Sessies en cookies",
            Data: "sp_user (sessie na SSO): de interne gebruikers-id, het moment van aanmelden, een sessie-id en, als afmelden bij de aanbieder aan staat, het id_token van de aanbieder (met de claims die de aanbieder daarin zet). sp_admin (lokale beheersessie): gebruikersnaam, rol, weergavenaam, bron en moment van inloggen. sp_sso: alleen in Development, voor de diagnosepagina /dev/claims: alle claims uit het id_token van de laatste aanmelding (geeft geen toegang); buiten Development wordt deze cookie niet gezet. sp_signedout: alleen de uitkomst van het afmelden. Tijdens het aanmelden kortstondig de correlation- en nonce-cookies van OpenID Connect. In Development ook dev_sam, dev_org en dev_dept voor testgebruikers.",
            Subjects: "Gebruikers, baliemedewerkers en beheerders die de applicatie gebruiken.",
            Purpose: "Aangemeld blijven tussen verzoeken, de sessieduur en rechten bewaken, en afmelden bij de aanbieder mogelijk maken.",
            Source: "De aanmelding (SSO of lokaal).",
            VisibleTo: "Niemand: de cookies zijn versleuteld en ondertekend met de Data Protection-sleutels van de server en alleen voor de browser van de gebruiker; ze staan niet in de database.",
            Recipients: "De SSO-aanbieder krijgt bij afmelden het eigen id_token terug als id_token_hint (alleen met \"Ook afmelden bij de aanbieder\" aan). Dat gebeurt volgens OpenID Connect in het adres (querystring) van de doorverwijzing naar de aanbieder, dus het kan in de logbestanden van de aanbieder en in de geschiedenis van de browser staan; de applicatie kan dat niet in de body zetten zonder de werking bij de aanbieder te veranderen.",
            Retention: "sp_user: tot het sluiten van de browser en uiterlijk {SessionHours} uur na het aanmelden; rechten (Baliemedewerker, Beheerder) uiterlijk {PrivilegedHours} uur na het aanmelden en na {IdleMinutes} minuten zonder verzoek. sp_admin: 30 minuten zonder gebruik, uiterlijk 8 uur na het inloggen. sp_sso (alleen in Development): uiterlijk 1 uur.",
            Cleanup: "Verlopen in de browser en worden bij Afmelden gewist. De sleutels in data\\keys worden door ASP.NET Core vervangen (standaard elke 90 dagen) en niet opgeruimd.",
            Basis: "UserSession, LocalAuth, Sso, SsoSignOut, SessionLimit, Program.cs (cookie-instellingen), KeyStorage.",
            Storage: Array.Empty<StoredColumns>()),

        new Processing("claims", "Claims uit de SSO-aanmelding",
            Data: "Bewaard in Users (en UserIdentities): de sleutelclaim, e-mail, naam en, als ingesteld, organisatie, afdeling, gebruikersnaam en voornaam, volgens de claimtoewijzing op de pagina SSO, tabblad Claims. Alleen tijdelijk gelezen: alle andere claims in het id_token (zoals uitgever, ontvanger, geldigheid en wat de aanbieder verder meestuurt); die worden buiten Development niet bewaard, behalve versleuteld als id_token in sp_user zolang afmelden bij de aanbieder aan staat (zie \"Sessies en cookies\"); in Development staan ze ook in de cookie sp_sso (uiterlijk 1 uur). De applicatie vraagt geen gegevens op bij het userinfo-eindpunt.",
            Subjects: "Gebruikers die zich met SSO aanmelden.",
            Purpose: "Herkennen, aanmelden en de toegang bepalen.",
            Source: "Het id_token van de SSO-aanbieder (OpenID Connect, code flow).",
            VisibleTo: "In Development de diagnosepagina /dev/claims voor de aangemelde persoon zelf; buiten Development niemand.",
            Recipients: "Geen; de inhoud van het token bepaalt de aanbieder (de claimregels in ADFS of de app-registratie in Entra ID).",
            Retention: "Zie \"Gebruikers\" en \"Sessies en cookies\".",
            Cleanup: "Zie \"Gebruikers\" en \"Sessies en cookies\".",
            Basis: "OidcClaimMap (Oidc.cs), Sso.SignInUserAsync, SsoUsers.SignInAsync.",
            Storage: Array.Empty<StoredColumns>()),

        new Processing("logs", "Logbestanden en het Windows-logboek",
            Data: "Logregels van de applicatie: waarschuwingen en fouten in het Windows-logboek Toepassing (bron .NET Runtime en, bij een startfout, IIS AspNetCore Module V2), en alle regels in het stdout-log als de organisatie dat aanzet (standaard uit). Daarin kunnen staan: de id van een afspraak met een foutcode, de ruwe fouttekst van Exchange, Windows of het netwerk bij een mislukte aanroep van EWS of een mislukte TLS-controle (die een hostnaam, IP-adres of e-mailadres kan bevatten; alleen hier, nooit in de database, de auditlog of het scherm), mappen, bestandsnamen en de naam van het account van de app pool, en bij CSP-meldingen alleen regel, host en pagina. Daarnaast schrijft de applicatie vaste meldingen in het Windows-logboek Toepassing onder de bron DeskSlot: 1001 back-up mislukt na de herhaalpogingen, 1002 opschoontaak mislukt, 1003 database of datamap niet beschikbaar, 1004 agendakoppeling werkt al langer dan 4 uur niet, 1005 herinneringen wachten omdat Send As ontbreekt, 1006 en 1007 het dagrapport per e-mail, 1008 TOPdesk geeft geen bruikbaar antwoord, 1100 de app is gestart, 1900 herstel; met alleen de soort fout, aantallen, duur, versie en commit, nooit namen, e-mailadressen, afspraken of de tekst van een fout (OperationalEvents.Message laat al het andere weg). De applicatie logt geen IP-adressen, geen verzoeken en geen databaseopdrachten. Buiten de applicatie: de logbestanden van IIS (standaard aan) bevatten per verzoek onder meer het IP-adres, het adres van het verzoek (pad en querystring) en de browser. Zoekteksten (zoeken op naam op de pagina Gebruikers, bij \"Test deze gebruiker\" en bij de persoonlijke uitzonderingen) staan in de body van het verzoek, niet in het adres. In adressen staan alleen: de interne gebruikers-id bij het wijzigen van een rol en bij blokkeren en deblokkeren (een pseudonieme sleutel, geen naam), ids van afspraken en diensten, de willekeurige id van een voorbeeld van de afspraaktekst (zonder persoonsgegevens), en in Development de testnaam bij de testaanmelding. Een test (AddressParameterTests) bewaakt dat.",
            Subjects: "Gebruikers, baliemedewerkers en beheerders; bij IIS iedereen die de site bezoekt.",
            Purpose: "Storingen opsporen en de werking bewaken.",
            Source: "De applicatie en IIS.",
            VisibleTo: "Beheerders van de server (niet via de applicatie).",
            Recipients: "Geen vanuit de applicatie; de serverbewaking van de organisatie kan het Windows-logboek lezen.",
            Retention: "Volgens de instellingen van de server: het Windows-logboek en de IIS-logbestanden volgens het beleid van de organisatie; het stdout-log groeit zonder grens zolang het aan staat.",
            Cleanup: "Niet door de applicatie; door de beheerder van de server.",
            Basis: "Alle aanroepen van ILogger (onder meer CalendarOutbox, EwsClient, NetworkProbes, BackupService, CspReportApi, RateLimits), appsettings.json (logniveaus), web.config; de vaste meldingen: OperationalEvents, ProblemTracker en WindowsEventLog; adressen: UsersApi en ServiceAccessApi (zoeken in de body), AddressParameterTests.",
            Storage: Array.Empty<StoredColumns>()),

        new Processing("topdesk", "Middelen uit TOPdesk (het filter op de tegels)",
            Data: "Alleen als het TOPdesk-filter aan staat: bij het aanmelden met SSO en bij het tonen van de tegels vraagt de app TOPdesk naar de persoon met de gebruikersnaam van de gebruiker (het veld Inlognaam netwerk) en naar de middelen van die persoon, alleen van de Soorten (sjablonen) van de diensten: per middel de Middel-ID, het sjabloon en de aanschafdatum. De id van de persoon in TOPdesk gebruikt de app alleen voor het tweede verzoek. Op de samenvatting ziet de gebruiker de Middel-ID's en de aanschafdatum van de middelen waarvoor de dienst past. Bij het boeken bewaart de app die middelen als Soort en Middel-ID bij de afspraak (zie \"Afspraken (reserveringen)\"); de aanschafdatum niet. Met \"Test een gebruiker\" (pagina TOPdesk, tabblad Filter) ziet een beheerder de middelen en tegels van een ingevulde gebruikersnaam; de auditregel noemt wie testte en de gebruikersnaam, zonder middelen of uitkomst.",
            Subjects: "Gebruikers die zich met SSO aanmelden (met een gebruikersnaam), en de gebruikersnamen waarop een beheerder test.",
            Purpose: "Alleen de tegels tonen van de diensten die bij de apparaten van de gebruiker passen; TOPdesk bepaalt de relevantie, niet de toegang.",
            Source: "De REST API van TOPdesk (alleen lezen), met het API-account van de pagina TOPdesk.",
            VisibleTo: "De gebruiker zelf (de samenvatting); de beheerder bij Test een gebruiker.",
            Recipients: "TOPdesk krijgt de gebruikersnaam in het verzoek (in de querystring naar TOPdesk; niet in de logregels van de app).",
            Retention: "Alleen in het geheugen, hooguit 10 minuten per gebruiker (interne id); een mislukte uitkomst wordt niet onthouden. In de database alleen Soort en Middel-ID bij een geboekte afspraak (zie \"Afspraken (reserveringen)\").",
            Cleanup: "Automatisch na 10 minuten, en bij een herstart of recycle van de app pool.",
            Basis: "TopdeskClient, TopdeskLookups, AssetMatch, BookingService.GetFilteredTilesAsync, TopdeskApi (Test een gebruiker), Sso.SignInUserAsync.",
            Storage: Array.Empty<StoredColumns>()),

        new Processing("campagnes", "Uitnodigingscampagnes: de deelnemers",
            Data: "Per uitgenodigde van een gestarte campagne: de id van de persoon in TOPdesk, de gebruikersnaam (Inlognaam netwerk), de weergavenaam, het e-mailadres van de laatste mail, de dienst en de middelen van de uitnodiging (Soort en Middel-ID), de stand (wacht, uitgenodigd, geboekt, geboekt na de uiterste datum, afgevallen of mislukt) met de reden (een vaste code), het moment van toevoegen en van de laatste mail, het aantal herinneringen, en als de persoon boekt de interne id van de gebruiker en de reservering. Per mail (uitnodiging of herinnering): de soort, het nummer, de verzendstatus, het aantal pogingen, de id van een concept in de balie-postbus, een foutcode en een vaste Nederlandse reden van de applicatie (nooit een naam, e-mailadres of tekst van Exchange) en het moment van versturen. Niet bewaard: organisatie, afdeling en voornaam (alleen gelezen bij de selectie en de mail). In de mail: de aanhef (met de voornaam uit TOPdesk of de gebruiker, of anders uit de naam), de naam, de dienst, de middelen, de uiterste datum en een gewone link naar de kalender van de dienst, zonder token en zonder id van de campagne; geen leesbevestiging of pixel.",
            Subjects: "Mensen die volgens TOPdesk een middel hebben dat bij een dienst van de campagne past, ook als ze zich nog nooit hebben aangemeld bij de applicatie.",
            Purpose: "Iedereen die in aanmerking komt persoonlijk uitnodigen een afspraak te maken, herinneren zolang er geen afspraak is, en volgen wie boekt.",
            Source: "De REST API van TOPdesk (alleen lezen): bij Starten en bij Nieuwe deelnemers zoeken (en daarna Toevoegen) alle personen en middelen, en vlak vóór elke mail opnieuw die ene persoon en zijn middelen; de gebruikers van de applicatie (adres, organisatie en afdeling van de laatste aanmelding); een boeking of annulering in de applicatie.",
            VisibleTo: "Beheerder: op de pagina Campagnes de aantallen per stand en per reden, en op het tabblad Deelnemers per persoon de naam, gebruikersnaam, het e-mailadres, de dienst, de middelen, de stand met de reden, de datum van de uitnodiging en van de laatste mail en het aantal herinneringen (met een filter, ook op niet gereageerd, en zoeken in de tekst); bij Nieuwe deelnemers zoeken dezelfde gegevens van wie nieuw zou zijn (alleen in het geheugen, hooguit 10 minuten). Geen baliemedewerker. De auditlog noemt alleen de naam van de campagne en aantallen (bij een export ook de gekozen stand en of er gezocht is), nooit een naam, adres of zoekterm.",
            Recipients: "Exchange (on-premises, via EWS) van de eigen organisatie: de mail gaat vanuit de balie-postbus naar het adres van de deelnemer, alleen binnen de toegestane ontvangstdomeinen, zonder Cc, Bcc of bijlagen; er blijft geen kopie in Verzonden items van de balie-postbus. TOPdesk krijgt de gebruikersnaam in het verzoek van de controle vóór de mail. De beheerder kan de lijst van het tabblad Deelnemers exporteren naar Excel of CSV (dezelfde kolommen, hooguit 50.000 rijen, niet op de server bewaard): wat daarna met het bestand gebeurt, valt buiten de applicatie.",
            Retention: "Tot {CampaignMonths} maanden na het beëindigen van de campagne (instelbaar van 1 tot en met 12 maanden, nooit langer dan de bewaartermijn van de afspraken). Een campagne eindigt met Beëindigen, of vanzelf 30 dagen na de uiterste datum. Een beheerder kan een beëindigde campagne eerder verwijderen; de deelnemers en hun mails gaan dan direct mee.",
            Cleanup: "De opschoontaak verwijdert de deelnemers en hun mails van een campagne die langer dan de termijn is beëindigd; de campagne zelf blijft, zonder personen. Een beheerder kan een beëindigde campagne ook zelf verwijderen (Verwijderen op het tabblad Instellingen van de campagne, na het typen van de naam): de campagne, haar diensten, deelnemers en mails gaan in één keer weg, de afspraken blijven, en de auditregel noemt alleen de naam en de aantallen. Een concept dat niet meer wordt verstuurd, verwijdert de applicatie uit de balie-postbus.",
            Basis: "CampaignPerson, CampaignMail, CampaignSendRules en CampaignMailBuilder (CampaignSending.cs), CampaignPreviews (Starten), CampaignSender, CampaignTracking, CampaignApi, CampaignStore (een beëindigde campagne verwijderen), RetentionService.",
            Storage: new[]
            {
                new StoredColumns("CampaignPeople", "Id", "CampaignId", "TopdeskId", "Username", "UsernameKey", "DisplayName", "Email", "ServiceId", "Assets", "State", "AddedUtc",
                    "LastMailUtc", "RemindersSent", "UserId", "ReservationId", "Reason", "UpdatedUtc"),
                new StoredColumns("CampaignMails", "Id", "PersonId", "CampaignId", "Kind", "Number", "State", "CreatedUtc", "Attempts", "FirstFailureUtc", "NextAttemptUtc",
                    "LockedUntilUtc", "LastErrorCode", "LastErrorText", "DraftId", "SentUtc", "UpdatedUtc")
            }),

        new Processing("geheugen", "Tijdelijk in het geheugen",
            Data: "De tellers van de aanvraaglimieten per IP-adres, per gebruiker (interne id) en per beheerder (naam), elk voor een venster van een minuut; per IP-adres het moment van de laatste auditregel over te veel inlogpogingen (15 minuten); per sessie-id het moment van het laatste verzoek (voor de time-out van rechten bij SSO); de begrenzing van auditregels (alleen aantallen); CSP-meldingen (regel, host en pagina, geen persoonsgegevens).",
            Subjects: "Iedereen die de applicatie gebruikt of een inlogpoging doet.",
            Purpose: "Misbruik begrenzen (rate limiting), het aantal auditregels begrenzen en de time-out bij inactiviteit toepassen.",
            Source: "De verzoeken aan de applicatie.",
            VisibleTo: "Niemand.",
            Recipients: "Geen.",
            Retention: "Een minuut voor de tellers, 15 minuten voor de inlogpogingen; de activiteit per sessie tot de sessie verloopt; alles verdwijnt bij een herstart of recycle van de app pool.",
            Cleanup: "Automatisch door het verlopen van de vensters en bij een herstart.",
            Basis: "RateLimits, LocalAccounts (OncePerKey), AuditThrottle, SsoActivity, CspReportLog.",
            Storage: Array.Empty<StoredColumns>()),

        new Processing("rapporten", "Dagoverzicht en PDF-rapporten",
            Data: "\"Afspraken per dag\": per afspraak van één dag tijd, naam, organisatie, dienst en status, en of de afspraak nog niet in de agenda staat. Het rapport \"Niet verschenen\": per afspraak met die status datum, tijd, dienst, naam, organisatie, hoe vaak die persoon niet verscheen, of er een uitnodiging is verstuurd en of de persoon sindsdien een nieuwe afspraak heeft. Het rapport \"Conflicten\": per geboekte afspraak die niet meer bij de regels past datum, tijd, dienst, naam, organisatie en de reden. Het weekoverzicht en \"Bezetting en voortgang\" bevatten alleen aantallen. Nooit een e-mailadres of telefoonnummer. Een geanonimiseerde afspraak staat er als \"(geanonimiseerd)\".",
            Subjects: "Gebruikers met een afspraak.",
            Purpose: "De balie voorbereiden en de aanwezigheid op papier bijhouden; noodprocedure bij uitval; zien wie opnieuw uit te nodigen is en welke afspraken niet meer bij de regels passen.",
            Source: "De afspraken en uitnodigingen in de database, vers gelezen.",
            VisibleTo: "Baliemedewerker en beheerder (pagina Afspraken en pagina Rapporten). Het dagoverzicht alleen dagen tot een jaar terug; de rapporten wat de bewaartermijn nog bewaart.",
            Recipients: "Geen vanuit de applicatie, behalve het dagrapport per e-mail (zie daar). De PDF wordt gedownload door de baliemedewerker; afgedrukte en opgeslagen exemplaren vallen daarna onder de organisatie.",
            Retention: "De PDF wordt in het geheugen gemaakt, niet op de server bewaard en met Cache-Control: no-store verstuurd. In de auditlog alleen \"rapport gemaakt\" met het rapport, de datum of periode en het aantal, zonder namen.",
            Cleanup: "Niet van toepassing in de applicatie.",
            Basis: "DeskApi, ReportsApi, DayOverviewStore, PeriodReportStore, DayReportPdf, PeriodReportPdf.",
            Storage: Array.Empty<StoredColumns>()),

        new Processing("dagrapport", "Dagrapport per e-mail",
            Data: "In de e-mail: de PDF \"Afspraken per dag\" van één dag als bijlage (per afspraak tijd, naam, organisatie, dienst en status) en een korte tekst met de datum en het aantal afspraken. In de applicatie, per datum: alleen de verzendstatus (wacht, verstuurd, mislukt of niet verstuurd), het aantal ontvangers, het aantal pogingen, een foutcode en een vaste Nederlandse reden (nooit een adres, naam of tekst van Exchange; de kolom voor de id van een concept wordt niet meer gevuld) en het moment van versturen; geen persoonsgegevens. De adressen van de ontvangers staan bij de instellingen.",
            Subjects: "Gebruikers met een afspraak op die dag; de interne ontvangers van het dagrapport.",
            Purpose: "De balie of een coördinator elke werkdag de lijst van de volgende werkdag sturen, ook als noodprocedure bij uitval.",
            Source: "De afspraken in de database, vers gelezen op het moment van versturen; de ontvangers uit de instellingen.",
            VisibleTo: "Beheerder: tabblad Dagrapport op de pagina Agenda en e-mail (de ontvangers, de status van het laatste dagrapport met de reden). Baliemedewerker en beheerder: Nu mailen op de pagina Afspraken.",
            Recipients: "Exchange (on-premises, via EWS) van de eigen organisatie, als het dagrapport aan staat en de EWS-URL, de balie-postbus en het webadres van de app zijn ingevuld; nu: {CalendarLink}. De e-mail gaat vanuit de balie-postbus naar de ingestelde interne adressen (alleen in de toegestane ontvangstdomeinen), zonder Cc of Bcc; er blijft geen kopie in Verzonden items van de balie-postbus. Niets op een gesloten dag of een dag zonder afspraken. Met Nu mailen kiest een baliemedewerker of beheerder zelf één ontvanger binnen de toegestane ontvangstdomeinen, ook een adres dat niet bij de ingestelde ontvangers staat; de applicatie bewaart dat adres niet (de auditregel noemt geen adres). De balie kan de PDF ook zelf maken en doorsturen.",
            Retention: "In de applicatie: één rij per datum zonder persoonsgegevens. De applicatie bewaart de PDF en de e-mail niet; in Exchange geldt het bewaarbeleid van de organisatie (de postbussen van de ontvangers).",
            Cleanup: "Geen: de rijen bevatten geen persoonsgegevens. Het concept in de balie-postbus (met de PDF) verwijdert de applicatie meteen na een mislukte verzending; lukt dat niet, dan bij de volgende verzending zodra het ouder is dan tien minuten.",
            Basis: "DayReportSend, DayReportMailRules en DayReportMail (DayReportMail.cs), DayReportService, EwsMailService.",
            Storage: new[] { new StoredColumns("DayReports", "ReportDate", "State", "Recipients", "Attempts", "NextAttemptUtc", "LockedUntilUtc", "LastErrorCode", "LastErrorText", "DraftId", "CreatedUtc", "SentUtc", "UpdatedUtc") }),

        new Processing("meldingen", "Meldingen per e-mail",
            Data: "In de e-mail: alleen de soort storing (nu: TOPdesk geeft geen antwoord), sinds wanneer, de soort fout als vaste Nederlandse zin, het gevolg (met het aantal lopende uitnodigingscampagnes), bij herstel de duur, en een link naar het beheer; geen namen, gebruikersnamen of adressen van gebruikers. De adressen van de ontvangers staan bij de instellingen. In het geheugen (niet in de database): de laatste verstuurde melding met moment, soort en uitkomst, zonder adressen.",
            Subjects: "De interne ontvangers van de meldingen (beheerders of een functionele postbus).",
            Purpose: "Beheerders laten weten dat een koppeling een storing heeft, wanneer die voorbij is, en hoe lang hij duurde, ook als niemand naar het Windows-logboek of de pagina TOPdesk kijkt.",
            Source: "De meldingen van het Windows-logboek (hetzelfde moment), de instellingen (de ontvangers) en het aantal lopende campagnes in de database.",
            VisibleTo: "Beheerder: tabblad Meldingen op de pagina Agenda en e-mail (de ontvangers en de status).",
            Recipients: "Exchange (on-premises, via EWS) van de eigen organisatie, als de meldingen aan staan en de EWS-URL en de balie-postbus zijn ingevuld; nu: {CalendarLink}. De e-mail gaat vanuit de balie-postbus naar de ingestelde interne adressen (alleen in de toegestane ontvangstdomeinen), zonder Cc of Bcc; er blijft geen kopie in Verzonden items van de balie-postbus.",
            Retention: "De applicatie bewaart de e-mail niet; in Exchange geldt het bewaarbeleid van de organisatie. In de auditlog per melding alleen het nummer, de soort, het moment en het aantal ontvangers, nooit een adres.",
            Cleanup: "Niet van toepassing: de status staat alleen in het geheugen en begint na een herstart leeg.",
            Basis: "AlertOptions, AlertRules, AlertMail en AlertTexts (Alerts.cs), ProblemTracker en IOperationalEventObserver (OperationalEvents.cs), AlertSettings, AlertQueue, AlertService en AlertWorker (Data/Alerts), AlertApi, EwsMailService.",
            Storage: Array.Empty<StoredColumns>()),

        new Processing("boekingen", "Overzicht en export van afspraken (CSV en Excel)",
            Data: "Per afspraak: datum, tijd (lokale tijd), dienst, gebruikersnaam (uit de aanbieder, alleen als de claim is ingesteld), naam, e-mailadres (het laatst bekende, anders dat van de boeking), organisatie, status en het aantal afspraken van die persoon met de status niet verschenen (alleen geteld, zonder gevolgen), over elke gekozen periode. Een geanonimiseerde afspraak staat er als \"(geanonimiseerd)\", zonder gebruikersnaam, adres en organisatie.",
            Subjects: "Gebruikers met een afspraak in de gekozen periode.",
            Purpose: "Overzichten maken en vergelijken met lijsten van de organisatie (bijvoorbeeld uit TOPdesk, op gebruikersnaam of e-mailadres).",
            Source: "De afspraken, de opgeslagen e-mailadressen (People) en de gebruikers (Users) in de database, vers gelezen.",
            VisibleTo: "Alleen beheerders (pagina Overzicht en export); baliemedewerkers niet. Zoeken op naam, e-mailadres of gebruikersnaam gaat in de body van het verzoek, niet in het adres.",
            Recipients: "De export is een CSV- of Excel-bestand (.xlsx) op de computer van de beheerder, buiten de applicatie; de beheerder is verantwoordelijk voor dat bestand (waar het staat, wie het ziet en wanneer het weg moet).",
            Retention: "De applicatie bewaart niets van het overzicht of de export: het bestand wordt bij elke klik opnieuw gemaakt, met Cache-Control: no-store gestreamd en niet op de server opgeslagen. In de auditlog per export alleen wie, wanneer, de periode, de namen van diensten en statussen, of er een zoekterm was (zonder de term), het aantal rijen en het bestandsformaat. Het Excel-bestand wordt in het geheugen gemaakt en dan verstuurd.",
            Cleanup: "Niet van toepassing in de applicatie; een gedownload bestand ruimt de beheerder zelf op (ONDERHOUD-EN-BEVEILIGING).",
            Basis: "BookingsApi, BookingsStore, BookingRules, BookingTable, CsvWriter, XlsxWriter.",
            Storage: Array.Empty<StoredColumns>()),

        new Processing("backups", "Back-ups",
            Data: "Volledige kopieën van de database, met alle persoonsgegevens hierboven, ook gegevens die daarna in de database zijn geanonimiseerd of verwijderd: dagelijkse back-ups (app-daily-…), de kopie vóór een migratie (app-before-migration-…) en de kopie vóór een update (app-before-update-…, met -wal en -shm). Daarnaast de back-up van de server door de organisatie, met de mappen data (database, back-ups) en keys.",
            Subjects: "Alle betrokkenen hierboven.",
            Purpose: "Herstel na een storing, een mislukte update of verlies van de server.",
            Source: "De database.",
            VisibleTo: "Niemand via de applicatie: er is geen download; de beheerder ziet alleen bestandsnamen, grootte en datum. Beheerders van de server (de map backup heeft strenge rechten).",
            Recipients: "Geen vanuit de applicatie; de serverback-up valt onder de organisatie.",
            Retention: "Dagelijkse back-ups {DailyBackupDays} dagen (automatische back-up: {BackupAuto}); kopieën vóór een migratie of update {CopyBackupDays} dagen; de serverback-up volgens de organisatie (vaak langer). Een gegeven is pas helemaal weg na de bewaartermijn plus de termijn van de oudste kopie.",
            Cleanup: "De dagelijkse back-uptaak verwijdert na een geslaagde back-up kopieën ouder dan de termijn (alleen exacte namen; de nieuwste dagelijkse blijft altijd). De opschoontaak past back-ups bewust niet aan. De serverback-up ruimt de organisatie op.",
            Basis: "BackupService, BackupFiles, BackupSettings, DatabaseMigrator, Install-DeskSlot.ps1 (-Update).",
            Storage: Array.Empty<StoredColumns>())
    };

    /// <summary>Tables and columns that hold no personal data, with the reason (checked by DataInventoryTests).</summary>
    public static readonly IReadOnlyList<NoPersonalData> WithoutPersonalData = new[]
    {
        new NoPersonalData(new StoredColumns("Services", "Id", "Name", "Subtitle", "Icon", "Description", "Instructions", "AppointmentText", "SlotMinutes", "VisibleFrom", "VisibleUntil", "ChangeDeadlineHours", "ReminderDays", "Active", "SortOrder", "ShowWithoutAccess", "ShowWhenCombined"),
            "De diensten (tegels) met hun instellingen."),
        new NoPersonalData(new StoredColumns("ServiceAssetTypes", "Id", "ServiceId", "SortOrder", "TemplateId", "TemplateName", "PurchasedFrom", "PurchasedUntil"),
            "De Soorten (sjablonen van TOPdesk) per dienst met de aanschafdatums die passen; geen personen of middelen."),
        new NoPersonalData(new StoredColumns("Campaigns", "Id", "Name", "Status", "StartDate", "Deadline", "PerSendDay", "SendDays", "SendFrom", "SendUntil", "ReminderEveryDays", "MaxReminders", "CreatedUtc", "ModifiedUtc",
                "StartedUtc", "PausedUtc", "PauseReason", "EndedUtc", "ReportedDate", "SubjectPrefix", "InvitationSubject", "InvitationText", "ReminderSubject", "ReminderText"),
            "De instellingen van een uitnodigingscampagne (naam, periode, verzenddagen en -venster, herinneringen, de stand, de onderwerpen en teksten van de mails met invulplaatsen); geen personen. Het voorbeeld van een campagne (wie een uitnodiging zou krijgen) staat hooguit 10 minuten in het geheugen en wordt niet bewaard. De deelnemers staan bij de verwerking \"Uitnodigingscampagnes: de deelnemers\"."),
        new NoPersonalData(new StoredColumns("CampaignServices", "CampaignId", "ServiceId"),
            "Welke diensten bij een campagne horen."),
        new NoPersonalData(new StoredColumns("CapacityOverrides", "Id", "Date", "Weekday", "ValidFrom", "ValidUntil", "From", "To", "Places", "Reason"),
            "Afwijkende aantallen plekken per dag of weekdag; de reden is een korte tekst van de beheerder over de balie, niet over personen."),
        new NoPersonalData(new StoredColumns("ServiceAccessRules", "Id", "ServiceId", "Kind", "SortOrder"),
            "De toegangsregels per dienst."),
        new NoPersonalData(new StoredColumns("ServiceAccessConditions", "Id", "RuleId", "SortOrder", "Attribute", "Operator", "Values"),
            "De voorwaarden van de toegangsregels: namen van organisaties en afdelingen, geen personen.")
    };

    public static readonly IReadOnlyList<Measure> Security = new[]
    {
        new Measure("Rolscheiding", "Drie rollen: Gebruiker (alleen de eigen afspraken), Baliemedewerker (alleen de pagina's Afspraken en Rapporten) en Beheerder. De rol staat in de applicatie en wordt bij elk verzoek uit de database gelezen, nooit uit het token. Alleen beheerders zien het beheer en dit overzicht; een baliemedewerker krijgt op elk beheereindpunt 403."),
        new Measure("Versleutelde sessies", "Sessies staan in cookies die met ASP.NET Data Protection zijn versleuteld en ondertekend (HttpOnly, Secure, SameSite). De sleutels staan in data\\keys, op Windows versleuteld met DPAPI op machineniveau; de bescherming leunt op de strenge rechten van die map."),
        new Measure("Sessieduur", "Lokale beheersessie: 30 minuten zonder gebruik, uiterlijk 8 uur. SSO: de sessie uiterlijk {SessionHours} uur, rechten uiterlijk {PrivilegedHours} uur en {IdleMinutes} minuten zonder verzoek. Voor SSO-gebruikers geldt een rolwijziging of blokkade bij het volgende verzoek; een lokale beheersessie loopt na een wijziging van het account door tot ze verloopt."),
        new Measure("SSO-clientgeheim", "Alleen in te voeren op de pagina SSO, tabblad Verbinding, versleuteld opgeslagen (Data Protection), nooit teruggetoond, nooit gelogd; de auditlog vermeldt alleen dat het is gewijzigd."),
        new Measure("TOPdesk-applicatiewachtwoord", "Alleen in te voeren op de pagina TOPdesk, tabblad Verbinding, versleuteld opgeslagen (Data Protection), nooit teruggetoond, nooit gelogd; de auditlog vermeldt alleen dat het is gewijzigd of gewist. Een ander adres van TOPdesk wist het opgeslagen wachtwoord, zodat het nooit naar een andere server gaat."),
        new Measure("Lokale accounts", "Wachtwoorden als PBKDF2-SHA256-hash met eigen salt (600.000 iteraties), minimaal 14 tekens, verplichte wijziging na aanmaken, blokkade na 5 mislukte pogingen voor 15 minuten; dezelfde melding voor een onbekende gebruiker, een fout wachtwoord en een geblokkeerd account; een lopende beheersessie eindigt bij het volgende verzoek als het wachtwoord, de rol of de status van het account is gewijzigd."),
        new Measure("IP-beperking", "Lokaal inloggen en de rechten van SSO-gebruikers (Baliemedewerker, Beheerder) alleen vanaf de IP-ranges op de pagina Instellingen, tabblad Algemeen; buiten die ranges is een SSO-gebruiker een gewone gebruiker."),
        new Measure("Auditlog", "Wijzigingen in het beheer, aanmeldingen, geweigerde aanmeldingen, rapporten en de uitkomst van taken worden vastgelegd. Het inzien van gegevens (dagoverzicht, gebruikerslijst) wordt niet vastgelegd."),
        new Measure("Back-ups", "Alleen op de server, in een map met strenge rechten; geen download via de applicatie; automatisch opgeruimd na de ingestelde termijn. De applicatie versleutelt de database en de back-ups niet zelf: de versleuteling van de schijf en van de serverback-up is aan de organisatie (zie \"Door de organisatie in te vullen\")."),
        new Measure("Beveiligingskoppen", "HSTS (30 dagen), X-Content-Type-Options, Referrer-Policy no-referrer, X-Frame-Options DENY, Permissions-Policy, Cross-Origin-Opener-Policy en Cross-Origin-Resource-Policy. De Content-Security-Policy is afgedwongen: de browser laadt alleen scripts, stijlen, afbeeldingen en verbindingen van de app zelf en houdt al het andere tegen; een overtreding wordt gemeld zonder persoonsgegevens."),
        new Measure("CSRF", "Elk wijzigend API-verzoek moet een eigen kopregel hebben en van dezelfde site komen (Origin en Sec-Fetch-Site); anders 403."),
        new Measure("Aanvraaglimieten", "Rate limiting per IP-adres (inloggen, en een plafond voor de gebruikers-API), per gebruiker (vasthouden, boeken, opzoeken) en per beheerder (onder meer rapporten, back-up, opschonen)."),
        new Measure("Verbindingen", "Alleen https (het uitrolscript maakt geen http-binding). Geen verbindingen naar internet: geen CDN, webfonts of telemetrie. De enige uitzondering is de TOPdesk-API van de organisatie, ook als die in de cloud staat, alleen als de beheerder de koppeling instelt: https naar alleen dat adres, zonder doorverwijzingen of proxy, met een gecontroleerd certificaat; de app leest alleen. Exchange via Negotiate met een gecontroleerd certificaat, standaard alleen Kerberos (NTLM alleen als bewuste instelling op de pagina Agenda en e-mail, tabblad Verbinding)."),
        new Measure("Minimale gegevens", "Geen telefoonnummers, geen SID of UPN; van de claims worden alleen de ingestelde bewaard. Persoonlijke uitzonderingen: de opmerking komt nooit in de auditlog.")
    };

    public static readonly IReadOnlyList<string> ForTheOrganisation = new[]
    {
        "De rechtsgrond per verwerking (artikel 6 AVG).",
        "Wie verwerkingsverantwoordelijke is, en of er een verwerker is (bijvoorbeeld voor hosting of beheer van de server), met een verwerkersovereenkomst.",
        "De opname van deze verwerkingen in het verwerkingsregister (artikel 30 AVG).",
        "Of een gegevensbeschermingseffectbeoordeling (DPIA) nodig is.",
        "De bewaartermijn van de back-up van de server, de logbestanden van IIS en het Windows-logboek, en de postbussen in Exchange.",
        "Wie toegang heeft tot de server, de back-ups en de balie-postbus.",
        "De versleuteling van de schijf en van de back-ups: de applicatie versleutelt de database en de back-ups niet zelf. Versleutel het volume met de datamap (bijvoorbeeld met BitLocker), bewaar de back-up van de server versleuteld op een plek die even goed beveiligd is als de server (met data en keys samen), kijk af en toe de rechten van de datamap na en doe een hersteltest met keys.",
        "De informatie aan betrokkenen (privacyverklaring) en de procedure voor verzoeken van betrokkenen."
    };

    /// <summary>What the app does not (yet) do.</summary>
    public static readonly IReadOnlyList<string> Limitations = new[]
    {
        "Geen export per persoon (inzage of overdraagbaarheid): een overzicht van alle gegevens van één persoon moet met de hand uit de database worden samengesteld.",
        "Geen verwijdering of anonimisering per persoon vóór het einde van de bewaartermijn; een beheerder kan een gebruiker alleen blokkeren. Een persoonlijke uitzondering kan wel worden verwijderd.",
        "Geen correctie in de applicatie: naam, e-mailadres en organisatie komen bij elke aanmelding opnieuw van de aanbieder; een afspraak houdt de gegevens van het moment van boeken.",
        "Geen vastlegging van wie gegevens heeft ingezien: het openen van het dagoverzicht, de gebruikerslijst of de auditlog staat niet in de auditlog (het maken van de PDF wel, zonder namen).",
        "De gebruiker ziet alleen de eigen afspraken die nog niet voorbij zijn, geen eerdere afspraken.",
        "De opschoontaak verandert niets in Exchange en niets in de back-ups."
    };

    // ---------- building ----------

    /// <summary>The inventory with the values filled in, for the page and the document.</summary>
    public static InventoryDocument Build(InventoryValues v)
    {
        var map = v.Placeholders();
        string F(string t) => Fill(t, map);
        return new InventoryDocument(
            Title, Subtitle, Headings, Intro.ToList(), RetentionDefaultNote,
            v.Rows(),
            Processings.Select(p => p with
            {
                Data = F(p.Data), Subjects = F(p.Subjects), Purpose = F(p.Purpose), Source = F(p.Source), VisibleTo = F(p.VisibleTo),
                Recipients = F(p.Recipients), Retention = F(p.Retention), Cleanup = F(p.Cleanup)
            }).ToList(),
            Security.Select(m => m with { Text = F(m.Text) }).ToList(),
            ForTheOrganisation.ToList(), Limitations.ToList(), WithoutPersonalData.ToList());
    }

    public static string Fill(string text, IReadOnlyDictionary<string, string> values)
    {
        var sb = new StringBuilder(text);
        foreach (var (k, val) in values) sb.Replace("{" + k + "}", val);
        return sb.ToString();
    }

    /// <summary>The generated document (docs/GEGEVENSOVERZICHT.md), always with the standard values.</summary>
    public static string Markdown()
    {
        var d = Build(InventoryValues.Standard);
        var sb = new StringBuilder();
        void L(string s = "") => sb.Append(s).Append('\n');
        string Cell(string s) => s.Replace("|", "\\|");
        L("# " + d.Title);
        L();
        L("*" + d.Subtitle + "*");
        L();
        L("> " + DocumentNote + " " + d.Headings.Disclaimer);
        L();
        foreach (var p in d.Intro) { L(p); L(); }
        L("## " + d.Headings.SettingsDocument);
        L();
        L(d.RetentionNote);
        L();
        L("| " + d.Headings.SettingColumns.Replace("|", " | ") + " |");
        L("|---|---|---|");
        foreach (var r in d.Settings) L($"| {Cell(r.Label)} | {Cell(r.Value)} | {Cell(r.Note)} |");
        L();
        L("## " + d.Headings.Processings);
        L();
        var n = 0;
        foreach (var p in d.Processings)
        {
            L($"### {++n}. {p.Title}");
            L();
            foreach (var x in p.Items) L($"- **{x.Label}:** {x.Text}");
            var tables = string.Join("; ", p.Storage.Select(s => $"`{s.Table}` ({string.Join(", ", s.Columns)})"));
            L($"- **{d.Headings.Storage}:** {(tables.Length > 0 ? tables : d.Headings.NotInDatabase)}");
            L($"- **{d.Headings.Basis}:** {p.Basis}");
            L();
        }
        L("## " + d.Headings.NoPersonalData);
        L();
        foreach (var x in d.NoPersonalData) L($"- `{x.Storage.Table}` ({string.Join(", ", x.Storage.Columns)}): {x.Reason}");
        L();
        L("## " + d.Headings.Security);
        L();
        foreach (var m in d.Security) L($"- **{m.Name}:** {m.Text}");
        L();
        L("## " + d.Headings.Organisation);
        L();
        L(d.Headings.OrganisationLead);
        L();
        foreach (var x in d.Organisation) L($"- {x} *({d.Headings.ToFillIn})*");
        L();
        L("## " + d.Headings.Limitations);
        L();
        L(d.Headings.LimitationsLead);
        L();
        foreach (var x in d.Limitations) L("- " + x);
        return sb.ToString();
    }

    public static readonly InventoryHeadings Headings = new(
        SettingsPage: "Bewaartermijnen (huidige instellingen)",
        SettingsDocument: "Bewaartermijnen (standaardwaarden)",
        Processings: "Verwerkingen",
        Storage: "Opslag",
        Basis: "Technische bron",
        NotInDatabase: "niet in de database",
        NoPersonalData: "Tabellen zonder persoonsgegevens",
        Security: "Beveiligingsmaatregelen",
        Organisation: "Door de organisatie in te vullen",
        OrganisationLead: "De applicatie beweert hierover niets; de organisatie legt dit vast in haar eigen documentatie.",
        ToFillIn: "in te vullen door de organisatie",
        Limitations: "Wat de applicatie (nog) niet kan",
        LimitationsLead: "Rechten van betrokkenen (artikel 15 tot en met 21 AVG) moeten nu deels buiten de applicatie worden afgehandeld. Vastgesteld in de code:",
        SettingColumns: "Instelling|Waarde|Toelichting",
        Print: "Afdrukken",
        AsOf: "Stand van de instellingen op {0}.",
        Disclaimer: "Geen juridisch advies.");

    // Labels of the fields of a processing, in display order (one place).
    public static readonly IReadOnlyList<string> FieldLabels = new[]
    {
        "Categorieën persoonsgegevens", "Betrokkenen", "Doel", "Herkomst", "Wie ziet het in de applicatie", "Ontvangers buiten de applicatie",
        "Bewaartermijn", "Verwijderen of anonimiseren"
    };
}

public sealed record StoredColumns(string Table, params string[] Columns);

public sealed record Processing(string Id, string Title, string Data, string Subjects, string Purpose, string Source, string VisibleTo,
    string Recipients, string Retention, string Cleanup, string Basis, IReadOnlyList<StoredColumns> Storage)
{
    /// <summary>The fields with their labels, in display order (also sent to the page, so the labels are in one place).</summary>
    public IReadOnlyList<LabeledText> Items
    {
        get
        {
            var t = new[] { Data, Subjects, Purpose, Source, VisibleTo, Recipients, Retention, Cleanup };
            return DataInventory.FieldLabels.Select((l, i) => new LabeledText(l, t[i])).ToList();
        }
    }
}

public sealed record LabeledText(string Label, string Text);

/// <summary>Headings and fixed sentences of the page and the document (one place).</summary>
public sealed record InventoryHeadings(string SettingsPage, string SettingsDocument, string Processings, string Storage, string Basis,
    string NotInDatabase, string NoPersonalData, string Security, string Organisation, string OrganisationLead, string ToFillIn,
    string Limitations, string LimitationsLead, string SettingColumns, string Print, string AsOf, string Disclaimer);

public sealed record NoPersonalData(StoredColumns Storage, string Reason);

public sealed record Measure(string Name, string Text);

public sealed record SettingRow(string Label, string Value, string Note);

public sealed record InventoryDocument(string Title, string Subtitle, InventoryHeadings Headings, List<string> Intro, string RetentionNote, List<SettingRow> Settings,
    List<Processing> Processings, List<Measure> Security, List<string> Organisation, List<string> Limitations, List<NoPersonalData> NoPersonalData);

/// <summary>The current values of the settings that the inventory names.</summary>
public sealed record InventoryValues(int RetentionMonths, int AuditMonths, bool RetentionAuto, string RetentionTime, int DailyBackupDays,
    int CopyBackupDays, bool BackupAuto, int SessionHours, int PrivilegedHours, int IdleMinutes, int HoldMinutes, bool CalendarLink,
    int CampaignMonths = RetentionRules.DefaultCampaignMonths)
{
    /// <summary>The standard values of a new installation outside Development (for the generated document).</summary>
    public static InventoryValues Standard => new(RetentionRules.DefaultMonths, RetentionRules.DefaultMonths, false, RetentionRules.DefaultTime,
        BackupRules.DefaultDailyRetentionDays, BackupRules.DefaultCopyRetentionDays, true, OidcSettings.DefaultSessionHours, OidcSettings.DefaultSessionHours,
        (int)SessionLimit.Idle.TotalMinutes, new SchedulingOptions().HoldMinutes, false);

    private static string N(int i) => i.ToString(CultureInfo.InvariantCulture);
    private string Auto => RetentionAuto ? $"aan, elke nacht om {RetentionTime}" : "uit, alleen met Nu uitvoeren op de pagina Instellingen, tabblad Bewaartermijn; tot dan blijven de gegevens staan";

    public IReadOnlyDictionary<string, string> Placeholders() => new Dictionary<string, string>
    {
        ["RetentionMonths"] = N(RetentionMonths), ["AuditMonths"] = N(AuditMonths), ["RetentionAuto"] = Auto,
        ["DailyBackupDays"] = N(DailyBackupDays), ["CopyBackupDays"] = N(CopyBackupDays), ["BackupAuto"] = BackupAuto ? "aan" : "uit",
        ["SessionHours"] = N(SessionHours), ["PrivilegedHours"] = N(PrivilegedHours), ["IdleMinutes"] = N(IdleMinutes),
        ["HoldMinutes"] = N(HoldMinutes), ["CalendarLink"] = CalendarLink ? "aan" : "uit", ["CampaignMonths"] = N(CampaignMonths)
    };

    public List<SettingRow> Rows()
    {
        string Deviates(int value, int standard, string unit) => value == standard ? "standaard" : $"afwijkend van de standaard ({N(standard)} {unit}): een keuze van de organisatie";
        return new List<SettingRow>
        {
            new("Bewaartermijn afspraken, gebruikers en e-mailadressen", N(RetentionMonths) + " maanden", Deviates(RetentionMonths, RetentionRules.DefaultMonths, "maanden")),
            new("Bewaartermijn auditlog", N(AuditMonths) + " maanden", Deviates(AuditMonths, RetentionRules.DefaultMonths, "maanden")),
            new("Automatisch opruimen", Auto, "standaard uit; de beheerder zet het aan op de pagina Instellingen, tabblad Bewaartermijn"),
            new("Dagelijkse back-ups bewaren", N(DailyBackupDays) + " dagen", Deviates(DailyBackupDays, BackupRules.DefaultDailyRetentionDays, "dagen")),
            new("Kopieën vóór een migratie of update bewaren", N(CopyBackupDays) + " dagen", Deviates(CopyBackupDays, BackupRules.DefaultCopyRetentionDays, "dagen")),
            new("Automatische back-up", BackupAuto ? "aan" : "uit", "standaard aan (in Development uit)"),
            new("Agendakoppeling (Exchange)", CalendarLink ? "aan" : "uit", "standaard uit"),
            new("Bewaartermijn deelnemers van campagnes", N(CampaignMonths) + " maanden na het beëindigen van de campagne", Deviates(CampaignMonths, RetentionRules.DefaultCampaignMonths, "maanden"))
        };
    }
}
