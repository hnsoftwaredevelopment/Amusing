# KAN-146 — Factuur- en betalingskolommen

In beide inschrijvingsschermen staan Factuurdatum, Betaald (bedrag of Nee), Betaaldatum, Bevestigd (datum of Nee) en Afgehaakt (datum of Nee). De dubbele losse datumkolommen voor bevestiging en afhaken zijn vervallen. Het betaalde bedrag opent de bestaande betalingsdialoog. De andere statusacties en de beschikbaarheidsbewerking blijven behouden. Beoordeling is uit het overzicht en de exports verwijderd. De nieuwe financiële kolommen staan ook in Excel, CSV en PDF.

## Bron en signalering

De factuurdatum, het gefactureerde bedrag en de uiterste betaaldatum komen uit de opgeslagen notagegevens van Mijn: mijn_deelname_notas.gegevens en de oorspronkelijke/bijgewerkte nota's in mijn_inschrijfmail.nota_gegevens. De nieuwste IssuedOn wordt gekozen; bij dezelfde datum krijgt de laatste notaregistratie voorrang. Kopienota's tellen niet mee en starten geen nieuwe betaaltermijn.

De betalingsvoorwaarden volgen de nota, inclusief een vastgelegde betaaldatum bij plaatsing vanaf de wachtlijst. Ontbreekt die termijn in een oudere nota, dan geldt de bestaande regel: zes weken na inschrijving, met de sluitingsdatum als maximum, of de vastgelegde plaatsingstermijn. Ontbreekt een opgeslagen factuurdatum, dan wordt die niet uit de inschrijfdatum verzonnen. Een onbekende factuurdatum of onbekend betaald bedrag wordt als — getoond.

- Factuurdatum wordt rood vanaf de dag na de uiterste betaaldatum, zolang een bedrag openstaat. De uiterste datum zelf is nog op tijd. De tooltip toont de uiterste betaaldatum.
- Een bekende deelbetaling blijft na de termijn achterstallig, ook wanneer al een betaaldatum is ingevuld.
- Volledige betaling en overbetaling zijn niet achterstallig. Een betaald bedrag dat afwijkt van de nota wordt wel rood, dus ook een overbetaling.
- Een historische registratie met betaaldatum maar onbekend betaald bedrag blijft als betaald behandeld; er wordt geen bedrag afgeleid of een onterechte afwijking gemeld.

Het bedrag Te betalen volgt de laatste opgeslagen nota. Wanneer nog geen nota bestaat, blijven de editieprijzen zichtbaar. Er worden geen gegevens of termijnen gewijzigd door het tonen van dit overzicht.

## Verificatie

Veertig gerichte unit- en querycontroles zijn geslaagd, inclusief de termijn-grensdatum, deelbetaling, volledige betaling, overbetaling en onbekende historie. Een integratietest controleert beide schermen met een oorspronkelijke nota, een latere bijgewerkte nota en een nog latere kopienota: het juiste bedrag en de oorspronkelijke uiterste betaaldatum blijven behouden. De bestaande registratiebewerking blijft getest.

De wijzigingen bouwen voort op KAN-113 in PR62. Geen nieuwe databasemigratie nodig naast de al toegepaste migratie025 voor betaald_bedrag. Productiepublicatie en verdere rechten-/boekingsafspraken blijven afzonderlijk werk.


## Dev-publicatie

Gepubliceerd op dev.beheer op 26 november 2026. De binary-hash, een nieuw serviceproces en de healthcheck zijn gecontroleerd. Back-up: /var/backups/kan146-columns.iN2sL9Xz. Ingelogde browsercontrole met een tijdelijk account bevestigt alle vijf kolommen, het ontbreken van Beoordeling en de vier afzonderlijke bewerkingsdialogen. Er zijn geen koorgegevens opgeslagen en het tijdelijke account is verwijderd. Dev.mijn hoefde voor deze weergavewijziging niet opnieuw gepubliceerd te worden. Geen database- of productieaanpassingen uitgevoerd in deze stap.


## Compacte weergave en datumvoorstellen

Bij geen betaling staat Nee in plaats van het eerdere streepje. Een bekende betaling toont het bedrag; een historische betaaldatum zonder bekend bedrag toont Ja (bedrag onbekend). Bevestigd en Afgehaakt tonen hun opgeslagen datum of Nee, met dezelfde klikacties als voorheen. De exports behouden getypeerde bedragen en datums voor sorteren en rekenen en bevatten geen dubbele status-/datumkolommen.

Bij het openen van Betaling, Bevestiging of Afhaken wordt alleen de datum van die actie vooraf ingevuld met vandaag volgens Europe/Amsterdam als nog geen datum bekend is. Een bestaande datum blijft behouden. Voorstellen worden pas bij Opslaan vastgelegd. Acht gerichte tests en ingelogde browsercontrole zijn geslaagd, inclusief het datumvoorstel en het ontbreken van dubbele kolommen. Gepubliceerd op dev.beheer; back-up /var/backups/kan146-columns.KLsxmGHJ. Productie ongewijzigd.


## Praktijkakkoord 26 november 2026

De gebruiker heeft de volledige huidige dev-uitvoering goedgekeurd, inclusief de gecombineerde status-/datumkolommen en de datumvoorstellen. KAN-113 is klaar voor merge via PR62. De wijzigingen zijn op dev gepubliceerd; merge en productiepublicatie zijn nog niet uitgevoerd. Alle code is gecommit en gepusht. Het overige werk in KAN-146 (onder meer verdere rol-/boekingsafspraken) blijft apart staan. Volgende geplande uitvoeringsstap: KAN-114; vandaag wordt geen nieuw ticket gestart.

## Definitieve afspraken en betaalrechten - 28 november 2026

De bovenstaande kolommen en dialogen zijn inmiddels via PR62 gemerged en op productie gepubliceerd. Herbert heeft de resterende afspraken vastgesteld:

- Alleen Beheerrollen penningmeester en Administrator (codewaarde admin) mogen betalingen wijzigen. Overige rollen zien dezelfde bedragen, datums en rode signalering zonder betaalbewerkknop. Andere inschrijvingsacties houden hun bestaande rechten.
- Er komt geen boekhoud- of transactieregister. Ontvangen bedrag is het laatst door de penningmeester ingevoerde eindtotaal, met de daarbij ingevoerde datum. Een correctie vervangt de vorige waarde; bedragen worden niet opgeteld. Bij terugbetaling kan ook een lager totaal of nul met datum worden vastgelegd.
- Te betalen blijft afkomstig uit de laatste oorspronkelijke/bijgewerkte nota. Een gewijzigde inschrijving overschrijft niet het geregistreerde ontvangen bedrag of de datum. Verschillen blijven rood, ook als het ontvangen bedrag hoger is dan de nieuwe nota.
- De bestaande betalingsdialoog blijft behouden; de eerder voorgestelde checkbox is achterhaald door de geaccepteerde bedrag-/datumweergave.

De server leest bij iedere betaalwijziging de actuele Beheerrol opnieuw binnen de transactie. Een nog openstaand formulier geeft dus geen recht op opslaan nadat een rol is ingetrokken. Manipuleren van het scherm of een andere actie gebruiken geeft evenmin schrijfrecht op betaalvelden. De ongebruikte oudere betaalstatusmethode met een onbeschermde en vast op amusing gerichte query is verwijderd; de gedeelde service met rechtencontrole is de betaalwijzigingsroute.

De nieuwe regressietest is eerst uitgevoerd op de oude code en faalde doordat een algemene rol een betaling kon opslaan. Na herstel worden alle overige rollen afgewezen; admin en penningmeester kunnen totale bedragen vervangen, inclusief nul, en een rolwijziging wordt direct afgedwongen. De controle gebruikt een geïsoleerde tijdelijke database, zonder productie-/dev-gegevens te corrigeren of mail te versturen. KAN-163 en KAN-164 volgen respectievelijk uitvoering en verificatie van het resterende deel van KAN-146.

## Verificatie en nieuwe dev-publicatie - 28 november 2026

- Beheer: 155 tests geslaagd, 22 bestaande databasegebonden skips. De 19 financiële unitcontroles omvatten de rolmatrix, bedragen en termijnsignalering.
- Vier gerichte geïsoleerde tests geslaagd, nul skips: onbevoegde writes zonder wijziging/auditregel, beide toegestane rollen, intrekken van rechten, totaalcorrectie inclusief nul, datumbehoud, bescherming van andere velden en beide grids met hoger/lager/gelijk nieuw factuurbedrag. De ontvangen waarde wordt niet door een gewijzigde nota vervangen.
- Dev.beheer: DLL-SHA256 `0d05720efdfcaba192163bb5dd28c9bcb255e9ad78d0acd2aeb965eca9db1ef8`, nieuwe PID 143879 en HTTP 200. Backup `/home/groups/svp/dev.beheer.amusing-hengelo.nl/www/Amusing_backup_20261128-175653`. Configuratie behouden; geen databaseverversing of migratie.
- Browsercontrole in beide overzichten: admin en penningmeester hebben een werkende betaalactie; algemeen ziet het bedrag zonder die actie. In het fictieve koor is 80 vervangen door 35 met de gewijzigde datum, waarna database en UI overeenkomen. De controle wacht expliciet op het laden van de groepsinschrijvingen. Alle fixtures zijn opgeruimd en er zijn geen mails aangevraagd.
- Handleiding: betaalrechten, laatste totaalcorrectie en actuele screenshots toegevoegd. Nog steeds twaalf pagina's; alle pagina's gerenderd en visueel beoordeeld. PDF-SHA256 `129a60e8c96de36771153906dedc5b4b49b2ef5b6fd4f843cb6a4493f86bb253`. De PDF is op dev bijgewerkt en via de ingelogde download bytegelijk gecontroleerd. De Markdown en afbeeldingen zijn naar Obsidian gespiegeld nadat is gecontroleerd dat er geen eigen tekstwijzigingen van Herbert waren.

[PR 68](https://github.com/hnsoftwaredevelopment/Amusing/pull/68) bevat het resterende werk. Eigen review van de servicecontrole, beide gridtemplates, de dialoog en regressies geeft geen blokkerende bevindingen. Gebruikersacceptatie en productiepublicatie zijn nog open; productie en dev.mijn zijn in deze stap niet gewijzigd.

## Reviewaanvullingen vóór productiepublicatie

CodeRabbit meldde drie punten op PR68. De geldige dialoograce is opgelost: registratie en betaalrechten worden eerst samen geladen, daarna wordt de volledige dialoog in één synchroon blok bijgewerkt. Een ouder verzoek kan de meest recente selectie niet overschrijven; sluiten of opslaan annuleert nog lopende openingen. Twee gerichte tests controleren dat er geen onvolledige of verouderde registratie wordt gepubliceerd en dat annuleren werkt.

De browserhulp zoekt bij een verloren INSERT-respons ontbrekende fixture-ID's op via de vooraf gegenereerde unieke namen. Zowel de gerelateerde data als accountverwijdering houden de identiteitscontrole. Offline tests controleren de verloren-ID-route en doorlopende accountopruiming na een fout bij kooropruiming.

De hoofdletteropmerking is niet van toepassing op de actuele inlogroute: CustomAuthenticationService.ValidateUserAsync voert al Trim().ToLowerInvariant() uit voordat LoginModel.Role bij Signin.cshtml.cs aankomt. De browsercontrole gebruikt aanvullend Penningmeester als opgeslagen rolwaarde. De volledige Beheer-suite telt na deze aanvulling 157 geslaagde tests en 22 bestaande databasegebonden skips.

## Productiepublicatie - 28 november 2026

Op expliciet akkoord van Herbert is PR68 gemerged als `79877229be329dcc78512ed32023a425c3fcc231`. De samengevoegde applicatiebron is vergeleken met de op dev gecontroleerde publicatie en is gelijk. De geldige CodeRabbit-bevindingen zijn hersteld, de onterechte claimnormalisatiebevinding is met de aanroepketen onderbouwd, en alle drie reviewthreads zijn afgehandeld. CodeQL (C#, JavaScript/TypeScript en Python) en GitGuardian zijn geslaagd.

Beheer is op productie gestart om 18:22 CET met DLL-SHA256 `9fb5c5e7b52764a6878b2194320ba706f49c75f36619339d5d3bfb9470dd8204`, nieuwe PID 145959 en backup `/var/backups/amusing-kan146.jTMCRM`. Alle appsettings-checksums zijn behouden. De veilige configuratiecontrole bevestigt database amusing, productie-mailinstellingen en ingeschakeld wachtwoordherstel. Geen migratie, databaseverversing of nieuwe Mijn-publicatie.

De productie-browsercontrole heeft in beide overzichten de betaalactie voor admin en Penningmeester gecontroleerd en de afwezigheid ervan voor algemeen. Hiervoor zijn alleen tijdelijke Beheeraccounts gebruikt; bestaande inschrijvingen en betalingen zijn uitsluitend bekeken. In het kooroverzicht is rekening gehouden met meerdere historische inschrijvingen. Tijdelijke accounts en lokale testbestanden zijn opgeruimd. Er zijn geen echte betalingen aangepast en geen testmails aangevraagd.

De PDF is in productie ingelogd bekeken en gedownload; het bestand is bytegelijk aan de gecontroleerde bron (SHA256 `129a60e8c96de36771153906dedc5b4b49b2ef5b6fd4f843cb6a4493f86bb253`). Anonieme toegang wordt geweigerd en byte-rangeverzoeken werken. Beide download-/bekijkknoppen passen op een smal scherm. Geen unhandled exceptions of fail-meldingen geconstateerd in het servicejournal na publicatie.

KAN-146, KAN-163 en KAN-164 zijn hiermee gereed voor afsluiting. Het toekomstige instelbare rollenbeheer blijft afzonderlijk als lage-prioriteitswens onder KAN-258 staan.
