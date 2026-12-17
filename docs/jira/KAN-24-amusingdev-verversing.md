# KAN-24 · Wekelijkse verversing van amusingdev

## Doel en planning

Ververs de gedeelde database van dev.beheer en dev.mijn elke vrijdag om 03.00 uur in Europe/Amsterdam. Beide portalen gebruiken na afloop `amusingdev`. Productie blijft bereikbaar en de taak leest alleen uit `amusing`.

De VPS draait MariaDB 10.11.19 en beide dev-services zijn actief. De drie KAN-39-timers staan om 00.00 uur gepland. Controleer bij elke uitvoering ook of er nog een dev-opruimtaak of release loopt. De bestaande handmatige verversing verwijdert het doelschema vóór import en is ongeschikt voor automatische uitvoering.

## KAN-25 · Verversing en herstel

1. **Voorcontrole.** Neem een exclusief slot dat ook dev-deploys en handmatige verversingen respecteren. Controleer serveridentiteit, exacte database- en servicenames, vrije ruimte voor kandidaat en herstelkopie, en de effectieve aansluitingen van beide dev-apps en dev-opruimtaken. Gebruik afzonderlijke MariaDB-accounts voor de productie-export, de verwerking in het afgeschermde kandidaatschema en de uiteindelijke vervanging van dev. De exportgebruiker krijgt uitsluitend de benodigde leesrechten op `amusing`. De schrijvende accounts hebben geen productierechten. Test rechten en doelbinding met dezelfde accounts als de taak en de applicaties.
2. **Maak een kandidaat.** Lees een consistente snapshot met `mariadb-dump --single-transaction --quick --skip-lock-tables` voor InnoDB. Breek af bij andere tabelengines of een gelijktijdige productiemigratie. Schrijf eerst naar een beveiligd tijdelijk bestand, controleer exitcodes en importeer in een niet door applicaties gebruikt schema. Exporteer zonder `--databases`, globale grants, events, routines of triggers. Inventariseer ook views en schema-overstijgende verwijzingen. Bij dergelijke objecten moet vooraf vaststaan hoe ze veilig op het dev-schema worden ingericht. Gebruik geen globale zoek-en-vervangactie in een SQL-dump.
3. **Pas schema en gegevens aan.** Bepaal de verwachte schemaversie uit de daadwerkelijk geïnstalleerde dev-releases. Controleer per release welke migraties uit `database/mijn`, `database/beheer` en `database/mail` nodig zijn. Leg expliciet vast welke dev-only schema- en rechtenbestanden gelden. Draai uitsluitend ontbrekende migraties in volgorde en controleer kolommen, indexen en rechten. Behoud de sleutels, relaties en herkenbare gegevens van koren, personen en contactpersonen. Geautoriseerde gebruikers van de organisatie moeten in dev dezelfde persoon of hetzelfde koor kunnen terugvinden om een wijziging te oefenen. Neem geen live inloggegevens, sessies, herstelcodes, betaalgeheimen of API-sleutels over. Maak testidentiteiten en fixtures reproduceerbaar en controleer beide apps met een vaste testrol. Importeer geen productie-mailwachtrijen of reserveringen uit het gedeelde mailbudget in de actieve dev-toestand. Controleer verwijzingen naar historische afbeeldingen op een toegestane dev-opslag of alleen-lezen bron.
4. **Scherm mail af vóór de eerste start.** Controleer effectieve systemd-configuratie, inclusief environment-bestanden en drop-ins, en alle verzendpaden in Beheer en Mijn. Dek ook wachtwoordherstel, uitnodigingen, facturen, bulkmail en achtergrondwerkers af. Gebruik lokale, geïsoleerde opvang en blokkeer uitgaande SMTP/API-mail voor beide dev-services op infrastructuurniveau. Verifieer met synthetische ontvangers dat elk pad opvangt of gecontroleerd weigert. Log uitsluitend het resultaat per pad. Een instelling als `TestSmtpEnabled` alleen is onvoldoende. Bij een afwijking blijft de kandidaat offline.
5. **Leg een herstelpunt vast.** Stop alleen `amusing-dev.service`, `amusing-mijn-dev.service` en betrokken dev-taken voor het vervangingsvenster en controleer dat er geen dev-schrijvers meer zijn. Maak daarna een back-up van het bestaande `amusingdev`. Bewaar ook het releasespoor en de verwijzingen naar de bijbehorende dev-configuratie. Valideer de back-up met een proefrestore naar een afgeschermd doelschema en controleer tabellen, fixtures en schema. Ga pas verder als zowel kandidaat als herstelpunt de controle doorstaan. Beperk leesrechten op dumps tot het uitvoeraccount en houd ze op de VPS. Verwijder de ruwe productiesnapshot na verwerking. Bewaar ten minste het laatste gevalideerde dev-herstelpunt tot een nieuw herstelpunt aantoonbaar bruikbaar is.
6. **Vervang en verifieer.** De apps behouden hun bestaande databasenaam. Vervang `amusingdev` met de gevalideerde kandidaat terwijl de dev-schrijvers gestopt zijn. MariaDB-DDL heeft impliciete commits. Sla daarom vóór vervanging de voortgangsfase en het herstelpunt persistent op, zodat ook na een herstart duidelijk is of herstel nodig is. Start de dev-apps met mailopvang actief. Verifieer de effectieve verbinding, aanmeldingen en een representatieve schema-afhankelijke pagina op beide portalen. Zet dev-opruimtaken pas terug aan wanneer beide apps geslaagd zijn. Bij fouten vóór vervanging hervat de taak de oorspronkelijke dev-omgeving. Bij fouten tijdens of na vervanging zet de taak dev terug naar het gevalideerde herstelpunt en herhaalt zij dezelfde checks. Mislukt het herstel, houd de dev-schrijvers gestopt en meld dat handmatig herstel nodig is. Bij een afgebroken proces of hostherstart houdt een persistente startblokkade beide dev-apps en dev-taken tegen totdat de vastgelegde fase is afgehandeld.

Een afzonderlijke proefmodus maakt en controleert de kandidaat en het herstelpad in geïsoleerde schema’s. Die modus stopt geen services, schrijft niet naar `amusingdev` en doet geen mailuitstuur. Start de implementatietest met synthetische data en forceer ten minste een importfout, een onderbreking tijdens vervanging, een mislukte app-check, een onveilig mailprofiel en een gelijktijdige start. Controleer dat de oorspronkelijke gegevens na iedere relevante fout beschikbaar zijn.

## KAN-26 · Timer, signalering en ingebruikname

Gebruik een systemd-oneshot op de VPS met een begrensde looptijd en een afzonderlijke timer:

```ini
[Timer]
OnCalendar=Fri *-*-* 03:00:00 Europe/Amsterdam
AccuracySec=1s
Persistent=false

[Install]
WantedBy=timers.target
```

Met `Persistent=false` veroorzaakt een gemiste nacht geen onverwachte verversing overdag. Controleer wel via monitoring of na het geplande venster een geslaagde run is geregistreerd, zodat ook een gemiste of uitgeschakelde timer opvalt. Voor een mislukte run probeert de `OnFailure=`-unit herstel af te ronden. Zij schrijft het resultaat met tijdstip naar het systemd-journal en het statusbestand. De systeemmelding blijft buiten de mailpaden van Mijn en Beheer. Journal en meldingen mogen geen SQL-dumps, records, adressen of secrets bevatten.

De kalender is op de VPS gecontroleerd met `systemd-analyze calendar`: 18 december 2026 om 03.00 CET en 2 juli 2027 om 03.00 CEST. De effectieve databaseaccounts, rechten, app- en mailcontroles, foutmelding en herstel worden pas bewezen in de uitvoerbare proef. Leg die resultaten vast vóór de eerste overschrijving. Voer na akkoord eerst één begeleide verversing uit en activeer de timer pas na acceptatie van die run. Controleer daarna de eerste geplande uitvoering en beide portalen.

Voor akkoord vóór ingebruikname: welke organisatiegebruikers toegang krijgen en welke dev-accounts en fixtures herbouwd worden, welk beheerteam foutmeldingen ontvangt en welk vervangingsvenster voor een eerste begeleide uitvoering past.

## Uitvoerbaar script en integratie

`scripts/database/refresh-dev.py` is de MariaDB-coördinator. Het vereist Linux, een expliciete lokale MariaDB-socket, drie afzonderlijke clientoptiebestanden met als eigenaar het uitvoeraccount en rechten 0600, en een private statusmap met rechten 0700. De vaste doelschema’s zijn `amusingdev`, `amusingdev_candidate` en `amusingdev_checkpoint`. Voor synthetische tests accepteert de coördinator ook het vaste paar `kan24_fixture_source` en `kan24_fixture_dev`. Gebruik voor de proef uitsluitend het synthetische paar in een aparte MariaDB-instantie.

Het JSON-configuratiebestand bevat `socket`, `source`, `target`, `accounts` (absolute paden onder de sleutels `source`, `stage` en `target`) en `hooks` (absolute paden naar uitvoerbare bestanden). Iedere hook ontvangt één argument met de schemanaam. Een exitcode ongelijk aan nul breekt de stap af. De VPS-specifieke hooks worden vóór ingebruikname ingericht en gereviewd.

| Hook | Verantwoordelijkheid |
| --- | --- |
| `preflight` | Identiteit van host en database, effectieve rechten, opslagruimte, migratie- en releasevrij venster, inventaris van uitgesloten databaseobjecten en mailblokkade controleren. |
| `prepare` | Alleen de kandidaat migreren, herkenbare koor- en contactgegevens behouden, dev-accounts opbouwen en productiegeheimen en verzendtoestand verwijderen. |
| `restore-objects` | Installeer de vooraf gecontroleerde dev-triggers en procedures in het opgegeven schema en herstel waar nodig de bijbehorende rechten. Gebruik gebonden dev-definers zonder productierechten. |
| `check` | Kandidaat, bestaand doel en proefrestore controleren op bruikbaarheid en integriteit. Controleer ook dat de objectdefinities van het bestaande doel overeenkomen met de herstelset vóór een vervanging. |
| `quiesce` | Eerst een persistente, door systemd afgedwongen startblokkade plaatsen en daarna alle dev-schrijvers stoppen. Herhaalbaar bij gedeeltelijke uitval. |
| `probe` | Onder de startblokkade de beoogde database, rechten en rooktests verifiëren via een afgeschermde alleen-lezen controle. Houd uitgaande mail geblokkeerd. |
| `resume` | Dev veilig en herhaalbaar hervatten, ook als `quiesce` gedeeltelijk is uitgevoerd of als hervatten zelf onderbroken werd. Verifieer servicegezondheid en behoud de mailblokkade. |

`preview` maakt en controleert alleen de kandidaat. `execute` maakt ook een gevalideerde back-up van het gestopte doel en vervangt daarna pas het doelschema. Gebruik na een onderbreking eerst `recover` met dezelfde configuratie en statusmap. Een lopend subprocess houdt het slot vast zodat herstel pas kan starten nadat de oude import gestopt is. Het herstelpunt en de fase worden vóór destructieve DDL naar schijf gesynchroniseerd. De fase blijft beschikbaar als herstel of hervatten faalt.

```bash
bash scripts/database/test-refresh-dev.sh
```

De test start een eigen MariaDB-instantie met `--skip-networking` in een tijdelijke map. Hij gebruikt synthetische records en controleert de proefmodus, een SQL-fout na gedeeltelijke import, herstel met een nieuw proces na SIGKILL en een geslaagde verversing. De SIGKILL-proef simuleert een abrupt afgebroken runner. De koppeling van de persistente startblokkade aan de echte dev-services vereist nog een afzonderlijke VPS-proef vóór ingebruikname.

## VPS-controle van 15 december 2026

Beide actieve dev-processen wijzen naar `amusingdev`. Beheer heeft de mailwachtrij aan. Mijn draait met testmodus en test-SMTP naar de Postfix-listener op loopback. Deze instellingen bewijzen op zichzelf geen volledige uitgaande blokkade. Controle van de rechten per databaseaccount en afscherming van alle mailpaden blijven vereist.

`inventory-refresh-objects.sql` inventariseert de objecten via een administratief account met zicht op beide schema’s. Op de VPS bevatte `amusing` 50 InnoDB-tabellen en `amusingdev` 49. Beide hadden vier triggers en elf procedures. Negen procedures gebruiken in dev `SQL SECURITY INVOKER` en in productie `DEFINER`. De uitvoerbare verversing van `amusingdev` is geblokkeerd totdat de dev-objecten met hun juiste rechten zowel in de kandidaat als in de herstelkopie behouden blijven. Verifieer die objecten in een geïsoleerde proef, inclusief de triggers voor planningswaarschuwingen. Behoud de dev-varianten en inspecteer verwijzingen en definers vóór uitvoering.

De startvoorwaarde staat in `scripts/database/kan24-dev-start.conf`. Gebruik die bij toekomstige installatie als drop-in voor de twee dev-apps en de instanties `amusing-mijn-retention@dev-requests.service` en `amusing-mijn-retention@dev-mail.service`. Laat de generieke retentie-unit buiten die installatie. Maak de private persistente map `/var/lib/amusing-refresh` beschikbaar voor de uitvoerende beheerder. De scriptadapter accepteert de opdrachten `check-dev-gate amusingdev`, `quiesce-dev amusingdev` en `resume-dev amusingdev`. Hang ze via afzonderlijke wrappers aan de verversingshooks. De adapter controleert via systemd de geladen, ontkennende bestandsvoorwaarde op alle vier units. Herstart van de opruimtaken volgt hun eigen timer.

Een tijdelijke systemd-testunit op dezelfde VPS ging niet aan toen het blokkadebestand bestond en startte nadat het bestand werd verwijderd. Die unit en het testbestand zijn verwijderd. Test de werkelijke vier units en hun controles bij de begeleide ingebruikname. De drop-ins zijn nog niet op de apps geïnstalleerd.

## Proef met databaseobjecten en mailisolatie

- De synthetische MariaDB-proef gebruikt gecontroleerde DDL via `restore-objects`. Na een gedeeltelijk mislukte import en na SIGKILL werken de trigger en de procedure met `SQL SECURITY INVOKER` opnieuw. Het testaccount mag selecteren, invoegen en de procedure uitvoeren. Verwijderen en lezen uit het bronschema blijven geweigerd. De proef controleert dit met het testaccount zelf.
- Een aparte MariaDB-instantie zonder TCP-listener herstelde tweemaal een schema-export van het echte dev-schema met `--no-data --routines --triggers --skip-events --skip-lock-tables`. De export bevatte geen rijen. De vier triggerdefinities en elf proceduredefinities, definers en beveiligingsmodi kwamen vóór en na herstel overeen. Dit controleert de DDL. Uitvoering met de echte defineraccounts en applicatierechten vergt nog de beheerde herstelset.
- `sudo python3 scripts/database/test-mail-isolation.py` probeert op de VPS vanuit tijdelijke systemd-units uitsluitend verbinding te maken met eigen lokale testlisteners. De controle zonder blokkade kon beide listeners bereiken. Met `IPAddressDeny=any` of `RestrictAddressFamilies=AF_UNIX` werd TCP via IPv4 en IPv6 geblokkeerd en bleef de Unix-socket bereikbaar. Er zijn geen berichten verzonden. Voor invoering op de webservices moeten hun TCP-afhankelijkheden eerst worden afgevangen en moet de mailblokkade met de echte serviceconfiguratie worden beproefd. De bestaande dev-services gebruiken TCP en hebben deze proefinstellingen niet gekregen.

## Handmatige proef met echte snapshots

`bash scripts/database/test-refresh-snapshots.sh` draait op de VPS als beheerder met `sudo -n` voor de leesacties. De proef leest consistente snapshots van productie en dev via de lokale socket. De proefdatabase draait met een eigen datamap, eigen socket en uitgeschakeld netwerk. Er is geen portaal of mailproces op aangesloten. De tijdelijke bestanden blijven privé op de VPS en worden na afloop verwijderd.

Op de VPS is een echte productiesnapshot geïmporteerd in het geïsoleerde doelschema. De vier dev-triggers en elf procedures zijn daarop teruggezet. Daarna is de eerdere dev-snapshot teruggezet. De objectdefinities kwamen overeen en de hash van de geordende data-export bleef gelijk. Deze proef verifieert de migratievrije databasestappen met echte snapshots. De actieve dev-database, services en timer zijn bij de proef ongemoeid gebleven.

Een metadata-controle vond geen directe globale of productie-schema-, tabel- of kolomrechten voor de effectieve dev-appaccounts. Dat laat de controle op rollen en rechten via routines en definers open. Voor aansluiting op de portalen moeten de afgesproken dev-accounts en toegangsbeperkingen worden ingericht. Productie-inloggegevens, tokens en verzendtoestand horen niet in de aangeboden kopie. De uitgaande mailblokkade moet vervolgens met de echte services werken zonder hun vereiste verbindingen te verbreken.

## Herkenbare gegevens voor de oefenomgeving

Organisatiegebruikers gebruiken dev ook om een wijziging te oefenen vóór ze die in productie doen. Behoud daarom namen, contactgegevens en bestaande relaties. Bied de kopie alleen aan geautoriseerde dev-gebruikers aan en zorg vóór aansluiting van de portalen voor herkenbare dev-aanduidingen, uitsluitend dev-inlogmogelijkheden en een geverifieerde uitgaande mailblokkade. Een oefenwijziging kan bij de volgende verversing verdwijnen.

De geïsoleerde snapshotproef vergelijkt de datahash van de koren-, personen- en contacttabellen vóór en na het voorbereiden van de kandidaat. Die hash bleef gelijk. De proef sloot de wachtwoordtabel van Mijn, tijdelijke aanvragen en mailwachtrijen uit van de data-export. De productiecredentials van Beheer werden in de geïsoleerde kandidaat gewist. Het uitkomstbericht bevat alleen de controlestatus.

## Uitgaande mail op de oefenportalen

Publiceer de dev-assemblies met `scripts/publish-dev-assembly.ps1 -BlockOutboundMail`. De optie activeert `Amusing__BlockOutboundMail=true` via een drop-in voor de gekozen dev-unit. De publish controleert de actieve instelling, DLL-hash, nieuwe proces-ID en lokale HTTP-respons. Bij een mislukte verificatie herstelt het script de vorige DLL en verwijdert het een nieuw aangemaakte drop-in.

Mijn bewaart berichten in de bestaande testopvang met een ongeldig ontvangeradres. Beheer stopt verwerking van de mailwachtrij, blokkeert directe SMTP-verzending en kan wachtwoordherstel lokaal opvangen. De twee gerichte tests gebruiken elk een lokale TCP-listener als bewijs dat de SMTP-verbinding uitblijft. Ze verzenden geen berichten. De blokkade dekt de applicatiepaden en staat los van de eerder geteste netwerkisolatie in tijdelijke systemd-units.

## Eerste begeleide verversing

De begeleide proef is op 15 december 2026 gestart met `sudo bash /var/lib/amusing-refresh/bin/refresh-live-dev.sh execute`. Deze handmatige route gebruikt een kopie in een tweede MariaDB-instantie zonder TCP. De twee webservices en de twee dev-opruimservices worden pas gestopt nadat de kandidaat gereed is. De persistent opgeslagen fase en het gevalideerde herstelpunt worden vastgelegd vóór het vervangen van `amusingdev`. Voor een afgebroken run gebruikt beheer `sudo bash /var/lib/amusing-refresh/bin/refresh-live-dev.sh recover`. De wekelijkse timer wordt hiermee niet geïnstalleerd of gestart.

Bij de eerste poging kwam de HTTPS-proef te vroeg en gaf de proxy HTTP 502. De terugval naar het vorige dev-schema is uitgevoerd en beide services kwamen terug. De HTTPS-proef wacht nu op bereikbaarheid. Bij de tweede poging zijn de kopie met herkenbare koor- en contactgegevens, de vier dev-triggers en elf procedures geplaatst. Beide nieuwe oefenaccounts kregen via publiek HTTPS een beveiligde sessie en laadden een afgeschermde pagina. Ook de productiecontroles op Beheer en Mijn gaven HTTP 200.

De procedure houdt productiewachtwoorden tegen door de hashes uit de kandidaat te verwijderen. Alleen bestaande dev-bcrypt-hashes die niet in de productiesnapshot voorkomen en waarvan identiteit en ID overeenkomen, worden teruggezet. Beide portalen kregen daarnaast een nieuw oefenaccount. De tijdelijke wachtwoorden zijn aan de beheerder overgedragen via een privébestand. Het gevalideerde herstelpunt staat afgeschermd op de VPS. De wekelijkse taak gebruikt dezelfde oefenaccounts uit een alleen voor root leesbaar bestand. De bestaande wachtwoorden blijven bruikbaar.

## Wekelijkse uitvoering

Na acceptatie van Mijn en Beheer is `amusing-dev-refresh.timer` op de VPS ingeschakeld. De eerste geplande start is vrijdag 18 december 2026 om 03.00 uur Nederlandse tijd. Tijdens installatie is een kandidaat met de vaste oefenaccounts succesvol opgebouwd via `preview`. Die opdracht vervangt de bestaande dev-database niet. Een opzettelijk falende tijdelijke systemd-unit activeerde dezelfde herstel- en meldunit. De testmelding is teruggevonden in het journal en het statusbestand.

De timer bouwt de oefendatabase elke vrijdag opnieuw op. Wijzigingen die gebruikers tussentijds in dev oefenen, worden bij een succesvolle verversing vervangen door de productiegegevens van dat moment. Controleer de volgende uitvoering met `systemctl list-timers amusing-dev-refresh.timer` en `journalctl -u amusing-dev-refresh.service`. Bij succes wordt `/var/lib/amusing-refresh/last-success` bijgewerkt. Fouten staan onder `journalctl -t amusing-dev-refresh` en in `/var/lib/amusing-refresh/last-failure`. De timer haalt een gemiste nacht niet overdag in.

## Dev-rechtenmatrix behouden

Vanaf KAN-259 behandelt de verversing `beheer_permission_revision`, `beheer_role_permission` en `beheer_role_permission_audit` als één dev-gegevensset. De scriptcontrole accepteert nul of drie van deze tabellen. Andere schema-afwijkingen blijven onder de bestaande controles vallen. Als productie dezelfde tabellen krijgt, blijven de versie, instellingen en auditregels uit de bestaande dev-database leidend voor dev.

Bij uitvoering worden de tabellen in één consistente export meegenomen nadat de dev-schrijvers zijn gestopt. De import in de geïsoleerde kandidaat wordt vergeleken met die export. Bij verschil stopt de verversing voordat de actieve database wordt vervangen. De preview verifieert dezelfde export en import zonder de dev-services te stoppen. De preview op de VPS is geslaagd na installatie van de migratie.
