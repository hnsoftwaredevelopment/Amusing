CREATE TABLE IF NOT EXISTS mijn_planningswaarschuwing_event (
    id BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    festival_id INT UNSIGNED NOT NULL,
    zanggroep_id INT UNSIGNED NOT NULL,
    namen JSON NOT NULL,
    verwerkt_op DATETIME(6) NULL,
    KEY ix_planningswaarschuwing_open (verwerkt_op, id)
) ENGINE=InnoDB;

ALTER TABLE mijn_inschrijfmail
    ADD COLUMN IF NOT EXISTS gebeurtenis_id BIGINT UNSIGNED NOT NULL DEFAULT 0,
    DROP INDEX IF EXISTS uq_inschrijfmail,
    ADD UNIQUE INDEX uq_inschrijfmail (festival_id, zanggroep_id, soort, ontvanger, gebeurtenis_id);

DELIMITER //
CREATE OR REPLACE PROCEDURE mijn_planningswaarschuwing_event_vastleggen(
    IN editie INT UNSIGNED, IN groep INT UNSIGNED, IN persoon INT UNSIGNED)
BEGIN
    INSERT INTO mijn_planningswaarschuwing_event(festival_id,zanggroep_id,namen)
    SELECT editie,groep,JSON_ARRAYAGG(eligible.naam)
    FROM (
        SELECT MIN(candidate.naam) AS naam
        FROM (
            SELECT r.zanggroep_id,r.persoon_id,
                TRIM(REGEXP_REPLACE(CONCAT_WS(' ',p.voornaam,p.tussenvoegsel,p.achternaam),'[[:space:]]+',' ')) AS naam
            FROM ah_inschrijvingen i JOIN ah_festivals f USING(festival_id)
            JOIN ah_zanggroepen g ON g.zanggroep_id=i.zanggroep_id AND g.actief=1
            JOIN ah_personen_rollen r ON r.zanggroep_id=i.zanggroep_id
            JOIN ah_personen p ON p.persoon_id=r.persoon_id AND p.actief=1
            WHERE i.festival_id=editie AND f.festivaldatum>=CURRENT_DATE
              AND COALESCE(i.wachtlijst,0)=0
              AND (i.afgehaakt IS NULL OR CAST(i.afgehaakt AS CHAR) LIKE '0000-%')
              AND r.rol IN ('dirigent','muzikant')
        ) candidate
        WHERE candidate.naam<>''
        GROUP BY CONVERT(candidate.naam USING utf8mb4) COLLATE uca1400_as_ci
        HAVING COUNT(DISTINCT candidate.zanggroep_id)>2
           AND SUM(candidate.zanggroep_id=groep AND (persoon IS NULL OR candidate.persoon_id=persoon))>0
    ) eligible
    HAVING COUNT(*)>0;
END//
CREATE TRIGGER IF NOT EXISTS mijn_planningswaarschuwing_inschrijving
AFTER INSERT ON ah_inschrijvingen FOR EACH ROW
BEGIN
    IF COALESCE(NEW.wachtlijst,0)=0
        AND (NEW.afgehaakt IS NULL OR CAST(NEW.afgehaakt AS CHAR) LIKE '0000-%') THEN
        CALL mijn_planningswaarschuwing_event_vastleggen(NEW.festival_id,NEW.zanggroep_id,NULL);
    END IF;
END//
CREATE TRIGGER IF NOT EXISTS mijn_planningswaarschuwing_deelname
AFTER UPDATE ON ah_inschrijvingen FOR EACH ROW
BEGIN
    IF COALESCE(NEW.wachtlijst,0)=0
        AND (NEW.afgehaakt IS NULL OR CAST(NEW.afgehaakt AS CHAR) LIKE '0000-%')
        AND (COALESCE(OLD.wachtlijst,0)<>0 OR (OLD.afgehaakt IS NOT NULL AND CAST(OLD.afgehaakt AS CHAR) NOT LIKE '0000-%')) THEN
        CALL mijn_planningswaarschuwing_event_vastleggen(NEW.festival_id,NEW.zanggroep_id,NULL);
    END IF;
END//
CREATE OR REPLACE PROCEDURE mijn_planningswaarschuwing_rol_toegevoegd(IN groep INT, IN persoon INT UNSIGNED, IN nieuwe_rol VARCHAR(30))
BEGIN
    IF nieuwe_rol IN ('dirigent','muzikant') AND NOT EXISTS (
        SELECT 1 FROM ah_personen_rollen r
        JOIN ah_personen existing_person ON existing_person.persoon_id=r.persoon_id AND existing_person.actief=1
        JOIN ah_personen added_person ON added_person.persoon_id=persoon AND added_person.actief=1
        WHERE r.zanggroep_id=groep AND r.rol IN ('dirigent','muzikant')
          AND (r.persoon_id<>persoon OR r.rol<>nieuwe_rol)
          AND CONVERT(TRIM(REGEXP_REPLACE(CONCAT_WS(' ',existing_person.voornaam,existing_person.tussenvoegsel,existing_person.achternaam),'[[:space:]]+',' ')) USING utf8mb4) COLLATE uca1400_as_ci
             = CONVERT(TRIM(REGEXP_REPLACE(CONCAT_WS(' ',added_person.voornaam,added_person.tussenvoegsel,added_person.achternaam),'[[:space:]]+',' ')) USING utf8mb4) COLLATE uca1400_as_ci
    ) THEN
        BEGIN
            DECLARE klaar BOOLEAN DEFAULT FALSE;
            DECLARE editie INT UNSIGNED;
            DECLARE inschrijvingen CURSOR FOR
                SELECT i.festival_id FROM ah_inschrijvingen i JOIN ah_festivals f USING(festival_id)
                WHERE i.zanggroep_id=groep AND f.festivaldatum>=CURRENT_DATE
                  AND COALESCE(i.wachtlijst,0)=0
                  AND (i.afgehaakt IS NULL OR CAST(i.afgehaakt AS CHAR) LIKE '0000-%');
            DECLARE CONTINUE HANDLER FOR NOT FOUND SET klaar=TRUE;
            OPEN inschrijvingen;
            volgende: LOOP
                FETCH inschrijvingen INTO editie;
                IF klaar THEN LEAVE volgende; END IF;
                CALL mijn_planningswaarschuwing_event_vastleggen(editie,groep,persoon);
            END LOOP;
            CLOSE inschrijvingen;
        END;
    END IF;
END//
CREATE TRIGGER IF NOT EXISTS mijn_planningswaarschuwing_rol
AFTER INSERT ON ah_personen_rollen FOR EACH ROW
BEGIN
    CALL mijn_planningswaarschuwing_rol_toegevoegd(NEW.zanggroep_id, NEW.persoon_id, NEW.rol);
END//
CREATE TRIGGER IF NOT EXISTS mijn_planningswaarschuwing_rolwijziging
AFTER UPDATE ON ah_personen_rollen FOR EACH ROW
BEGIN
    IF OLD.rol NOT IN ('dirigent','muzikant') OR OLD.persoon_id<>NEW.persoon_id OR OLD.zanggroep_id<>NEW.zanggroep_id THEN
        CALL mijn_planningswaarschuwing_rol_toegevoegd(NEW.zanggroep_id, NEW.persoon_id, NEW.rol);
    END IF;
END//
DELIMITER ;
