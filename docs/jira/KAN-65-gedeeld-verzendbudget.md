# KAN-65 Gedeeld verzendbudget

Beheer en Mijn gebruiken hetzelfde budget per SMTP-afzenderdomein. De grens is 250 ontvangers in een voortschrijdend uur. Gewone mail gebruikt maximaal 200 van die plaatsen, zodat accountmail de resterende ruimte kan benutten. Een reservering telt ook bij een fout of onbekende SMTP-uitkomst. Na een tijdelijke SMTP-quotumweigering geldt voor het domein een pauze van een uur.

## Ingebruikname

1. Pas database/mail/001-shared-mail-budget.sql eenmaal toe op een gedeeld schema. Geef de applicatieaccounts uitsluitend de benodigde rechten op de twee budgettabellen.
2. Configureer dezelfde budgetdatabase met ConnectionStrings__MailBudget in Beheer, Mijn en elke testinstantie die echt SMTP gebruikt. Bewaar de verbinding in de bestaande geheime serverconfiguratie.
3. Schakel MailBudget__Enabled gelijktijdig in voor die instanties. Stem het moment af met de bestaande verzendstromen om rekening te houden met gebruik in het voorgaande uur. Bij een onbereikbare budgetdatabase stopt de verzending die een reservering nodig heeft. Lokale testopvang blijft werken.
4. Controleer op dev de gedeelde reservering, de wachtrij bij uitputting en een accountmail via de toegestane testroute. Publicatie en de productieconfiguratie volgen de acceptatie.

## Review

Codex beoordeelt wijzigingen in dit traject zolang CodeRabbit niet beschikbaar is. De beoordeling omvat functionele en technische correctheid, regressierisico's, beveiliging en testdekking. GitHub-controles blijven gelden.
