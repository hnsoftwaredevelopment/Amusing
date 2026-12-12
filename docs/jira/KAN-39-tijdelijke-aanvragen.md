# KAN-39 Tijdelijke aanvragen en dev-testmail

Mijn-activaties, wachtwoordherstel van kooraccounts, e-mailwijzigingen en open roluitnodigingen komen vanaf 30 dagen na verval in aanmerking. Afgehandelde roluitnodigingen, Beheer-wachtwoordherstel, actieve rollen, de mailwachtrij, het koorlogboek en festivalhistorie blijven bewaard.

De dev-testmailopvang komt vanaf 14 dagen in aanmerking. De routine gebruikt de UTC-tijd voor aanvragen en de laatste wijzigingstijd van bestanden. Ze onderzoekt alleen reguliere .eml-bestanden direct in /var/lib/amusing-mijn-dev/mailopvang.

## Proefrun

Voer op de VPS met het geïnstalleerde script de gewenste proefrun uit. De uitvoer bevat alleen aantallen per categorie.

```bash
sudo python3 /usr/local/lib/amusing-mijn/retention_cleanup.py production-requests
sudo python3 /usr/local/lib/amusing-mijn/retention_cleanup.py dev-requests
sudo python3 /usr/local/lib/amusing-mijn/retention_cleanup.py dev-mail
```

## Ingebruikname

Installeer het script als root onder /usr/local/lib/amusing-mijn en plaats de service en timer uit scripts/mijn in /etc/systemd/system. Voer systemctl daemon-reload uit. Controleer de proefrun vóór ingebruikname. De drie taken kunnen afzonderlijk worden geactiveerd met systemctl enable --now en de timerinstantie amusing-mijn-retention@production-requests.timer, amusing-mijn-retention@dev-requests.timer of amusing-mijn-retention@dev-mail.timer. Elke geactiveerde instantie draait dagelijks en schrijft de aantallen naar het systemd-journal.

Voor een eenmalige opschoonrun voeg je --execute toe aan het geselecteerde proefruncommando. De databaseverwijderingen worden per run in één transactie uitgevoerd. Controleer vóór activering de beschikbare herstelkopie voor de gekozen gegevens. Stop en deactiveer de timerinstantie om toekomstige runs tegen te houden.
