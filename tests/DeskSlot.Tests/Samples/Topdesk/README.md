# Voorbeeldantwoorden van de TOPdesk-API

Deze bestanden horen bij de TOPdesk-koppeling. De tests in `TopdeskTests` en `TopdeskApiTests` draaien ertegen.

## Uit een testomgeving, geanonimiseerd

Gevangen in de testomgeving met de echte TOPdesk (cloud, API-versie 3.3.0) en daarna geanonimiseerd: elke GUID, Middel-ID, naam en
andere tekst is vervangen door een verzonnen waarde (zoals `dynamicName-1` of `00000000-0000-4000-8000-000000000045`). De vorm
(veldnamen, nesting, datumnotatie) is die van het echte antwoord.

| Bestand | Verzoek | Antwoord |
|---|---|---|
| `version.json` | `GET /tas/api/version` | 200, `application/json` (de waarde is teruggezet op `3.3.0`) |
| `a-persons-found.json` | `GET /tas/api/persons?query=networkLoginName==…;archived==false&pageSize=2`, v2 | 200; alleen `id`, `firstName`, `surName` en `dynamicName`, onder `item`, met `size` |
| `a-persons-none.json` | dezelfde vraag met een naam die niet bestaat | 200 met `"item": []` en `"size": 0` (niet 204) |
| `b-persons-fields-id.json` | dezelfde vraag met `&fields=id` | 200, alleen `id` |
| `c-assets-of-person.json` | `GET /tas/api/assetmgmt/assets?linkedTo=person/…&archived=false&fields=name,@type,purchase-date&pageSize=100&$filter=…`, v2 | 200; het sjabloon in `type_id`, `@type` alleen met `name` en `icon`; `templates` leeg; de datum als UTC zonder `Z` |
| `d-templates.json` | `GET /tas/api/assetmgmt/templates`, `application/json` | 200; een object met `canCreate`, `canWrite`, `canReadActions` en `dataSet`. **Ingekort** tot vijf sjablonen (de volledige lijst laat zien hoe een organisatie Asset Management heeft ingericht) |
| `e-assets-pagesize-1.json` | `GET /tas/api/assetmgmt/assets?archived=false&fields=name&pageSize=1`, v2 (stap h) | **206** Partial Content, dezelfde JSON-vorm |
| `g-one-asset-json.json` | `GET /tas/api/assetmgmt/assets/{unid}`, `application/json` | 200; `settings`, `metadata`, `data`, `fields` en `functionalities`. De eigen veldnamen van het sjabloon zijn vervangen door `example-make` en `example-type`; `ip-address` en `mac-address` zijn verwijderd |

Niet als bestand, alleen de vorm uit de testomgeving:

- **Eén middel met het v2-formaat** (`application/x.topdesk-am-assets-v2+json`): 406 met een lege body, zonder inhoudstype.
- **Een fout wachtwoord** (`GET /tas/api/version`): 401 als `text/html`, geen JSON. `f-version-401.html` is een **verzonnen**
  body in die vorm; de app leest een foutantwoord nooit, alleen de statuscode.

Gezien in de testomgeving, niet in een bestand: elk verzoek duurde 0,1 tot 0,4 seconde. Het eerste verzoek in een nieuw
PowerShell-venster duurde op een eigen pc buiten de testomgeving (Windows PowerShell 5.1, zonder werkende IPv6-route) ongeveer 105 seconden (.NET probeerde eerst de vijf
IPv6-adressen na elkaar); dat staat in het TO, hoofdstuk 8.

## Uit een testomgeving, voor de uitnodigingscampagne

Gevangen met een script van de gebruiker dat zelf anonimiseert (alle namen zijn `Waarde n` of `Voornaam n`, de adressen
`persoon n@voorbeeld.nl`, de GUID's `00000000-0000-4000-8000-0000000000nn`, de Middel-ID's `W2000n`); de hostnaam in `next`
is vervangen door `topdesk.voorbeeld.nl`. Alle antwoorden waren 206 Partial Content, zonder kopregel `Content-Range`.

| Bestand | Verzoek | Antwoord |
|---|---|---|
| `p-persons-page1.json` | `GET /tas/api/persons?query=archived==false&pageSize=2&fields=id,email,networkLoginName,firstName,dynamicName,department,personExtraFieldB`, v2 | `item`, `size` en `next`: het volledige adres van de volgende pagina, met een cursor (`dynamicName=gt=…;id=gt=…`) in de query en `_originalQuery`. `department` en `personExtraFieldB` zijn objecten `{ id, name }` |
| `p-persons-next.json` | het adres uit `next` | de volgende twee personen, met een nieuwe `next` |
| `p-persons-pagestart.json` | dezelfde vraag met `&pageStart=2` | dezelfde personen als via `next` |
| `p-persons-unknown-parameter.json` | dezelfde vraag met `&pageBegin=2` (een parameter die niet bestaat) | TOPdesk negeert hem zonder fout: weer de eerste pagina |
| `q-assets-assignments-page1.json` | `GET /tas/api/assetmgmt/assets?archived=false&fields=name,purchase-date,@assignments&$filter=templateId in ['…']&pageSize=2`, v2 | `columns` en `dataSet`, geen `next`. `@assignments` is `{ locations, persons, numberOfExcessLinks }`; een persoon heeft `person.id`, `name` en `archived`. Het eerste middel hangt aan een gearchiveerde persoon, het tweede aan een locatie |
| `q-assets-assignments-page2.json` | dezelfde vraag met `&pageStart=2` | de volgende twee middelen |

Ook gezien: het filter `templateId=<id>` geeft hetzelfde als `$filter=templateId in […]`; 500 middelen met `@assignments`
waren 337 KB en 2000 personen 624 KB, dus beide binnen de grens van 1 MB van de app. Wat `numberOfExcessLinks` precies
betekent, staat niet in openbare documentatie van TOPdesk; de app neemt aan dat dan niet alle koppelingen zijn meegegeven en
telt zo'n middel apart.

## Verzonnen

In de vorm van de antwoorden uit de testomgeving, met verzonnen waarden:

- `persons-v1-one.json`: personen in versie 1 (`application/json`), een lijst.
- `persons-v2-two.json`: twee personen voor dezelfde naam (in de testomgeving niet voorgekomen).
- `assets-v2-three.json`: drie middelen van twee sjablonen, met een datum in de winter, een in de zomer en een lege datum;
  het derde middel heeft geen `type_id`, om de terugval op de naam in `templates` te testen (in de testomgeving was `templates` leeg).
