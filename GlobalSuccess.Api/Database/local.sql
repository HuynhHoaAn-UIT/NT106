-- Fresh local database only. Keep a numeric identifier for chat and ticket references.
CREATE TABLE Users (
  user_id BIGINT NOT NULL AUTO_INCREMENT UNIQUE,
  email VARCHAR(254) NOT NULL PRIMARY KEY,
  full_name VARCHAR(255) NOT NULL,
  password_hash VARCHAR(255) NOT NULL,
  avatar_url TEXT,
  status VARCHAR(32) NOT NULL DEFAULT 'ACTIVE',
  auth_version BIGINT NOT NULL DEFAULT 0,
  created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
  updated_at DATETIME NULL,
  deleted_at DATETIME NULL
) CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci;

CREATE TABLE SupportTickets (
  ticket_id BIGINT AUTO_INCREMENT PRIMARY KEY,
  user_id BIGINT NOT NULL,
  title TEXT NOT NULL,
  category VARCHAR(255) NOT NULL,
  content TEXT NOT NULL,
  status VARCHAR(32) NOT NULL,
  created_at DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
  FOREIGN KEY (user_id) REFERENCES Users(user_id)
) CHARACTER SET utf8mb4;
