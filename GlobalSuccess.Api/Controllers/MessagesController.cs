using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;

namespace GlobalSuccess.Api.Controllers;

[Authorize, ApiController, Route("api/messages")]
public sealed class MessagesController(IConfiguration config) : ControllerBase
{
    private readonly string connectionString = config.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Missing DefaultConnection");

    public sealed record SendRequest(long ReceiverId, string Text, string RequestId);

    public sealed class Message
    {
        public long MessageId { get; set; }
        public long SenderId { get; set; }
        public long ReceiverId { get; set; }
        public string Text { get; set; } = "";
        public DateTime SentAtUtc { get; set; }
    }

    private const string Columns = """
        SELECT message_id AS MessageId, sender_id AS SenderId, receiver_id AS ReceiverId,
               content AS Text, created_at AS SentAtUtc FROM Messages
        """;

    [HttpPost]
    public async Task<IActionResult> Save(SendRequest input)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var me)) return Unauthorized();
        var (receiverId, text, requestId) = input;
        if (receiverId <= 0 || receiverId == me || string.IsNullOrWhiteSpace(text) || text.Length > 4096 ||
            string.IsNullOrWhiteSpace(requestId) || requestId.Length > 64 || requestId != requestId.Trim())
            return BadRequest();

        await using var db = new MySqlConnection(connectionString);
        await db.OpenAsync();
        try
        {
            var count = await db.ExecuteAsync("""
                INSERT INTO Messages (sender_id, receiver_id, content, created_at, request_id)
                SELECT @me, user_id, @text, UTC_TIMESTAMP(), @requestId
                FROM Users WHERE user_id = @receiverId AND status = 'ACTIVE'
                """, new { me, receiverId, text, requestId });
            if (count == 0) return NotFound();
        }
        catch (MySqlException ex) when (ex.Number == 1062)
        {
            // Đọc lại bản ghi nếu client gửi lại cùng yêu cầu sau khi mất kết nối.
        }

        var saved = await db.QuerySingleOrDefaultAsync<Message>(
            Columns + " WHERE sender_id = @me AND request_id = @requestId",
            new { me, requestId });
        if (saved == null || saved.ReceiverId != receiverId || saved.Text != text) return Conflict();
        return Ok(saved);
    }

    [HttpGet("{peerId:long}")]
    public async Task<IActionResult> History(long peerId, [FromQuery] long? before = null)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var me)) return Unauthorized();
        if (peerId <= 0 || peerId == me || before <= 0) return BadRequest();

        await using var db = new MySqlConnection(connectionString);
        var page = await db.QueryAsync<Message>(Columns + "\n" + """
            WHERE ((sender_id = @me AND receiver_id = @peerId)
                OR (sender_id = @peerId AND receiver_id = @me))
              AND (@before IS NULL OR message_id < @before)
            ORDER BY message_id DESC LIMIT 50
            """, new { me, peerId, before });
        return Ok(page.Reverse());
    }
}
