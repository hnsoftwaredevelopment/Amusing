# KAN-109 - Handleiding voor de organisatie

De gebruikershandleiding is `Handleiding-Amusing.md`. De gegenereerde PDF staat bewust in Git onder `Amusing/Documentation/Handleiding-Amusing.pdf`, zodat iedere publicatie de gecontroleerde versie meeneemt. Beheer biedt die buiten wwwroot aan via de geauthenticeerde route `/handleiding.pdf`; `?downloaden=true` voegt een downloadbestandsnaam toe. De pagina `/Handleiding` biedt beide knoppen en een ingebouwde weergave. Er worden geen databasewijzigingen uitgevoerd.

## Bijwerken

1. Werk de Nederlandse Markdown-bron bij aan de hand van de actuele schermen en dienstverlening. Het document richt zich op organisatoren, met Beheer en de beheerdersingang van Mijn. De horizontale scheidingen zijn vaste paginaovergangen; controleer ook de paginanummers in de wegwijzer.
2. Maak indien nodig nieuwe screenshots met `scripts/beheer/capture-manual-dev.ps1`. Dit maakt uitsluitend in amusingdev een tijdelijk Beheeraccount, fictief koor en inschrijving. Het verstuurt geen mails en ruimt de fixtures weer op. In de screenshot-tab worden alleen de bestaande productiethemaklassen gekozen en de tijdelijke gebruikersnaam vervangen door Beheerder; de dev-configuratie en de website voor andere bezoekers veranderen niet. Gebruik nooit screenshots met echte contactgegevens.
3. Bouw met Python, ReportLab en Pillow: `python scripts/beheer/build-manual.py`. Segoe UI (Windows) of DejaVu Sans (Linux) moet aanwezig zijn. De PDF wordt ook gekopieerd naar `output/pdf/` als lokaal resultaat.
4. Render iedere pagina, bijvoorbeeld met PyMuPDF, en inspecteer tekst, screenshots, afbrekingen en paginanummers. Controleer dat links en bladwijzers werken. De bron alleen lezen is geen controle van de PDF-opmaak.
5. Commit bron, gecontroleerde screenshots, bouwscript en PDF samen. Spiegel alle gewijzigde Markdown onder `Amusing/docs/handleiding/` in Obsidian. Verhoog de zichtbare versiedatum in document, generator en Beheer-pagina als een nieuwe versie wordt uitgebracht.

De huidige versie heeft twaalf pagina's en vijf screenshots met fictieve gegevens. Fysieke gebaren op Chromebook en Android blijven apparaatafhankelijk; de handleiding biedt daarom ook gewone knoppen, de koorkeuze en het kopiëren van variabelen als alternatief. Er wordt geen ongecontroleerde claim gedaan dat lang indrukken overal werkt.

## Controle op dev

- Zonder sessie mag `/handleiding.pdf` geen PDF-inhoud teruggeven.
- Ingelogd: menu Handleiding, pagina, inline PDF, downloadbestandsnaam en byte-rangeverzoek controleren. Beide PDF-antwoorden moeten dezelfde inhoud als het bestand in de publicatie bevatten.
- Controleer een smal scherm: de knoppen blijven bereikbaar, de tekst kan scrollen en een browser zonder ingebouwde PDF-weergave heeft de twee losse links als alternatief.
- De echte testomgeving blijft donkerrood. Alleen de documentafbeeldingen gebruiken de productiepresentatie, zoals gevraagd door Herbert.

Gebruikersacceptatie van de handleiding en productiepublicatie volgen na beoordeling op dev.beheer.

## Resultaat 28 november 2026

- Release-build: geslaagd, nul waarschuwingen en fouten. De twaalf PDF-pagina's zijn gerenderd en visueel gecontroleerd, inclusief de laatst aangepaste variabele; twaalf bladwijzers en drie weblinks zijn aanwezig. Wegwijzer en hoofdstukpagina's komen overeen.
- Dev.beheer gepubliceerd met DLL-SHA256 `01dc05a323573dcdf0464e3476e58dd536d824639cf9408b6f67d072665f7b10`, nieuwe PID 141557, HTTP 200 en behoud van de configuratie. Backup: `/home/groups/svp/dev.beheer.amusing-hengelo.nl/www/Amusing_backup_20261128-144753`. Geen databaseverversing of productiepublicatie.
- De ingelogde browsercontrole met een tijdelijk account slaagt: anonieme PDF-aanvraag wordt naar inloggen geleid, inline-PDF geeft 200, byte-range geeft 206, downloadbestandsnaam klopt, download is bytegelijk aan de lokale gecontroleerde PDF en beide knoppen passen bij 390 pixels schermbreedte.
- Shift+F10 opent het variabelenmenu in de geteste desktopbrowser. Dit is geen claim dat alle fysieke Chromebook-/Android-gebaren zijn getest; de alternatieven blijven daarom beschreven.
- PDF-SHA256: `86486042f91d2876bf45ee533544d0cb7145b30f3703d4fede6ebe6e20939f74`. Geen testmails verstuurd; tijdelijke accounts, oefenkoor en inschrijving zijn opgeruimd.
- [PR 66](https://github.com/hnsoftwaredevelopment/Amusing/pull/66) bevat bron, screenshots, PDF, beheerpagina en herbruikbare hulpen. Gebruikersacceptatie blijft open; Jira KAN-109, KAN-116 en KAN-117 gaan naar Ready to test.

## Productiepublicatie 28 november 2026

Herbert heeft de handleiding en publicatie goedgekeurd. PR 66 is gemerged als `3315d7319055eaeeafe9ebd14e6a890b4bfacea5`. De samengevoegde applicatiebron is gelijk aan de op dev gecontroleerde en gebouwde versie.

Beheer is gepubliceerd om 14:56 CET met DLL-SHA256 `01dc05a323573dcdf0464e3476e58dd536d824639cf9408b6f67d072665f7b10`, nieuwe PID 142011 en backup `/var/backups/amusing-kan109.5OAP6k`. Alle appsettings-checksums zijn behouden; productie gebruikt nog database amusing. Er zijn geen databasemigraties uitgevoerd en Mijn is niet opnieuw gepubliceerd.

De productie-browsercontrole met een tijdelijk Beheeraccount slaagt: menu en pagina, anonieme blokkering, inline-PDF, downloadbestandsnaam, byte-range en bytegelijke download, bereikbare knoppen bij 390 pixels schermbreedte. Ook Shift+F10 is gecontroleerd. Het account en tijdelijke bestanden zijn opgeruimd, er is geen mail verstuurd. Geen unhandled exceptions of fail-meldingen in het servicejournal sinds publicatie.

CodeQL en GitGuardian zijn geslaagd. CodeRabbit was nog bezig en is bij de merge geannuleerd; de eigen review en uitgevoerde controles zijn vastgelegd op PR 66. KAN-109, KAN-116 en KAN-117 kunnen nu naar Gereed.

De Markdown in Obsidian is de werkplek voor tekstcorrecties van Herbert. Bij een nieuwe PDF eerst die wijzigingen vergelijken en overnemen in de repository; overschrijf zijn bewerkte tekst niet blind met een oudere repositorykopie. Bouw en controleer daarna de PDF en publiceer de goedgekeurde versie. De afbeeldingen staan ook in Obsidian onder afbeeldingen.
