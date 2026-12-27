using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;

namespace GlobalSuccess.Api.Controllers;

[Authorize, ApiController, Route("api/profiles")]
public sealed class PublicProfilesController(IConfiguration config) : ControllerBase
{
    private readonly string connection = config.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Missing DefaultConnection");

    [HttpGet("{id:long?}")]
    public async Task<IActionResult> Get(long? id)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var me)) return Unauthorized();
        await using var db = new MySqlConnection(connection);
        var info = await db.QuerySingleOrDefaultAsync("""
            SELECT user_id AS userId, full_name AS fullName, avatar_url AS avatarUrl,
                   is_mentor AS mentor, is_student AS student,
                   CASE WHEN `role`='Admin' THEN 'Admin' WHEN is_mentor=1 THEN 'Mentor' ELSE 'User' END AS role
            FROM Users WHERE user_id=@target AND status='ACTIVE'
            """, new { target = id ?? me });
        if (info == null) return NotFound();
        Edit? extra = null;
        try
        {
            extra = await db.QuerySingleOrDefaultAsync<Edit>(
                "SELECT bio AS Bio, cover AS Cover FROM PublicProfiles WHERE user_id=@target", new { target = id ?? me });
        }
        catch (MySqlException ex) when (ex.Number == 1146)
        {
            // Keep existing profiles readable until the migration is installed.
        }
        return Ok(new
        {
            info.userId, info.fullName, info.avatarUrl, info.role, isOwner = (id ?? me) == me,
            isMentor = Convert.ToBoolean(info.mentor), isStudent = Convert.ToBoolean(info.student),
            bio = extra?.Bio ?? "", cover = extra?.Cover
        });
    }

    public sealed class Edit
    {
        public string Bio { get; set; } = "";
        public byte[]? Cover { get; set; }
    }

    // Only the signed-in user's own profile can be changed.
    [HttpPut, RequestSizeLimit(1500000)]
    public async Task<IActionResult> Update(Edit input)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var me)) return Unauthorized();
        if (input.Bio.Length > 500) return BadRequest();
        if (input.Cover is { } image && (image.Length is < 4 or > 1000000 ||
            image[0] != 0xff || image[1] != 0xd8 || image[^2] != 0xff || image[^1] != 0xd9))
            return BadRequest();
        await using var db = new MySqlConnection(connection);
        try
        {
            await db.ExecuteAsync("""
                INSERT INTO PublicProfiles (user_id,bio,cover) VALUES (@me,@bio,@cover)
                ON DUPLICATE KEY UPDATE bio=@bio, cover=@cover
                """, new { me, bio = input.Bio.Trim(), cover = input.Cover });
            return NoContent();
        }
        catch (MySqlException ex) when (ex.Number == 1146)
        {
            return StatusCode(503, "Cần chạy PublicProfiles.sql trên database.");
        }
    }
}
