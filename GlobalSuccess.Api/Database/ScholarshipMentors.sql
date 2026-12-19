-- Run in globalsuccess_db after the team's Users, Scholarships and SavedScholarships tables exist.
-- Keep existing scholarships without inventing deadlines.
SET @ddl = IF(EXISTS(SELECT 1 FROM information_schema.COLUMNS
    WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='Scholarships' AND COLUMN_NAME='deadline'),
    'SELECT 1', 'ALTER TABLE Scholarships ADD COLUMN deadline DATE NULL');
PREPARE change_schema FROM @ddl;
EXECUTE change_schema;
DEALLOCATE PREPARE change_schema;

-- Match the types of both foreign keys, including UNSIGNED.
SET @ddl = CONCAT('CREATE TABLE IF NOT EXISTS ScholarshipMentors (
    scholarship_id ', (SELECT COLUMN_TYPE FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='Scholarships' AND COLUMN_NAME='scholarship_id'), ' NOT NULL,
    user_id ', (SELECT COLUMN_TYPE FROM information_schema.COLUMNS
        WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='Users' AND COLUMN_NAME='user_id'), ' NOT NULL,
    PRIMARY KEY (scholarship_id, user_id),
    FOREIGN KEY (scholarship_id) REFERENCES Scholarships(scholarship_id) ON DELETE CASCADE,
    FOREIGN KEY (user_id) REFERENCES Users(user_id) ON DELETE CASCADE
) ENGINE=InnoDB');
PREPARE change_schema FROM @ddl;
EXECUTE change_schema;
DEALLOCATE PREPARE change_schema;
