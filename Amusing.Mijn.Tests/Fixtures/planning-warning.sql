INSERT INTO ah_festivals(festival_id,festivaldatum,start_inschrijving,eind_inschrijving)
VALUES (1,CURRENT_DATE+INTERVAL 60 DAY,CURRENT_DATE,CURRENT_DATE+INTERVAL 59 DAY);
INSERT INTO ah_zanggroepen(zanggroep_id,naam,standplaats,beschrijving)
VALUES (1,'Koor A','',''),(2,'Koor B','',''),(3,'Koor C','','');
INSERT INTO ah_personen(persoon_id,voornaam,tussenvoegsel,achternaam,email,actief)
VALUES (10,CONVERT(0x4a6f73c3a9 USING utf8mb4),'de','Vries','eva1@example.invalid',1),(11,CONVERT(0x4a6f7365cc81 USING utf8mb4),'de','Vries','eva2@example.invalid',1),
 (12,'Cora','','Jansen','koor@example.invalid',1),(13,'Ona','','Bakker','ander@example.invalid',1);
INSERT INTO ah_personen_rollen(persoon_id,zanggroep_id,rol)
VALUES (10,1,'dirigent'),(11,2,'muzikant'),(10,3,'muzikant'),
 (11,3,'dirigent'),(12,3,'contactpersoon1'),(13,3,'dirigent');
INSERT INTO ah_inschrijvingen(festival_id,zanggroep_id,ingeschreven,wachtlijst)
VALUES (1,1,NOW(),0),(1,2,NOW(),0),(1,3,NOW(),1);
UPDATE ah_inschrijvingen SET wachtlijst=0 WHERE zanggroep_id=3;
UPDATE ah_inschrijvingen SET aantal_deelnemers=25 WHERE zanggroep_id=3;
