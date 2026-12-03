-- Apply once to a dedicated shared schema, used by Beheer/Mijn production AND real dev SMTP.
-- No recipient addresses or message contents are stored here.
CREATE TABLE IF NOT EXISTS shared_mail_domain (
    domain VARCHAR(255) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL PRIMARY KEY,
    paused_until DATETIME(6) NULL
) ENGINE=InnoDB;
CREATE TABLE IF NOT EXISTS shared_mail_attempt (
    id BIGINT UNSIGNED NOT NULL AUTO_INCREMENT PRIMARY KEY,
    domain VARCHAR(255) CHARACTER SET ascii COLLATE ascii_general_ci NOT NULL,
    recipients SMALLINT UNSIGNED NOT NULL,
    expires_at DATETIME(6) NOT NULL,
    INDEX ix_mail_domain_expiry(domain, expires_at),
    FOREIGN KEY(domain) REFERENCES shared_mail_domain(domain)
) ENGINE=InnoDB;
