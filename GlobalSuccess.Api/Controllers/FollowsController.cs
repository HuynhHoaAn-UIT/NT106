using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;

namespace GlobalSuccess.Api.Controllers;

[Authorize, ApiController, Route("api/follows")]
public sealed class FollowsController(IConfiguration config) : ControllerBase
{
    private readonly string connection = config.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Missing DefaultConnection");

    private bool TryMe(out long me) =>
        long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out me);

    [HttpPut("{id:long}")]
    public async Task<IActionResult> Follow(long id)
    {
        if (!TryMe(out var me)) return Unauthorized();
        if (id <= 0 || id == me) return BadRequest("Không thể tự theo dõi.");
        await using var db = new MySqlConnection(connection);
        try
        {
            var count = await db.ExecuteAsync("""
                INSERT INTO UserFollows (follower_id, followed_id, created_at)
                SELECT @me, user_id, UTC_TIMESTAMP(6)
                FROM Users WHERE user_id=@id AND status='ACTIVE'
                """, new { me, id });
            return count == 0 ? NotFound() : NoContent();
        }
        catch (MySqlException ex) when (ex.Number == 1062)
        {
            // Already following; do not create a second notification.
            return NoContent();
        }
    }

    [HttpDelete("{id:long}")]
    public async Task<IActionResult> Unfollow(long id)
    {
        if (!TryMe(out var me)) return Unauthorized();
        if (id <= 0 || id == me) return BadRequest();
        await using var db = new MySqlConnection(connection);
        await db.ExecuteAsync("DELETE FROM UserFollows WHERE follower_id=@me AND followed_id=@id", new { me, id });
        return NoContent();
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Status(long id)
    {
        if (!TryMe(out var me)) return Unauthorized();
        if (id <= 0) return BadRequest();
        await using var db = new MySqlConnection(connection);
        var result = await db.QuerySingleOrDefaultAsync<FollowStatus>("""
            SELECT EXISTS(SELECT 1 FROM UserFollows WHERE follower_id=@me AND followed_id=@id) AS IsFollowing,
                (SELECT COUNT(*) FROM UserFollows f JOIN Users u ON u.user_id=f.follower_id AND u.status='ACTIVE'
                 WHERE f.followed_id=@id) AS Followers,
                (SELECT COUNT(*) FROM UserFollows f JOIN Users u ON u.user_id=f.followed_id AND u.status='ACTIVE'
                 WHERE f.follower_id=@id) AS Following
            FROM Users WHERE user_id=@id AND status='ACTIVE'
            """, new { me, id });
        if (result == null) return NotFound();
        return Ok(result);
    }

    public sealed class FollowStatus
    {
        public bool IsFollowing { get; set; }
        public long Followers { get; set; }
        public long Following { get; set; }
    }

    [HttpGet("{id:long}/followers")]
    public Task<IActionResult> Followers(long id, [FromQuery] long? before = null) =>
        List(id, before, true);

    [HttpGet("{id:long}/following")]
    public Task<IActionResult> Following(long id, [FromQuery] long? before = null) =>
        List(id, before, false);

    private async Task<IActionResult> List(long id, long? before, bool followers)
    {
        if (!TryMe(out _)) return Unauthorized();
        if (id <= 0 || before <= 0) return BadRequest();
        await using var db = new MySqlConnection(connection);
        if (!await db.ExecuteScalarAsync<bool>(
            "SELECT EXISTS(SELECT 1 FROM Users WHERE user_id=@id AND status='ACTIVE')", new { id }))
            return NotFound();
        // Only fixed identifiers are selected here, never raw user input.
        var owner = followers ? "followed_id" : "follower_id";
        var peer = followers ? "follower_id" : "followed_id";
        return Ok(await db.QueryAsync<UserRow>($"""
            SELECT u.user_id AS UserId, u.full_name AS FullName, u.avatar_url AS AvatarUrl
            FROM UserFollows f JOIN Users u ON u.user_id=f.{peer} AND u.status='ACTIVE'
            WHERE f.{owner}=@id AND (@before IS NULL OR u.user_id < @before)
            ORDER BY u.user_id DESC LIMIT 50
            """, new { id, before }));
    }

    public sealed class UserRow
    {
        public long UserId { get; set; }
        public string FullName { get; set; } = "";
        public string? AvatarUrl { get; set; }
    }
}
