using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;

namespace GlobalSuccess.Api.Controllers;

[ApiController, Authorize, Route("api/community/posts")]
public sealed class CommunityController(IConfiguration config) : ControllerBase
{
    private readonly string connectionString = config.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Missing DefaultConnection");

    public sealed record CreatePost(string Content, Guid RequestId);
    public sealed record UpdatePost(string Content);
    public sealed record CreateComment(string Content);

    // Dùng class có constructor mặc định để Dapper map từng property (tránh lệch kiểu constructor với BIGINT/UInt64 của MySQL).
    private sealed class PostRow
    {
        public long PostId { get; set; }
        public long AuthorId { get; set; }
        public string Author { get; set; } = "";
        public string? AvatarUrl { get; set; }
        public string Content { get; set; } = "";
        public DateTime CreatedUtc { get; set; }
        public int LikeCount { get; set; }
        public int CommentCount { get; set; }
        public bool IsLiked { get; set; }
        public bool IsSaved { get; set; }
        public bool CanEdit { get; set; }
        public bool CanDelete { get; set; }
    }

    private bool TryGetUserId(out long userId) =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out userId);

    // Kiểm tra quyền Admin trực tiếp trong DB để tránh trường hợp JWT cũ còn quyền sau khi bị hạ cấp.
    private static async Task<bool> IsActiveAdminAsync(MySqlConnection db, long userId) =>
        await db.ExecuteScalarAsync<bool>("""
            SELECT EXISTS(
                SELECT 1 FROM Users
                WHERE user_id = @userId AND status = 'ACTIVE' AND `role` = 'Admin'
            )
            """, new { userId });

    private static async Task<bool> PostExistsAsync(MySqlConnection db, long postId) =>
        await db.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM CommunityPosts WHERE post_id = @postId)",
            new { postId });
    //Lấy danh sách bài viết (tối đa 20 bài/lần) theo phân trang cursor, kèm bộ lọc tác giả/đã lưu và cờ quyền tương tác.
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? before = null,
        [FromQuery] bool mine = false, [FromQuery] long? authorId = null,
        [FromQuery] bool savedOnly = false)
    {
        if (before <= 0 || authorId <= 0) return BadRequest();
        if (!TryGetUserId(out var me)) return Unauthorized();
        if (mine) authorId = me;

        await using var db = new MySqlConnection(connectionString);
        var isAdmin = await IsActiveAdminAsync(db, me);
        // Chuyển savedOnly sang 1/0 để so sánh an toàn với kiểu số trong MySQL; dùng Dapper dynamic + alias AS để khớp JSON camelCase phía client.
        return Ok(await db.QueryAsync<PostRow>("""
            SELECT p.post_id AS postId, p.author_id AS authorId, u.full_name AS author,
                   u.avatar_url AS avatarUrl, p.content AS content,
                   p.created_at AS createdUtc,
                   (SELECT COUNT(*) FROM PostLikes l WHERE l.post_id = p.post_id) AS likeCount,
                   (SELECT COUNT(*) FROM PostComments c WHERE c.post_id = p.post_id) AS commentCount,
                   EXISTS(SELECT 1 FROM PostLikes l WHERE l.post_id = p.post_id AND l.user_id = @me) AS isLiked,
                   EXISTS(SELECT 1 FROM SavedPosts s WHERE s.post_id = p.post_id AND s.user_id = @me) AS isSaved,
                   (p.author_id = @me) AS canEdit,
                   (p.author_id = @me OR @isAdmin) AS canDelete
            FROM CommunityPosts p
            JOIN Users u ON u.user_id = p.author_id
            WHERE u.status = 'ACTIVE'
              AND (@authorId IS NULL OR p.author_id = @authorId)
              AND (@before IS NULL OR p.post_id < @before)
              AND (@savedOnly = 0 OR EXISTS(
                  SELECT 1 FROM SavedPosts s WHERE s.post_id = p.post_id AND s.user_id = @me
              ))
            ORDER BY p.post_id DESC LIMIT 20
            """, new { before, authorId, me, isAdmin, savedOnly = savedOnly ? 1 : 0 }));
    }

    [HttpPost]
    public async Task<IActionResult> Publish(CreatePost input)
    {
        if (!TryGetUserId(out var authorId)) return Unauthorized();
        if (input.RequestId == Guid.Empty || string.IsNullOrWhiteSpace(input.Content)
            || input.Content.Length > 10000) return BadRequest();

        var requestId = input.RequestId.ToString("N");
        var content = input.Content.Trim();
        await using var db = new MySqlConnection(connectionString);
        try
        {
            await db.ExecuteAsync("""
                INSERT INTO CommunityPosts (author_id, content, created_at, request_id)
                VALUES (@authorId, @content, UTC_TIMESTAMP(6), @requestId)
                """, new { authorId, content, requestId });
        }
        catch (MySqlException ex) when (ex.Number == 1062)
        {
            var saved = await db.QuerySingleOrDefaultAsync<string>("""
                SELECT content FROM CommunityPosts WHERE author_id = @authorId AND request_id = @requestId
                """, new { authorId, requestId });
            if (saved != content) return Conflict();
        }
        return NoContent();
    }

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Update(long id, UpdatePost input)
    {
        if (!TryGetUserId(out var me)) return Unauthorized();
        if (string.IsNullOrWhiteSpace(input.Content) || input.Content.Length > 10000)
            return BadRequest();

        await using var db = new MySqlConnection(connectionString);
        var authorId = await db.QuerySingleOrDefaultAsync<long?>(
            "SELECT author_id FROM CommunityPosts WHERE post_id = @id", new { id });
        if (authorId == null) return NotFound();
        if (authorId.Value != me) return Forbid();

        await db.ExecuteAsync(
            "UPDATE CommunityPosts SET content = @content WHERE post_id = @id",
            new { id, content = input.Content.Trim() });
        return NoContent();
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Delete(long id)
    {
        if (!TryGetUserId(out var me)) return Unauthorized();

        await using var db = new MySqlConnection(connectionString);
        var authorId = await db.QuerySingleOrDefaultAsync<long?>(
            "SELECT author_id FROM CommunityPosts WHERE post_id = @id", new { id });
        if (authorId == null) return NotFound();
        if (authorId.Value != me && !await IsActiveAdminAsync(db, me))
            return Forbid();

        // Xóa dữ liệu ở các bảng con trong transaction trước để tránh lỗi khóa ngoại nếu chưa bật CASCADE.
        await db.OpenAsync();
        await using var tx = await db.BeginTransactionAsync();
        await db.ExecuteAsync("DELETE FROM PostLikes WHERE post_id = @id", new { id }, tx);
        await db.ExecuteAsync("DELETE FROM PostComments WHERE post_id = @id", new { id }, tx);
        await db.ExecuteAsync("DELETE FROM SavedPosts WHERE post_id = @id", new { id }, tx);
        await db.ExecuteAsync("DELETE FROM CommunityPosts WHERE post_id = @id", new { id }, tx);
        await tx.CommitAsync();
        return NoContent();
    }

    [HttpPost("{id:long}/like")]
    public async Task<IActionResult> Like(long id)
    {
        if (!TryGetUserId(out var me)) return Unauthorized();

        await using var db = new MySqlConnection(connectionString);
        if (!await PostExistsAsync(db, id)) return NotFound();

        try
        {
            await db.ExecuteAsync(
                "INSERT INTO PostLikes (user_id, post_id) VALUES (@me, @id)",
                new { me, id });
        }
        catch (MySqlException ex) when (ex.Number == 1062)
        {
            // Đã thích trước đó thì bỏ qua để giữ tính idempotent.
        }
        return NoContent();
    }

    [HttpDelete("{id:long}/like")]
    public async Task<IActionResult> Unlike(long id)
    {
        if (!TryGetUserId(out var me)) return Unauthorized();

        await using var db = new MySqlConnection(connectionString);
        await db.ExecuteAsync(
            "DELETE FROM PostLikes WHERE user_id = @me AND post_id = @id",
            new { me, id });
        return NoContent();
    }

    [HttpGet("{id:long}/comments")]
    public async Task<IActionResult> GetComments(long id)
    {
        if (!TryGetUserId(out _)) return Unauthorized();

        await using var db = new MySqlConnection(connectionString);
        if (!await PostExistsAsync(db, id)) return NotFound();

        return Ok(await db.QueryAsync("""
            SELECT c.comment_id AS commentId, c.user_id AS authorId,
                   u.full_name AS author, u.avatar_url AS avatarUrl,
                   c.content AS content, c.created_at AS createdUtc
            FROM PostComments c
            JOIN Users u ON u.user_id = c.user_id
            WHERE c.post_id = @id AND u.status = 'ACTIVE'
            ORDER BY c.comment_id ASC
            """, new { id }));
    }

    [HttpPost("{id:long}/comments")]
    public async Task<IActionResult> AddComment(long id, CreateComment input)
    {
        if (!TryGetUserId(out var me)) return Unauthorized();
        if (string.IsNullOrWhiteSpace(input.Content) || input.Content.Length > 2000)
            return BadRequest();

        await using var db = new MySqlConnection(connectionString);
        if (!await PostExistsAsync(db, id)) return NotFound();

        // Lưu UTC_TIMESTAMP() để đồng bộ với created_at của CommunityPosts khi client đổi sang giờ local.
        var commentId = await db.ExecuteScalarAsync<long>("""
            INSERT INTO PostComments (post_id, user_id, content, created_at)
            VALUES (@id, @me, @content, UTC_TIMESTAMP());
            SELECT LAST_INSERT_ID();
            """, new { id, me, content = input.Content.Trim() });

        var created = await db.QuerySingleAsync("""
            SELECT c.comment_id AS commentId, c.user_id AS authorId,
                   u.full_name AS author, u.avatar_url AS avatarUrl,
                   c.content AS content, c.created_at AS createdUtc
            FROM PostComments c
            JOIN Users u ON u.user_id = c.user_id
            WHERE c.comment_id = @commentId
            """, new { commentId });

        return Ok(created);
    }

    [HttpPost("{id:long}/saved")]
    public async Task<IActionResult> Save(long id)
    {
        if (!TryGetUserId(out var me)) return Unauthorized();

        await using var db = new MySqlConnection(connectionString);
        if (!await PostExistsAsync(db, id)) return NotFound();

        try
        {
            await db.ExecuteAsync(
                "INSERT INTO SavedPosts (user_id, post_id) VALUES (@me, @id)",
                new { me, id });
        }
        catch (MySqlException ex) when (ex.Number == 1062)
        {
            // Đã lưu trước đó thì bỏ qua để giữ tính idempotent.
        }
        return NoContent();
    }

    [HttpDelete("{id:long}/saved")]
    public async Task<IActionResult> Unsave(long id)
    {
        if (!TryGetUserId(out var me)) return Unauthorized();

        await using var db = new MySqlConnection(connectionString);
        await db.ExecuteAsync(
            "DELETE FROM SavedPosts WHERE user_id = @me AND post_id = @id",
            new { me, id });
        return NoContent();
    }
}
