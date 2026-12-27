-- Run in globalsuccess_db with the API stopped, using an account with TRIGGER privileges.
-- Requires the existing Users, CommunityPosts, PostLikes, PostComments and Messages tables.
-- Users.user_id is BIGINT UNSIGNED, as in PublicProfiles.sql.
-- Existing rows are preserved; only new events after installation generate notifications.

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

CREATE TABLE IF NOT EXISTS Notifications (
    notification_id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    recipient_id BIGINT UNSIGNED NOT NULL,
    actor_id BIGINT UNSIGNED NOT NULL,
    event_type VARCHAR(24) NOT NULL,
    reference_id BIGINT UNSIGNED NOT NULL,
    created_at DATETIME(6) NOT NULL DEFAULT CURRENT_TIMESTAMP(6),
    read_at DATETIME(6) NULL DEFAULT NULL,
    KEY ix_notifications_page (recipient_id, notification_id),
    KEY ix_notifications_unread (recipient_id, read_at, notification_id),
    CONSTRAINT fk_notification_recipient FOREIGN KEY (recipient_id) REFERENCES Users(user_id) ON DELETE CASCADE,
    CONSTRAINT fk_notification_actor FOREIGN KEY (actor_id) REFERENCES Users(user_id) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;

-- Each trigger runs in the same transaction as the original INSERT.
-- Duplicate requests rejected by the existing unique constraints do not fire AFTER INSERT.
-- No message body is copied into a notification; only identifiers and the event type.
DROP TRIGGER IF EXISTS gs_notify_follow;
CREATE TRIGGER gs_notify_follow AFTER INSERT ON UserFollows
FOR EACH ROW
INSERT INTO Notifications (recipient_id, actor_id, event_type, reference_id, created_at)
SELECT NEW.followed_id, NEW.follower_id, 'follow', NEW.follower_id, UTC_TIMESTAMP(6)
WHERE NEW.followed_id <> NEW.follower_id;

DROP TRIGGER IF EXISTS gs_notify_post;
CREATE TRIGGER gs_notify_post AFTER INSERT ON CommunityPosts
FOR EACH ROW
INSERT INTO Notifications (recipient_id, actor_id, event_type, reference_id, created_at)
SELECT f.follower_id, NEW.author_id, 'new_post', NEW.post_id, UTC_TIMESTAMP(6)
FROM UserFollows f
JOIN Users u ON u.user_id = f.follower_id AND u.status = 'ACTIVE'
WHERE f.followed_id = NEW.author_id AND f.follower_id <> NEW.author_id;

DROP TRIGGER IF EXISTS gs_notify_message;
CREATE TRIGGER gs_notify_message AFTER INSERT ON Messages
FOR EACH ROW
INSERT INTO Notifications (recipient_id, actor_id, event_type, reference_id, created_at)
SELECT NEW.receiver_id, NEW.sender_id, 'message', NEW.message_id, UTC_TIMESTAMP(6)
WHERE NEW.receiver_id <> NEW.sender_id;

DROP TRIGGER IF EXISTS gs_notify_comment;
CREATE TRIGGER gs_notify_comment AFTER INSERT ON PostComments
FOR EACH ROW
INSERT INTO Notifications (recipient_id, actor_id, event_type, reference_id, created_at)
SELECT p.author_id, NEW.user_id, 'comment', NEW.post_id, UTC_TIMESTAMP(6)
FROM CommunityPosts p
JOIN Users u ON u.user_id = p.author_id AND u.status = 'ACTIVE'
WHERE p.post_id = NEW.post_id AND p.author_id <> NEW.user_id;

DROP TRIGGER IF EXISTS gs_notify_reaction;
CREATE TRIGGER gs_notify_reaction AFTER INSERT ON PostLikes
FOR EACH ROW
INSERT INTO Notifications (recipient_id, actor_id, event_type, reference_id, created_at)
SELECT p.author_id, NEW.user_id, 'reaction', NEW.post_id, UTC_TIMESTAMP(6)
FROM CommunityPosts p
JOIN Users u ON u.user_id = p.author_id AND u.status = 'ACTIVE'
WHERE p.post_id = NEW.post_id AND p.author_id <> NEW.user_id;
