# GlobalSuccess – social notifications

No scholarship application workflow is required. Users and mentors coordinate through private messages. Admin manages scholarship posts; ordinary accounts choose User or Mentor. The database role column remains Admin/User for compatibility, and is_mentor determines the effective Mentor role. Login/JWT returns Admin, Mentor or User; sign in again after changing role to refresh the token. The legacy is_student field remains for compatibility.

## Install

Stop the API and socket server. On the MySQL VM, run with an account authorized to create tables and triggers:

    sudo mysql globalsuccess_db < GlobalSuccess.Api/Database/SocialNotifications.sql
    sudo mysql globalsuccess_db -e "SHOW TABLES LIKE 'UserFollows'; SHOW TABLES LIKE 'Notifications'; SHOW TRIGGERS;"

Requires existing Users, CommunityPosts, Messages, PostLikes and PostComments tables and their unique keys (user/post for likes and sender/request for messages). If missing, provision the team's schema first. Managed MySQL may require additional trigger privileges. Existing rows are preserved; only future events are notified. Re-run with API stopped because triggers are recreated.

## API (JWT required)

| Method | Endpoint | Description |
|---|---|---|
| PUT | /api/follows/{userId} | Follow another active user |
| DELETE | /api/follows/{userId} | Unfollow |
| GET | /api/follows/{userId} | Relationship and follower/following counts |
| GET | /api/follows/{userId}/followers?before=100 | Followers, up to 50 |
| GET | /api/follows/{userId}/following?before=100 | Following, up to 50 |
| GET | /api/notifications?unreadOnly=true&before=100 | Own notifications, newest first, up to 50; parameters optional |
| GET | /api/notifications/unread-count | Own unread count |
| PUT | /api/notifications/{notificationId}/read | Mark own notification read |
| PUT | /api/notifications/read-all | Mark all own notifications read |

Types: new_post (referenceId=postId), message (referenceId=messageId, actorId=conversation partner), follow (referenceId=followerId), comment and reaction (referenceId=postId). No private message text is copied. Current reaction is Like.

The DB triggers automatically insert notifications in the same transaction as the successful event. Existing UI and socket calls do not need a second request. Notifications persist when recipients are offline; no self-notifications. Undo actions do not erase notification history. Fetch the API periodically for the future notification UI. Existing mock notification UI and follow button are not wired up by this API change.

## Manual integration test

Sign in as A, B and C, recording unread counts first.
1. A follows B via PUT. B sees one follow notification. Repeating PUT must not duplicate it. A cannot follow A.
2. B publishes a post. A sees new_post; C does not. A unfollows B and B posts again; A should not get another new_post.
3. C sends B a private message using the existing chat. B sees message; repeat with identical sender/requestId via API to check deduplication.
4. A likes and comments on B's post. B sees reaction and comment. Duplicate Like must not create a duplicate; B's own like/comment does not notify B.
5. B marks one notification read, checks unread-count, then marks all read. C cannot see or mark B's notifications by ID.
6. Sign in again and confirm notifications persist. Admin can create scholarships; User can change to Mentor then back, but cannot self-promote to Admin.
