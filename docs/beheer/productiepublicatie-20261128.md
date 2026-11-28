# Productiepublicatie Beheer en Mijn — 28 november 2026

Op uitdrukkelijk verzoek van Herbert zijn Beheer en Mijn gepubliceerd vanaf de samengevoegde mastercommit `839a989d5ba009a3adb38fc1357bc22784ed39a0`. De voorafgaande eigen review en gebruikersacceptatie zijn vastgelegd in de ticketdocumenten en `review-pr-63-65-20261128.md`. PR's 63, 64 en 65 zijn gemerged; ook de eerder gemergede wijzigingen op master zijn inbegrepen.

## Resultaat

- Beheer en Mijn zijn op 14:21 CET gestart met de nieuwe applicaties. Beide services zijn actief, met nieuwe proces-ID's 139905 en 139906.
- Beheer DLL SHA256: `a7e0795de810761b7e0295ca0afb0eb1b6bce88f68265e0cbb690df8783a8955`.
- Mijn DLL SHA256: `d62b497f887681244e5f0486222153f6d3d491aba10d8cad0d52ae3314ca764d`.
- Beide productieapplicaties gebruiken database `amusing`; dev is niet vervangen of ververst.
- Bestaande productieconfiguratie, SMTP-instellingen en Mijn DataProtection-sleutels zijn behouden. Beheer-wachtwoordherstel is ingeschakeld met de productie-origin en bestaande productie-SMTP.
- De eerder uitgevoerde contactnormalisatie is behouden en niet opnieuw uitgevoerd.

## Database en backup

Volledige databasebackup inclusief routines, events en triggers, Beheer-appbackup en de eerdere Mijn-releaseverwijzing staan root-private onder `/var/backups/amusing-release-20261128.ali2my`. De gzip-backup is gecontroleerd. De vorige Mijn-release blijft beschikbaar onder `/opt/amusing-mijn/releases/preview-security-20261122.Y3njhXTj`; de nieuwe release is `/opt/amusing-mijn/releases/20261128-839a989`.

Migraties 023, 024 en 025 zijn eerst op een geïsoleerde kopie van productie gerepeteerd en daarna op productie uitgevoerd. Festival 23 heeft een venster van 12:00–17:00; alle 16 bestaande inschrijvingen van die editie vallen daarna binnen dat venster en hebben 12:00–17:00. Historische beschikbaarheid bleef ongewijzigd. Nieuwe betaalbedragen zijn onbekend/NULL; er zijn geen betaalbedragen verzonnen.

Checksums van personen, rollen, beheerders, inschrijfmail en deelnamenota's waren voor en na de migratie gelijk. De repetitiedatabase is verwijderd.

## Verificatie

- Vooraf: 144 Beheer-tests geslaagd, 22 bestaande databasegebonden skips; 32 gerichte Mijn-integratietests geslaagd zonder skips, plus opruimfout- en rapporttests.
- Productie: HTTP 200 voor Beheer-login, Beheer-wachtwoordherstel, Mijn-login en Mijn-health; loopbackcontroles geslaagd.
- Met een tijdelijk Beheeraccount daadwerkelijk ingelogd en de planningexport gedownload: drie native Excel-tabellen met ieder 18 kolommen gecontroleerd. Tijdelijk account, testlogregels, browser, lokaal wachtwoordbestand en gedownloade export zijn opgeruimd.
- Geen startupmeldingen met `Unhandled exception`, `fail:`, `Unknown column` of `doesn't exist` aangetroffen in beide servicejournals sinds de publicatie.
- Geen echte inschrijvingen of statussen gewijzigd voor een test; geen testmails verstuurd. De bestaande productie-mailverwerking blijft actief.

## Terugzetten

Bij applicatieproblemen kunnen de Beheer-backup en vorige Mijn-symlink worden teruggezet met gestopte services. De migraties zijn aanvullend en kunnen bij een applicatierollback behouden blijven. Herstel niet blind de volledige database nadat nieuwe inschrijvingen of mails zijn verwerkt: dat kan gebruikerswijzigingen verliezen en dubbele verzending veroorzaken. Voor gericht herstel is ook de beschikbaarheid van vóór de migratie afzonderlijk vastgelegd in de private backup.