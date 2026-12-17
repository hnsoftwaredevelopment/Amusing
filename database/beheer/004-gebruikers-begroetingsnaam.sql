ALTER TABLE ah_beheer
    ADD COLUMN IF NOT EXISTS begroetingsnaam VARCHAR(100) CHARACTER SET utf8mb4 NULL;

ALTER TABLE ah_beheer ADD UNIQUE INDEX IF NOT EXISTS uq_ah_beheer_username (username);
