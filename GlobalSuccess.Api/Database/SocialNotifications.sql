-- Run in globalsuccess_db with the API stopped, using an account with TRIGGER privileges.
-- Requires the existing Users, CommunityPosts, PostLikes, PostComments and Messages tables.
-- Users.user_id is BIGINT UNSIGNED, as in PublicProfiles.sql.
-- Existing rows are preserved; only new events after installation generate notifications.

SET NAMES utf8mb4;

CREATE TABLE IF NOT EXISTS UserFollows (
    follower_id BIGINT UNSIGNED NOT NULL,
    followed_id BIGINT UNSIGNED NOT NULL,
    created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
    PRIMARY KEY (follower_id, followed_id),
    KEY ix_followed (followed_id, follower_id),
    CONSTRAINT fk_follow_follower FOREIGN KEY (follower_id) REFERENCES Users(user_id) ON DELETE CASCADE,
    CONSTRAINT fk_follow_followed FOREIGN KEY (followed_id) REFERENCES Users(user_id) ON DELETE CASCADE,
    CONSTRAINT chk_follow_not_self CHECK (follower_id <> followed_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- Reuse the team's existing Notifications schema (user_id, sender_id, type,
-- content, post_id, is_read). Do not drop or rename this table.
CREATE TABLE IF NOT EXISTS Notifications (
    notification_id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    user_id BIGINT UNSIGNED NOT NULL,
    sender_id BIGINT UNSIGNED NOT NULL,
    type ENUM('MESSAGE','LIKE','FOLLOW','NEW_POST','COMMENT') COLLATE utf8mb4_unicode_ci NOT NULL,
    content VARCHAR(500) COLLATE utf8mb4_unicode_ci NOT NULL,
    post_id BIGINT DEFAULT NULL,
    is_read TINYINT(1) NOT NULL DEFAULT 0,
    created_at DATETIME DEFAULT CURRENT_TIMESTAMP,
    KEY idx_notification_user (user_id, is_read),
    KEY idx_notification_sender (sender_id),
    KEY idx_notification_post (post_id),
    FOREIGN KEY (user_id) REFERENCES Users(user_id),
    FOREIGN KEY (sender_id) REFERENCES Users(user_id),
    FOREIGN KEY (post_id) REFERENCES CommunityPosts(post_id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

-- Keep MESSAGE and LIKE in their original positions; expand allowed event types.
ALTER TABLE Notifications
    MODIFY COLUMN type ENUM('MESSAGE','LIKE','FOLLOW','NEW_POST','COMMENT')
    COLLATE utf8mb4_unicode_ci NOT NULL;

-- Old MESSAGE rows have no message ID; preserve them with NULL references.
SET @ddl = IF(EXISTS(SELECT 1 FROM information_schema.COLUMNS
    WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='Notifications' AND COLUMN_NAME='message_id'),
    'SELECT 1', 'ALTER TABLE Notifications ADD COLUMN message_id BIGINT NULL DEFAULT NULL');
PREPARE gs_schema FROM @ddl;
EXECUTE gs_schema;
DEALLOCATE PREPARE gs_schema;

-- Each trigger runs in the same transaction as the original INSERT.
-- Duplicate requests rejected by the existing unique constraints do not fire AFTER INSERT.
-- No message body is copied into a notification; only identifiers and the event type.
DROP TRIGGER IF EXISTS gs_notify_follow;
CREATE TRIGGER gs_notify_follow AFTER INSERT ON UserFollows
FOR EACH ROW
INSERT INTO Notifications (user_id, sender_id, type, content, post_id, created_at)
SELECT NEW.followed_id, NEW.follower_id, 'FOLLOW', 'đã theo dõi bạn', NULL, UTC_TIMESTAMP(6)
WHERE NEW.followed_id <> NEW.follower_id;

DROP TRIGGER IF EXISTS gs_notify_post;
CREATE TRIGGER gs_notify_post AFTER INSERT ON CommunityPosts
FOR EACH ROW
INSERT INTO Notifications (user_id, sender_id, type, content, post_id, created_at)
SELECT f.follower_id, NEW.author_id, 'NEW_POST', 'đã đăng bài viết mới', NEW.post_id, UTC_TIMESTAMP(6)
FROM UserFollows f
JOIN Users u ON u.user_id = f.follower_id AND u.status = 'ACTIVE'
WHERE f.followed_id = NEW.author_id AND f.follower_id <> NEW.author_id;

DROP TRIGGER IF EXISTS gs_notify_message;
CREATE TRIGGER gs_notify_message AFTER INSERT ON Messages
FOR EACH ROW
INSERT INTO Notifications (user_id, sender_id, type, content, message_id, created_at)
SELECT NEW.receiver_id, NEW.sender_id, 'MESSAGE', 'đã gửi tin nhắn cho bạn', NEW.message_id, UTC_TIMESTAMP(6)
WHERE NEW.receiver_id <> NEW.sender_id;

DROP TRIGGER IF EXISTS gs_notify_comment;
CREATE TRIGGER gs_notify_comment AFTER INSERT ON PostComments
FOR EACH ROW
INSERT INTO Notifications (user_id, sender_id, type, content, post_id, created_at)
SELECT p.author_id, NEW.user_id, 'COMMENT', 'đã bình luận bài viết của bạn', NEW.post_id, UTC_TIMESTAMP(6)
FROM CommunityPosts p
JOIN Users u ON u.user_id = p.author_id AND u.status = 'ACTIVE'
WHERE p.post_id = NEW.post_id AND p.author_id <> NEW.user_id;

DROP TRIGGER IF EXISTS gs_notify_reaction;
CREATE TRIGGER gs_notify_reaction AFTER INSERT ON PostLikes
FOR EACH ROW
INSERT INTO Notifications (user_id, sender_id, type, content, post_id, created_at)
SELECT p.author_id, NEW.user_id, 'LIKE', 'đã thích bài viết của bạn', NEW.post_id, UTC_TIMESTAMP(6)
FROM CommunityPosts p
JOIN Users u ON u.user_id = p.author_id AND u.status = 'ACTIVE'
WHERE p.post_id = NEW.post_id AND p.author_id <> NEW.user_id;
