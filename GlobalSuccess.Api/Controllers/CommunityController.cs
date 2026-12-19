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

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] long? before = null,
        [FromQuery] bool mine = false, [FromQuery] long? authorId = null)
    {
        if (before <= 0 || authorId <= 0) return BadRequest();
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var me))
            return Unauthorized();
        if (mine) authorId = me;
        await using var db = new MySqlConnection(connectionString);
        return Ok(await db.QueryAsync("""
            SELECT p.post_id AS postId, p.author_id AS authorId, u.full_name AS author,
                   u.avatar_url AS avatarUrl, p.content AS content,
                   p.created_at AS createdUtc
            FROM CommunityPosts p JOIN Users u ON u.user_id = p.author_id
            WHERE u.status = 'ACTIVE'
              AND (@authorId IS NULL OR p.author_id = @authorId)
              AND (@before IS NULL OR p.post_id < @before)
            ORDER BY p.post_id DESC LIMIT 20
            """, new { before, authorId }));
    }

    [HttpPost]
    public async Task<IActionResult> Publish(CreatePost input)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var authorId))
            return Unauthorized();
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
}
