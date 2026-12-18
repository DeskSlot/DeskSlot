# Netwerkbenodigheden

**Stand:** 18 december 2026, versie 0.2.0. **Voor wie:** het netwerk- en firewallteam. **Duur:** lezen en invullen ongeveer een half uur.

**De naam van de app.** In dit document heet de app **DeskSlot**.

## Samenvatting

- De app draait op **één IIS-server**, lid van het domein.
- De server praat zelf alleen met **ADFS** (inloggen) en **Exchange** (de agenda en e-mail, via EWS), en met de domeincontrollers en de interne CA zoals elk domeinlid.
- Gebruikt de organisatie de **TOPdesk-koppeling**, dan praat de server ook met de **TOPdesk-API**, ook als TOPdesk in de cloud staat (regel 6a). Dat is de enige verbinding naar buiten.
- **Geen** LDAP-zoekopdrachten, **geen** SMTP en verder **geen** internet vanaf de app.
- Werkplekken praten alleen met de IIS-server en met ADFS. De vaste beheerwerkplekken of beheerservers van de beheerders en de balie komen **rechtstreeks** bij de IIS-server en ADFS, niet via de ZTNA-firewall (regel 1a en 2a). E-mail naar andere organisaties loopt via Exchange, niet via de app.

## Gegevens die je nodig hebt

Vul de hostnamen en IP-adressen in. De rest van dit document gebruikt de plaatshouders.

| Plaatshouder | Systeem | Hostnaam | IP-adres |
|---|---|---|---|
| `<iis-server>` | De IIS-server van de app (ook `<hostnaam>`, de naam die gebruikers openen) | | |
| `<adfs>` | ADFS (of de ADFS-proxy die gebruikers zien) | | |
| `<ews-hostnaam>` | Het EWS-adres van Exchange (vaak een load balancer). Het Kerberos-ticket wordt op deze naam gevraagd | | |
| `<dc>` | De domeincontrollers (ook DNS) | | |
| `<ca>` | De interne CA, met de adressen voor de intrekkingslijst (CRL) en OCSP | | |
| `<beheer-vlan>` | De vaste beheerwerkplekken of beheerservers van de beheerders en de balie | | |
| `<monitoring>` | Het bewakingssysteem | | |
| `<topdesk-host>` | De naam van TOPdesk (alleen met de TOPdesk-koppeling; in de cloud een naam van de leverancier) | | |

## Applicatie

| Nr | Van | Naar | Poort | Waarvoor |
|---|---|---|---|---|
| 1 | Werkplekken en de ZTNA-firewall | `<iis-server>` | TCP 443 | De app (https). Poort 80 is niet nodig: de site heeft geen http |
| 1a | `<beheer-vlan>` | `<iis-server>` | TCP 443 | Het beheer (`/admin/`) en het werk van de balie, rechtstreeks, niet via de ZTNA-firewall. Zonder deze regel hebben beheerders en baliemedewerkers nergens rechten, want via de firewall ziet de app het adres van de firewall |
| 2 | Werkplekken en de ZTNA-firewall | `<adfs>` | TCP 443 | Inloggen: de browser wordt naar ADFS gestuurd en terug |
| 2a | `<beheer-vlan>` | `<adfs>` | TCP 443 | Aanmelden met SSO vanaf de beheerwerkplekken of beheerservers, als dat nog niet openstaat |
| 3 | `<iis-server>` | `<adfs>` | TCP 443 | De app haalt de instellingen en sleutels van ADFS op en wisselt de aanmelding in voor een token |
| 4 | `<iis-server>` | `<ews-hostnaam>` | TCP 443 | De agenda en e-mail via EWS (`/EWS/Exchange.asmx`). Autodiscover gebruikt de app niet |
| 5 | `<iis-server>` | `<dc>` | TCP en UDP 88 | Kerberos: een ticket voor `HTTP/<ews-hostnaam>`. Zonder ticket doet de app geen enkele aanroep naar Exchange |
| 6a | `<iis-server>` | `<topdesk-host>` | TCP 443 | Alleen met de TOPdesk-koppeling: de TOPdesk-API (`/tas/api`), alleen lezen. Staat TOPdesk in de cloud, dan alleen naar die ene host, niet naar internet in het algemeen. Geen proxy: de app gaat rechtstreeks. De server moet de keten van het certificaat van TOPdesk kunnen controleren (zie de handleiding installatie, kopje *3a. De verbinding met TOPdesk*). Heeft de server een IPv6-adres, dan moet IPv6 naar die host werken of direct worden geweigerd (niet stil wegvallen); stap c van **Verbinding testen** toont IPv4 en IPv6 apart (heeft de server zelf geen IPv6-adres, dan staat bij stap b "IPv6: geen.") |

## Windows-server als domeinlid

Dit is het gewone verkeer van een domeinlid; de app zelf heeft het niet extra nodig.

| Nr | Van | Naar | Poort | Waarvoor |
|---|---|---|---|---|
| 6 | `<iis-server>` | `<dc>` | TCP en UDP 53 | DNS |
| 7 | `<iis-server>` | `<dc>` | TCP en UDP 389, TCP 445, TCP 135, TCP en UDP 464, TCP 49152 tot en met 65535 | Aanmelden, groepsbeleid, wachtwoorden en (bij een gMSA) het ophalen van het wachtwoord. TCP 636 en 3268 alleen als dat bij jullie standaard openstaat |
| 8 | `<iis-server>` | `<dc>` of de tijdbron | UDP 123 | Tijd. Kerberos weigert meer dan vijf minuten verschil |
| 9 | `<iis-server>` | `<ca>` | TCP 80 (of de poort in het certificaat) | De intrekkingslijst (CRL), OCSP en tussencertificaten van de interne CA, voor het eigen certificaat en dat van ADFS en Exchange |

## Beheer en bewaking

| Nr | Van | Naar | Poort | Waarvoor |
|---|---|---|---|---|
| 10 | `<beheer-vlan>` | `<iis-server>` | TCP 3389 (RDP), of TCP 5985 of 5986 (WinRM) | Beheer van de server |
| 11 | `<beheer-vlan>` | `<iis-server>` | TCP 445 | Optioneel: het pakket naar de server kopiëren |
| 12 | `<monitoring>` | `<iis-server>` | TCP 443 | Aanbevolen: `https://<hostnaam>/health` (antwoordt `ok` of `fout`) |
| 13 | `<iis-server>` | `<monitoring>` | volgens jullie agent of WEF | Het Windows-logboek *Toepassing*, bron *DeskSlot*, doorsturen |
| 14 | Het back-upsysteem | `<iis-server>` | volgens jullie back-up | Back-up van de server of de VM. De app maakt zelf ook elke dag een kopie van de database in `data\backup` |

## Niet nodig

- Internet vanaf de IIS-server, behalve de ene host van TOPdesk (regel 6a). Een nieuwe versie wordt op een beheerwerkplek opgehaald en intern naar de server gebracht.
- Werkplekken naar Exchange of naar de domeincontrollers voor de app.
- SMTP vanaf de app.
- Poort 80 naar de IIS-server.

**Later of optioneel:** Entra ID in plaats van ADFS (werkplekken en `<iis-server>` naar `login.microsoftonline.com`, TCP 443; nog niet getest).

## De ZTNA-firewall en de IP-beperking

Een ZTNA-firewall of proxy geeft vaak alleen zijn **eigen IP-adres** door, geen adres van de werkplek en geen `X-Forwarded-For`. De app vertrouwt ook geen doorgegeven adreskoppen. Gevolgen:

- Voor de app hebben **alle gebruikers achter de ZTNA-firewall hetzelfde adres**. De limiet per adres (20.000 verzoeken per minuut) geldt voor hen samen; dat is ruim genoeg.
- De app beperkt **lokaal inloggen en de rechten van beheerders en baliemedewerkers** tot een IP-bereik (`<beheer-vlan>`). Dat werkt alleen voor werkplekken die **rechtstreeks** bij de server komen, niet via de ZTNA-firewall. Laat beheerders en baliemedewerkers daarom werken via vaste beheerwerkplekken of beheerservers die rechtstreeks bij de server komen, en zet alleen die adressen in het bereik. Zet het adres van de firewall nooit in dat bereik; anders is de beperking voor iedereen achter de firewall open. Het netwerk kan `/admin/` niet apart afschermen, want het is dezelfde site op dezelfde poort als de gebruikerspagina; de afscherming doet de IP-beperking in de app, en die werkt alleen als regel 1a bestaat.
- Gewone gebruikers die een afspraak maken, worden niet beperkt.

## Open vragen voor het netwerkteam

1. Komen gebruikers via de ZTNA-firewall ook bij ADFS? Rechtstreeks of via een ADFS-proxy (WAP)?
2. Staat het EWS-adres van Exchange op een load balancer, en wat is de hostnaam (`<ews-hostnaam>`)?
3. Waar staan de adressen voor de intrekkingslijst (CRL) en OCSP van de interne CA?
4. Vanaf welke vaste beheerwerkplekken of beheerservers werken de beheerders en de balie, komen die rechtstreeks bij de webserver (niet via de ZTNA-firewall), en met welke adressen? Die adressen zijn `<beheer-vlan>` in regel 1a en 2a.
5. Wordt de app pool een gMSA of een gewoon serviceaccount? Bij een gMSA moet de server het wachtwoord bij de domeincontroller kunnen ophalen (regel 7).
6. Alleen met de TOPdesk-koppeling: wat is `<topdesk-host>`, mag de server daar rechtstreeks heen (regel 6a, zonder proxy), en doet de firewall TLS-inspectie op die verbinding? Bij TLS-inspectie ziet de app het certificaat van de firewall; dan moet het basiscertificaat daarvan op de server staan.

## Meer weten

- De installatie zelf: de [Handleiding installatie](HANDLEIDING-INSTALLATIE.md).
- Technische details: de [technische naslag](TECHNISCHE-NASLAG.md), kopje "Na de installatie: controleren dat niets naar buiten gaat".
