# Voorbeeldbestanden EWS

Echte verzoeken en antwoorden uit de SOAP-trace van een testomgeving (Exchange Subscription Edition), **geanonimiseerd** voordat ze in de repository kwamen. Niets uit de trace staat hier ongewijzigd, en geen bestand uit de tracemap zelf.

Vervangen:
- de domeinnaam van de testomgeving door `voorbeeld.nl`;
- de organisatienaam in het Exchange-pad (`/o=...`) door `Voorbeeld`;
- het postbus-id en de naam van de testcollega in `cn=...` door nullen en `collega1`, en het adres van die collega door `collega1@voorbeeld.nl`;
- `FolderId`, `ItemId` en `ChangeKey` door verzonnen waarden;
- bij `CreateItem`: de naam van de testgebruiker door `Collega1`, het reservation-id door `11111111-2222-3333-4444-555555555555` en de locatie door `Servicebalie`;
- bij `UpdateItem`, `DeleteItem` en `FindItem`: alleen `ItemId` en `ChangeKey`; de antwoorden zelf bevatten geen domein, adres, naam, locatie, postbus of reservation-id;
- bij `ResolveNames` en het verloop `Recreate-…`: het domein van de testomgeving door `voorbeeld.nl`, de testgebruiker (aanmeldnaam en weergavenaam) door `Collega1` en zijn adressen door `collega1@voorbeeld.nl` en `collega1.nieuw@voorbeeld.nl`, de naam van het mail-contact door `Contact1` en zijn adres door `contact1@voorbeeld.nl`, de locatie door `Servicebalie`, het reservation-id door `11111111-2222-3333-4444-555555555555`, en `ItemId` en `ChangeKey` door verzonnen waarden;
- de foutpagina bij 400 is ingekort tot het begin (de rest was de standaarduitleg van ASP.NET).

Niet vervangen: de standaardnamen van Exchange (zoals `Exchange Administrative Group (FYDIBOHF23SPDLT)`), de versie in `ServerVersionInfo` en de Engelse foutteksten van Exchange.

| Bestand | Wat |
|---|---|
| `GetFolder-request.xml` | het verzoek van de verbindingstest |
| `GetFolder-success.xml` | geslaagd: `NoError` |
| `GetFolder-nonexistent-mailbox.xml` | een postbus die niet bestaat: `ErrorNonExistentMailbox` |
| `GetFolder-no-access.xml` | een postbus zonder rechten: `ErrorConnectionFailed` met "Cannot open mailbox" |
| `CreateItem-request.xml` | het verzoek voor een afspraak met uitnodiging (een maandag direct na de overgang naar wintertijd) |
| `CreateItem-success.xml` | geslaagd: `NoError` met `ItemId` en `ChangeKey` |
| `UpdateItem-success.xml` | verzetten geslaagd: `NoError` met het `ItemId` en een nieuwe `ChangeKey` |
| `UpdateItem-item-not-found.xml` | verzetten van een afspraak die in Outlook was verwijderd: `ErrorItemNotFound` |
| `FindItem-no-results.xml` | het zoeken daarna: `NoError` zonder afspraken (`TotalItemsInView="0"`) |
| `DeleteItem-success.xml` | annuleren geslaagd: `NoError` |
| `DeleteItem-item-not-found.xml` | annuleren van een afspraak die in Outlook was verwijderd: `ErrorItemNotFound` |
| `redirect-302.html` | doorverwijzing bij een verkeerd pad |
| `error-400.html` | foutpagina bij een verkeerde URL |
| `ResolveNames-one-result.xml` | adres opzoeken met precies één resultaat: een collega van wie het primaire adres is gewijzigd krijgt het nieuwe adres (test A) |
| `ResolveNames-no-results.xml` | een onbekend extern adres: `ErrorNameResolutionNoResults` (test B) |
| `ResolveNames-contact.xml` | een mail-contact: één resultaat met `MailboxType` `Contact` (test C) |
| `ResolveNames-multiple-results.xml` | **niet uit de testomgeving, daar niet gezien**: meer dan één resultaat, `ErrorNameResolutionMultipleResults` |
| `Recreate-1-UpdateItem-request.xml` tot en met `Recreate-8-CreateItem-success.xml` | het hele verloop "afspraak verdwenen, opnieuw aangemaakt" (test D): de balie annuleerde de afspraak in Outlook, daarna verzette de collega hem in de app. Om de beurt verzoek en antwoord: `UpdateItem` met `ErrorItemNotFound`, `FindItem` zonder resultaat, `ResolveNames` met één resultaat, `CreateItem` met de deelnemer. Antwoord 2 en 4 zijn gelijk aan `UpdateItem-item-not-found.xml` en `FindItem-no-results.xml` |

**Niet uit de testomgeving:** het antwoord `ErrorSendAsDenied` (Send As ingetrokken) en het antwoord op `FindItem` **met** een gevonden afspraak zijn verzonnen in het formaat van Exchange; de testomgeving heeft ze nog niet gegeven. Ze staan in `EwsCreateTests.cs`, niet hier, en zijn daar als verzonnen gemarkeerd. Elk verzonnen bestand dat hier ooit bij komt, krijgt op de tweede regel een XML-commentaar "Niet in de testomgeving gecontroleerd". De vier bestanden voor `UpdateItem` en `DeleteItem` waren eerst zo opgebouwd volgens de EWS-documentatie, en het lege `FindItem`-antwoord stond eerst als verzonnen tekst in `EwsCreateTests.cs`. Daarna zijn ze vervangen door de echte antwoorden. Die bleken, op `ItemId` en `ChangeKey` na, gelijk aan de verzonnen versies.

**ResolveNames:** de bestanden waren eerst opgebouwd volgens de EWS-documentatie. Daarna zijn `ResolveNames-one-result.xml` en `ResolveNames-no-results.xml` vervangen door echte antwoorden, en `ResolveNames-contact.xml` en de reeks `Recreate-…` zijn erbij gekomen. Op de kop `ServerVersionInfo` na waren de echte antwoorden gelijk aan de verzonnen versies. **Nog verzonnen:** `ResolveNames-multiple-results.xml` (meer dan één resultaat kwam in de testomgeving niet voor; het bestand houdt op de tweede regel het commentaar "Niet in de testomgeving gecontroleerd") en, in `EwsAddressTests.cs`, het antwoord `ErrorNameResolutionNoMailbox` (het serviceaccount zonder eigen postbus kreeg in de testomgeving gewoon resultaten). De tests in `EwsRecreateFlowTests.cs` controleren dat de app de vier verzoeken van test D nog precies zo bouwt, en spelen het verloop na met de vier echte antwoorden.

De test `The_samples_contain_nothing_from_the_lab` controleert dat e-mailadressen alleen `voorbeeld.nl` gebruiken.
