ALTER TABLE ah_inschrijvingen
    ADD COLUMN IF NOT EXISTS mijn_herinschrijving_id BIGINT UNSIGNED NOT NULL DEFAULT 0;

ALTER TABLE mijn_inschrijfmail
    ADD COLUMN IF NOT EXISTS vervallen_op DATETIME(6) NULL;

CREATE TABLE IF NOT EXISTS mijn_herinschrijving_historie (
    id BIGINT UNSIGNED AUTO_INCREMENT PRIMARY KEY,
    festival_id INT UNSIGNED NOT NULL,
    zanggroep_id INT UNSIGNED NOT NULL,
    heringeschreven_op DATETIME(6) NOT NULL,
    inschrijving JSON NOT NULL,
    nota JSON NULL,
    plaatsing JSON NULL,
    KEY ix_herinschrijving_koor (festival_id,zanggroep_id,id)
) ENGINE=InnoDB;
