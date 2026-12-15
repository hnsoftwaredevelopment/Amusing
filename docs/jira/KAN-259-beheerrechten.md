# KAN-259 · Rechtenmatrix voor Amusing Beheer

## Vastgestelde uitgangssituatie

De inventarisatie is gebaseerd op Amusing `85f0687` en een alleen-lezen telling op 15 december 2026. De rolkolom van `ah_beheer` is een MariaDB-set waarvan het aanmeldproces de rollen als afzonderlijke claims uitgeeft. De zes waarden zijn `admin`, `penningmeester`, `contactpersoon`, `vrijwilligers`, `pr` en `algemeen`. De acht productieaccounts met een gevulde rolkolom hadden op het meetmoment elk één rol. Beheerrollen staan los van rollen van personen binnen een koor in Mijn.

| Actie | Huidige afscherming op het scherm | Huidige servercontrole |
| --- | --- | --- |
| Gebruikers en rollen beheren | Menu en beheerscherm voor `admin`. | De component vereist `admin`. De onderzochte opslagmethoden in `UserService` controleren de actor niet opnieuw. Voeg voor het nieuwe rechtenbeheer een eigen servercontrole toe. |
| Betaaldatum en betaald bedrag wijzigen | Betalingsactie voor `admin` of `penningmeester`. Het dialoogvenster vraagt ook een actuele controle op. | `RegistrationEditService` accepteert uitsluitend de enkelvoudige rol `admin` of `penningmeester` en leest de actuele rol bij opslaan. Een samengestelde rol wordt geweigerd. De bedrijfsregels voor onder meer wachtlijst en bedrag gelden aanvullend. |
| Tarieven en btw per editie wijzigen | De tariefeditor gebruikt de schrijfstatus uit de service. | `FestivalTariffService` accepteert `admin` of `penningmeester` als een van de rollen. De editie moet nog wijzigbaar zijn. |
| Beoordeling of competitie per editie wijzigen | De editor gebruikt de schrijfstatus uit de service. | `FestivalReviewService` vereist dat de actuele rollen `admin` bevatten. |
| Inschrijvingsdetails, bevestiging en afhaakdatum wijzigen | Beschikbaar binnen het ingelogde inschrijvingsscherm, met controles voor de gekozen handeling. | `RegistrationEditService` vraagt een bestaand Beheeraccount met een gevulde rol. De toegestane set velden verschilt per actie. |
| Beschikbaarheid wijzigen en planningexport maken | Beschikbaar via ingelogde schermen. | De betrokken services controleren of het actuele Beheeraccount een rol heeft. |
| Wachtlijst raadplegen en een koor plaatsen | Beheerscherm vereist aanmelding. | `WaitlistService` controleert een bestaand Beheeraccount met een rol en ingestelde inloggegevens. De wachtlijstregels blijven daarnaast gelden. |
| Deelnamefactuur bekijken of versturen | Actie via ingelogd Beheer. | `ParticipationInvoiceService` valideert de inschrijving, het tarief en de ontvanger, en controleert vlak vóór verzending of de preview nog actueel is. Er staat geen eigen selectieve rolcontrole in deze service. |
| Mailings, ontvangerlijsten en de verzendwachtrij | Beschikbaar binnen het ingelogde Beheer. | De wachtrij heeft omgevings- en verzendinstellingen. Voor sjablonen, ontvangers en verzenden moet de centrale rolcontrole worden gekoppeld aan de afzonderlijke bedienings- en mutatiepaden. |
| Overig koor-, personen-, podium-, taak- en festivalbeheer | Aanmelding via de centrale Beheerrouter. Sommige pagina’s vragen daarnaast expliciet om een aangemelde gebruiker. | Voor deze oudere schermen is nog geen uniforme rechtentoets per actie vastgesteld. Loop bij opname in de matrix alle invoerpunten na, inclusief gekoppelde schermen en exports. |

Bronnen in de repository zijn `Amusing/Components/App.razor`, `Amusing/Components/Layout/NavMenu.razor`, `Amusing/Components/RegistrationPaymentAmount.razor`, `Amusing/Pages/Signin.cshtml.cs` en de hierboven genoemde services.

## Voorstel voor de beheerpagina

Voeg onder **Onderhoud → Gebruikers** een pagina **Rechten per rol** toe. Links staat de actienaam met één korte uitleg. De zes rollen staan als kolommen, met leesbare labels en een vaste volgorde. Gebruik een selectievakje per rol en actie. Aangevinkt betekent Toegestaan en leeg betekent Geweigerd. Laat de Administrator vóór opslaan de wijzigingen zien en meld na afloop of deze zijn opgeslagen. Een wijziging in één rol moet geen verborgen wijzigingen in andere rollen veroorzaken.

Begin met de gecontroleerde acties: betalingen wijzigen, tarieven wijzigen, beoordeling instellen, inschrijvingen wijzigen, beschikbaarheid wijzigen, planning exporteren en wachtlijst plaatsen. Gebruik aparte regels voor betaalgegevens wijzigen en tarieven wijzigen. Voeg mail-, gebruikers- en andere onderhoudsacties pas aan het instelbare gedeelte toe nadat alle relevante serverpaden zijn geïnventariseerd. Geef gebruikersbeheer en beheer van de rechtenmatrix zelf voorlopig een vaste Administrator-grens.

## Opslag en controle voor KAN-260

- Gebruik een vaste lijst actie-ID’s in code en bewaar per bekende rol en actie uitsluitend ingestelde afwijkingen. Gebruik de huidige serverregel als standaard bij een ontbrekende instelling. Een onbekende actie of een ongeldig account wordt geweigerd. De eerste publicatie zonder afwijkingen moet dezelfde uitkomst geven als de bestaande uitvoering.
- Gebruik één autorisatiecontrole voor bediening en serveracties. Controleer bij elke mutatie de actuele rollen en regels vanaf de server. Gebruik een transactie voor rechtenwijziging en auditregistratie. Leg actor, tijdstip, rol, actie en vorige en nieuwe waarde vast. Gebruik een versienummer tegen overschrijving vanuit twee open beheerschermen.
- Houd rechtenbeheer en hersteltoegang voor Administrator buiten de instelbare matrix. Bewaak ook bij account- en rolwijzigingen dat de laatste bruikbare Administrator behouden blijft. Voer die controle samen met de wijziging uit, zodat gelijktijdige wijzigingen de bescherming niet passeren.
- Leg de betekenis van meerdere rollen expliciet vast vóór implementatie. Voorstel is toestaan als minstens één rol de actie toestaat, met behoud van de bestaande strengere regel voor betaaldatum en betaald bedrag totdat de organisatie een wijziging daarvan goedkeurt.
- Test per actie toestaan en weigeren op twee niveaus. Controleer de zichtbaarheid of beschikbaarheid van de bediening en het resultaat van een directe aanroep van de bevoegde serveractie. Voeg gevallen toe voor ingetrokken rechten tijdens een sessie, twee gelijktijdige wijzigingen, rolcombinaties, het laatste Administrator-account en het bewaren van expliciet toestaan en weigeren.

De 26 bestaande tests voor betaalrechten, tariefregels en mailwachtrij-instellingen zijn geslaagd. De inventarisatie is bedoeld als ontwerp en gebruikt alleen-lezen controles op productie.

## Eerste implementatie

De pagina staat onder **Onderhoud → Rechten per rol**. Alleen een Administrator kan haar openen. De service controleert bovendien de actuele Administrator-rol in MariaDB voordat zij een matrix leest of wijzigt. De pagina toont per actie en rol een selectievakje met de status Toegestaan of Geweigerd en geeft vóór opslaan een overzicht van de voorgenomen wijzigingen.

`database/beheer/003-beheerrechten.sql` maakt de tabel voor afwijkingen, de revisie en het auditlog. De migratie is herhaalbaar. Een nieuwe installatie begint met lege afwijkingen en bestaande standaardwaarden. Wijzigingen en auditregels gaan in één transactie. Een verouderde revisie kan nieuwere instellingen niet overschrijven.

KAN-260 past opgeslagen keuzes toe op de acties in de matrix. De dev-verversing bewaart de drie matrixtabellen uit amusingdev, inclusief instellingen, revisie en auditgeschiedenis. De ingestelde afwijkingen blijven daarmee dev-specifiek. De compatibiliteitsaanpassing en de proef staan in PR #85.

Verificatie: 178 bestaande Beheer-tests geslaagd en 27 databasespecifieke tests overgeslagen in de standaardrun. De gerichte matrixproef draaide apart op een tijdelijke MariaDB-instantie en slaagde. Zij controleerde migratieherhaling, toegangsweigering, opslaan, revisieconflict, het opslaan van beide keuzes en de bijbehorende auditregels.

## KAN-260 · Rechten toepassen

De server leest de actuele Beheerrollen en opgeslagen rechten op het moment van de actie. De inschrijvings- en groepsschermen gebruiken dezelfde regels voor hun knoppen. De tarief- en beoordelingsschermen gebruiken de schrijfstatus uit hun services. Bij weigering blijven inschrijvingsgegevens en beschikbare tijden in de overzichten zichtbaar. Een wijziging van beschikbaarheid vanuit het algemene inschrijvingsformulier vereist ook het specifieke beschikbaarheidsrecht. Wachtlijstplaatsing en terugzetten op de wachtlijst gebruiken dezelfde instelling.

Naar aanleiding van acceptatie kan standaard alleen een account met de enkelvoudige rol Penningmeester de betaaldatum en het bedrag wijzigen. De eerdere Administrator-standaard is aangepast. Een expliciete keuze kan die actie voor een andere enkelvoudige rol toestaan. De bestaande weigering bij een combinatie van rollen geldt ook dan. Voor tarieven blijft toestemming via een van de toegekende rollen voldoende. Andere acties gebruiken eveneens toestemming via minstens één rol. Rechtenbeheer zelf blijft voorbehouden aan Administrators.

De rol PR mag standaard de reguliere gegevens van een bestaande inschrijving wijzigen. Koor inschrijven, bevestigen en afhaken zijn onafhankelijke rechten. De eerste acceptatieproef liet zien dat de oude standaarden ook beschikbaarheid en wachtlijst toestonden bij PR. Standaard staan die voor PR nu uit. Een eventuele expliciet opgeslagen keuze voor een actie blijft leidend. Het blokkeren van beschikbaarheid geldt ook voor de velden in het algemene wijzigingsscherm.

Beheer gebruikt de tabellen van migratie `003-beheerrechten.sql`. Die migratie moet al aanwezig zijn bij publicatie. Voor acceptatie op dev: wijzig de betaaldatumrechten voor een testrol en open opnieuw zowel Inschrijvingen als Groepen. Controleer de bewerkbaarheid en wijzig de rechten terug naar de gewenste waarde. Controleer ook een apart recht zoals planningexport of beschikbaarheid.
