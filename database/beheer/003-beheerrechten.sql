CREATE TABLE IF NOT EXISTS beheer_permission_revision (
    id TINYINT UNSIGNED NOT NULL PRIMARY KEY,
    revision BIGINT UNSIGNED NOT NULL DEFAULT 0
) ENGINE=InnoDB;
INSERT IGNORE INTO beheer_permission_revision (id) VALUES (1);

CREATE TABLE IF NOT EXISTS beheer_role_permission (
    role_key VARCHAR(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    action_key VARCHAR(40) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    allowed BOOLEAN NOT NULL,
    PRIMARY KEY (role_key, action_key)
) ENGINE=InnoDB;

CREATE TABLE IF NOT EXISTS beheer_role_permission_audit (
    id BIGINT UNSIGNED NOT NULL AUTO_INCREMENT PRIMARY KEY,
    actor_id INT UNSIGNED NOT NULL,
    changed_at DATETIME(6) NOT NULL,
    revision BIGINT UNSIGNED NOT NULL,
    role_key VARCHAR(24) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    action_key VARCHAR(40) CHARACTER SET ascii COLLATE ascii_bin NOT NULL,
    old_allowed BOOLEAN NULL,
    new_allowed BOOLEAN NULL,
    INDEX ix_beheer_role_permission_audit_revision (revision)
) ENGINE=InnoDB;
