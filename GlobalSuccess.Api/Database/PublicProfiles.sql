-- The cover is a compressed JPEG shared by all clients, not a local file path.
CREATE TABLE IF NOT EXISTS PublicProfiles (
    user_id BIGINT UNSIGNED NOT NULL PRIMARY KEY,
    bio VARCHAR(500) NOT NULL DEFAULT '',
    cover MEDIUMBLOB NULL,
    FOREIGN KEY (user_id) REFERENCES Users(user_id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
