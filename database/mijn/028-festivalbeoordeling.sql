ALTER TABLE ah_festivals
    ADD COLUMN IF NOT EXISTS beoordeling_beschikbaar TINYINT(1) NOT NULL DEFAULT 0,
    ADD COLUMN IF NOT EXISTS beoordelingsvraag_nl VARCHAR(250) NULL,
    ADD COLUMN IF NOT EXISTS beoordelingsvraag_de VARCHAR(250) NULL,
    ADD COLUMN IF NOT EXISTS beoordelingsvraag_en VARCHAR(250) NULL;
