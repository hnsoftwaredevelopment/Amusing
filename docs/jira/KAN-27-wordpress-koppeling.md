# KAN-27 · WordPress-plugin en gegevenskoppeling

## Bevindingen op 15 december 2026

De publieke WordPress-site en de Amusing-VPS staan op verschillende hosts. Op de VPS is geen WordPress-installatie aangetroffen in de gecontroleerde webroots. De [deelnemerspagina](https://amusing-hengelo.nl/deelnemers/) en bestaande koordetailpagina’s tonen de uitvoer die bij de pluginbron past. De actuele [programmapagina](https://amusing-hengelo.nl/programma/) meldt dat de nieuwe planning later volgt.

De VPS-logs van de huidige en vorige rotatie bevatten succesvolle GET-verzoeken vanaf het IPv4-adres dat voor de publieke WordPress-site resolveert. De telling was drie verzoeken voor inschrijvingen, één voor festivalgegevens, één voor planning en 24 elk voor koordetails en genres. Dit ondersteunt de actieve koppeling. Een bronadres op gedeelde hosting bewijst op zichzelf niet welke geïnstalleerde plugin-build het verzoek deed.

De huidige Nginx-configuratie stuurt `/api/1.0/` op het Beheer-domein naar PHP-FPM 8.2. Het overige Beheer-verkeer gaat naar de C#-toepassing. De PHP-configuratie verwijst naar productiedatabase `amusing`. De logcontrole en bronlezing waren alleen-lezen. Er zijn geen tokens of persoonsgegevens opgenomen in dit document.

## Contract uit de pluginbron

Bronreferentie is [commit 418e685](https://github.com/amusing-hengelo/amusing-wordpress-plugin/tree/418e685db0931365bd1f684a9db8c659b434c4ef). GitHub labelt die versie `v1.0.7`, terwijl de WordPress-pluginheader in diezelfde code `0.4.1` vermeldt. Voor de werkelijke installatie zijn de pluginheader én een vergelijking van bestanden met deze commit nodig. Die controle vereist toegang tot de WordPress-host of een door de beheerder aangeleverde export van de pluginbestanden en de ingestelde API-basis-URL. De waarde van het API-token is hiervoor overbodig.

De referentieplugin verwerkt inhoudstags in WordPress. De GET-verzoeken lopen server-side via PHP cURL, gebruiken een ingestelde API-basis-URL en sturen een token en taalheader. De code bewaart resultaten per route binnen hetzelfde request. De onderzochte inhoudstags gebruiken geen directe koppeling naar de Amusing-database.

| Route onder `/api/1.0/` | Publieke weergave en gelezen velden |
| --- | --- |
| `festival/enrollments/{jaar of next}` | Inschrijfteller en deelnemerslijst met koor-ID, naam, genre en plaats. |
| `festival/{jaar, next of previous}` | Festivalcontext met festivaldatum voor het jaar in de weergave. |
| `festival/planning/{jaar, next of previous}` | Deelnemers op basis van planning en optredens per tijd, koor of podium. Gebruikt tijd, podiumnaam en publieksnummer, koor-ID, naam, genre en plaats. |
| `group/{id}` | Koordetail met naam, genre-ID, plaats, website, beschrijving en foto. |
| `genre` | Genre-ID en naam voor het koordetail. |

De PHP-modellen voor deze routes lezen uit tabellen voor festivals, inschrijvingen, koren, genres en optredens. De planningroute respecteert de publicatievlag van de betreffende editie. De API vereist tokenauthenticatie. Het bestaande tokenmodel geldt op de gedeelde PHP-API en de koorroute geeft meer terug dan de referentieplugin gebruikt, waaronder een e-mailveld. De nieuwe koppeling moet uitsluitend de publieke velden vrijgeven en een eigen leesidentiteit gebruiken. Houd ook rekening met website-URL’s, beschrijvingen en historische foto's bij de uitvoercontrole.

## Advies voor KAN-29

Werk toe naar een kleine C#-lees-API voor de vijf publieke leesroutes. De onderbouwing is de aantoonbare afhankelijkheid van de oude PHP-runtime en de brede gegevensset van de huidige koppeling. Een omschakeling is pas verantwoord nadat de daadwerkelijke WordPress-installatie en haar basis-URL zijn gecontroleerd. De huidige site kan intussen op de bestaande koppeling blijven draaien.

1. Bevestig de actieve pluginbuild, API-basis-URL en alle gebruikte inhoudstags op de WordPress-host. Controleer ook bestaande consumenten van de gedeelde PHP-API vóór een afbouwbesluit.
2. Leg het leescontract vast en bouw het parallel op dev met een aparte leesidentiteit en expliciete projectie van publieke velden. Neem sortering, jaarselectie, lege edities, koorfoto’s en de publicatiegrens voor de planning op in de tests.
3. Vergelijk op een WordPress-testpagina de deelnemerslijst, teller, koordetails en planning voor een huidige en een historische editie. Controleer NL, DE en EN in de werkelijk geïnstalleerde pluginconfiguratie, inclusief een ongepubliceerde planning.
4. Beslis apart over de productie-omschakeling en eventuele uitfasering van PHP. Bewaar bij een omschakeling de vorige WordPress-configuratie als herstelroute.

**Open voor KAN-28:** exacte actieve pluginversie, codevergelijking en ingestelde basis-URL op de externe WordPress-host. De VPS-kant, de routes en hun gebruik zijn geverifieerd. De vervangende API valt onder een vervolgbesluit.

## Voorbereiding voor de sessie met de websitebeheerder

Zoek onder **Plugins** specifiek naar **Amusing Hengelo**, met de beschrijving **Amusing WordPress Plugin** en in de referentieversie als auteur Robin Elfrink. De referentieplugin heeft als hoofdbestand amusing.php en als WordPress-versie 0.4.1. Vraag een ZIP van uitsluitend de geïnstalleerde map van deze plugin en laat de beheerder bevestigen welke versie WordPress toont en of de plugin actief is. Noteer in de plugininstellingen de API-basis-URL en het patroon voor de koordetailpagina. Deel uitsluitend de basis-URL, zonder queryparameters of inloggegevens, en laat het API-token uit exports en screenshots. Een export van de geïnstalleerde pluginmap is voldoende voor bestandsvergelijking buiten WordPress. Neem geen WordPress-configuratie, database-export of logbestanden mee.

Controleer in de pagina-editor de inhoudstags voor de huidige deelnemerspagina, een historische deelnemerspagina, een koordetail en de planning. Noteer per pagina de titel, openbare URL, inhoudstag, jaarparameter of `next`, en beschikbare talen. Vergelijk de resultaten met deze proefgevallen:

| Proefgeval | Verwacht resultaat bij vergelijking |
| --- | --- |
| Huidige deelnemerspagina | Dezelfde teller, namen, genres, plaatsen, sortering en koordetaillinks. |
| Historische deelnemerspagina | Dezelfde editie en deelnemers. |
| Koordetail met en zonder foto of website | Herkenbare naam, genre, plaats en beschrijving, met hetzelfde gedrag voor ontbrekende gegevens. |
| Gepubliceerde planning | Dezelfde tijden, podia, optredens en koppelingen naar koren. |
| Ongepubliceerde planning | Geen ongepubliceerde optredens in de publieke weergave. |
| Beschikbare talen | Dezelfde pagina-inhoud en festivalkeuze in NL, DE en EN waar de pagina’s bestaan. |

Vink KAN-28 af zodra de daadwerkelijk actieve bestanden en instellingen met de VPS-inventaris zijn vergeleken. Laat die vergelijking eerst uitwijzen of het voorgestelde C#-contract moet worden aangepast. Maak daarna pas een implementatiebesluit.

## Voorlopig leescontract voor de nieuwe koppeling

Onderstaande JSON-veldnamen komen uit de referentieplugin op commit `418e685`. Gebruik per route een expliciete SQL-selectie en een eigen C#-responstype. De lijst geldt als ontwerp voor de vergelijking met de geïnstalleerde plugin.

| Route | Publieke JSON-velden | Vorm |
| --- | --- | --- |
| `festival/enrollments/{editie}` | `id`, `name`, `genre`, `city` | Lijst per editie. De plugin telt de lijst zelf. |
| `festival/{editie}` | `date` | Object. De plugin bepaalt het weergavejaar uit de datum. |
| `festival/planning/{editie}` | `time`, `podium`, `podium-id`, `group`, `group-id`, `genre`, `city` | Lijst met uitsluitend gepubliceerde optredens. De plugin groepeert op tijd, koor of podium. |
| `group/{id}` | `name`, `genre`, `city`, `website`, `description`, `photo` | Object. `genre` verwijst naar de genre-ID en `photo` levert de beeldinhoud voor de bestaande weergave. |
| `genre` | `id`, `name` | Lijst voor de genreweergave van het koor. |

### Acceptatie voor gegevens die naar WordPress gaan

- De koppeling leest en serialiseert geen e-mailkolommen. Koor- en contactadressen blijven beschikbaar binnen de eigen omgeving in Mijn, volgens de bestaande rechten.
- Controleer de uiteindelijke gegevens vóór verzending. Een synthetisch e-mailadres in de koorbeschrijving, een `mailto:`-link of een e-mailadres in een website-URL mag niet naar WordPress komen. Ondersteun voor de publieke websiteverwijzing uitsluitend geldige HTTP- en HTTPS-URL’s. Pas deze controles toe op de publieke uitvoer, zodat de brongegevens behouden blijven.
- Laat een contracttest per route de volledige set JSON-veldnamen vergelijken. Gebruik synthetische koor- en contactgegevens die nadrukkelijk e-mailadressen bevatten. Controleer zowel de ruwe respons als de gerenderde WordPress-pagina, ook bij lege velden en fouten. De respons en publieke pagina bevatten geen van de synthetische adressen.
- Verifieer met hetzelfde proefkoor de publieksnaam, plaats, genre, website, beschrijving en foto. Controleer huidige en historische edities, lege lijsten, sortering en de grens tussen een gepubliceerde en een ongepubliceerde planning.

Voor deze voorbereiding volstaat de referentieplugin. Voor de installatievergelijking kan de externe beheerder de geïnstalleerde pluginmap, activatiestatus en API-basis-URL aanleveren. Een account in WordPress is voor die vergelijking daarmee optioneel. Gebruik de actieve configuratie later voor de vergelijkingsproef. Bouw en omschakeling vallen onder het vervolgbesluit in KAN-27.
