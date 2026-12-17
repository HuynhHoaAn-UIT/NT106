CREATE TABLE IF NOT EXISTS CommunityPosts (
    post_id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    author_id BIGINT UNSIGNED NOT NULL,
    content TEXT NOT NULL,
    created_at DATETIME(6) NOT NULL,
    request_id CHAR(32) CHARACTER SET ascii NOT NULL,
    UNIQUE KEY uq_post_request (author_id, request_id),
    CONSTRAINT fk_community_author FOREIGN KEY (author_id) REFERENCES Users(user_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
