-- Run in the existing application database. Keep all keys and existing account states.
SET @add_status = IF(EXISTS(SELECT 1 FROM information_schema.columns WHERE table_schema=DATABASE()
  AND table_name='Users' AND column_name='status'), 'SELECT 1',
  'ALTER TABLE Users ADD COLUMN status VARCHAR(32) NOT NULL DEFAULT ''ACTIVE''');
PREPARE stmt FROM @add_status;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;

SET @add_deleted = IF(EXISTS(SELECT 1 FROM information_schema.columns WHERE table_schema=DATABASE()
  AND table_name='Users' AND column_name='deleted_at'), 'SELECT 1',
  'ALTER TABLE Users ADD COLUMN deleted_at DATETIME NULL');
PREPARE stmt FROM @add_deleted;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;

SET @add_version = IF(EXISTS(SELECT 1 FROM information_schema.columns WHERE table_schema=DATABASE()
  AND table_name='Users' AND column_name='auth_version'), 'SELECT 1',
  'ALTER TABLE Users ADD COLUMN auth_version BIGINT NOT NULL DEFAULT 0');
PREPARE stmt FROM @add_version;
EXECUTE stmt;
DEALLOCATE PREPARE stmt;
