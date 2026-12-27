using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;

namespace GlobalSuccess.Api.Controllers;

[Authorize, ApiController, Route("api/notifications")]
public sealed class NotificationsController(IConfiguration config) : ControllerBase
{
    private readonly string connection = config.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Missing DefaultConnection");

    private bool TryMe(out long me) =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out me);

    public sealed class Notification
    {
        public long NotificationId { get; set; }
        public long ActorId { get; set; }
        public string ActorName { get; set; } = "";
        public string? AvatarUrl { get; set; }
        public string Type { get; set; } = "";
        public long? ReferenceId { get; set; }
        public DateTime? CreatedAtUtc { get; set; }
        public bool IsRead { get; set; }
    }

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? before = null, [FromQuery] bool unreadOnly = false)
    {
        if (!TryMe(out var me)) return Unauthorized();
        if (before <= 0) return BadRequest();
        await using var db = new MySqlConnection(connection);
        var rows = await db.QueryAsync<Notification>("""
            SELECT n.notification_id AS NotificationId, n.sender_id AS ActorId,
                   COALESCE(u.full_name, 'Tài khoản không còn hoạt động') AS ActorName,
                   u.avatar_url AS AvatarUrl,
                   CASE n.type WHEN 'LIKE' THEN 'reaction' ELSE LOWER(n.type) END AS Type,
                   CASE n.type WHEN 'MESSAGE' THEN n.message_id WHEN 'FOLLOW' THEN n.sender_id ELSE n.post_id END AS ReferenceId,
                   n.created_at AS CreatedAtUtc, n.is_read AS IsRead
            FROM Notifications n LEFT JOIN Users u ON u.user_id=n.sender_id AND u.status='ACTIVE'
            WHERE n.user_id=@me
                AND (@before IS NULL OR n.notification_id < @before)
                AND (@unread=0 OR n.is_read=0)
            ORDER BY n.notification_id DESC LIMIT 50
            """, new { me, before, unread = unreadOnly ? 1 : 0 });
        foreach (var row in rows)
            if (row.CreatedAtUtc is DateTime created)
                row.CreatedAtUtc = DateTime.SpecifyKind(created, DateTimeKind.Utc);
        return Ok(rows);
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount()
    {
        if (!TryMe(out var me)) return Unauthorized();
        await using var db = new MySqlConnection(connection);
        var count = await db.ExecuteScalarAsync<long>(
            "SELECT COUNT(*) FROM Notifications WHERE user_id=@me AND is_read=0", new { me });
        return Ok(new { count });
    }

    [HttpPut("{id:long}/read")]
    public async Task<IActionResult> Read(long id)
    {
        if (!TryMe(out var me)) return Unauthorized();
        if (id <= 0) return BadRequest();
        await using var db = new MySqlConnection(connection);
        await db.ExecuteAsync("""
            UPDATE Notifications SET is_read=1
            WHERE notification_id=@id AND user_id=@me
            """, new { id, me });
        // Do not reveal whether another user's notification exists.
        return NoContent();
    }

    [HttpPut("read-all")]
    public async Task<IActionResult> ReadAll()
    {
        if (!TryMe(out var me)) return Unauthorized();
        await using var db = new MySqlConnection(connection);
        await db.ExecuteAsync("""
            UPDATE Notifications SET is_read=1
            WHERE user_id=@me AND is_read=0
            """, new { me });
        return NoContent();
    }
}
