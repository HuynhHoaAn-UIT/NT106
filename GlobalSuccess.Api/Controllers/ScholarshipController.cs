using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;

namespace GlobalSuccess.Api.Controllers;

[ApiController, Authorize, Route("api/scholarships")]
public sealed class ScholarshipController(IConfiguration config) : ControllerBase
{
    private readonly string connectionString = config.GetConnectionString("DefaultConnection")
        ?? throw new InvalidOperationException("Missing DefaultConnection");

    public sealed record Input(
        [param: Required, StringLength(255)] string Title,
        [param: Required, StringLength(10000)] string Description,
        [param: Required] DateTime? Deadline);

    private long Me => long.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private const string Select = """
        SELECT s.scholarship_id AS scholarshipId, s.title, s.description, s.deadline,
               s.created_by AS createdBy, s.created_at AS createdAt,
               IF(b.user_id IS NULL,0,1) AS saved,
               IF(m.user_id IS NULL,0,1) AS mentoring
        FROM Scholarships s
        LEFT JOIN SavedScholarships b ON b.scholarship_id=s.scholarship_id AND b.user_id=@me
        LEFT JOIN ScholarshipMentors m ON m.scholarship_id=s.scholarship_id AND m.user_id=@me
            AND EXISTS (SELECT 1 FROM Users WHERE user_id=@me AND is_mentor=1 AND `role`<>'Admin')
        """;

    [HttpGet]
    public async Task<IActionResult> List([FromQuery] bool saved = false)
    {
        await using var db = new MySqlConnection(connectionString);
        var filter = saved ? " WHERE b.user_id IS NOT NULL ORDER BY b.created_at DESC" : " ORDER BY s.scholarship_id DESC";
        return Ok(await db.QueryAsync(Select + filter, new { me = Me }));
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Detail(long id)
    {
        await using var db = new MySqlConnection(connectionString);
        var row = await db.QuerySingleOrDefaultAsync(Select + " WHERE s.scholarship_id=@id", new { id, me = Me });
        if (row == null) return NotFound();
        return Ok(row);
    }

    [HttpGet("{id:long}/mentors")]
    public async Task<IActionResult> Mentors(long id)
    {
        await using var db = new MySqlConnection(connectionString);
        return Ok(await db.QueryAsync("""
            SELECT u.user_id AS userId, u.full_name AS fullName, u.avatar_url AS avatarUrl
            FROM ScholarshipMentors m JOIN Users u ON m.user_id=u.user_id
            WHERE m.scholarship_id=@id AND u.status='ACTIVE' AND u.is_mentor=1 AND u.`role`<>'Admin'
            ORDER BY u.full_name, u.user_id
            """, new { id }));
    }

    [HttpPut("{id:long}/mentors/me")]
    public async Task<IActionResult> Join(long id)
    {
        await using var db = new MySqlConnection(connectionString);
        var args = new { id, me = Me };
        if (!await db.ExecuteScalarAsync<bool>(
            "SELECT (is_mentor=1 AND `role`<>'Admin') FROM Users WHERE user_id=@me AND status='ACTIVE'", args))
            return StatusCode(403, "Bạn không phải mentor");
        try
        {
            await db.ExecuteAsync("""
                INSERT INTO ScholarshipMentors (scholarship_id,user_id) VALUES (@id,@me)
                ON DUPLICATE KEY UPDATE user_id=@me
                """, args);
            return NoContent();
        }
        catch (MySqlException e) when (e.Number == 1452) { return NotFound(); }
    }

    [HttpPut("{id:long}/saved")]
    public async Task<IActionResult> Save(long id)
    {
        await using var db = new MySqlConnection(connectionString);
        try
        {
            await db.ExecuteAsync("""
                INSERT INTO SavedScholarships (scholarship_id,user_id) VALUES (@id,@me)
                ON DUPLICATE KEY UPDATE user_id=@me
                """, new { id, me = Me });
            return NoContent();
        }
        catch (MySqlException e) when (e.Number == 1452) { return NotFound(); }
    }

    [HttpDelete("{id:long}/saved")]
    public async Task<IActionResult> Unsave(long id)
    {
        await using var db = new MySqlConnection(connectionString);
        await db.ExecuteAsync("DELETE FROM SavedScholarships WHERE scholarship_id=@id AND user_id=@me",
            new { id, me = Me });
        return NoContent();
    }

    // Check current privileges as well as the JWT, in case an admin was demoted.
    private async Task<long?> AdminId(MySqlConnection db)
    {
        if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id)) return null;
        return await db.ExecuteScalarAsync<long?>(
            "SELECT user_id FROM Users WHERE user_id=@id AND status='ACTIVE' AND `role`='Admin'", new { id });
    }

    [HttpPost, Authorize(Roles = "Admin")]
    public async Task<IActionResult> Create(Input input)
    {
        await using var db = new MySqlConnection(connectionString);
        var author = await AdminId(db);
        if (author == null) return Forbid();
        var id = await db.ExecuteScalarAsync<long>("""
            INSERT INTO Scholarships(title, description, deadline, created_by) VALUES (@title, @description, @deadline, @author);
            SELECT LAST_INSERT_ID();
            """, new { title = input.Title.Trim(), description = input.Description.Trim(), deadline = input.Deadline!.Value.Date, author });
        return CreatedAtAction(nameof(Detail), new { id }, new { scholarshipId = id });
    }

    [HttpPut("{id:long}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(long id, Input input)
    {
        await using var db = new MySqlConnection(connectionString);
        if (await AdminId(db) == null) return Forbid();
        var count = await db.ExecuteAsync("""
            UPDATE Scholarships SET title=@title, description=@description, deadline=@deadline WHERE scholarship_id=@id
            """, new { title = input.Title.Trim(), description = input.Description.Trim(), deadline = input.Deadline!.Value.Date, id });
        return count == 0 ? NotFound() : NoContent();
    }

    [HttpDelete("{id:long}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Delete(long id)
    {
        await using var db = new MySqlConnection(connectionString);
        if (await AdminId(db) == null) return Forbid();
        var count = await db.ExecuteAsync("DELETE FROM Scholarships WHERE scholarship_id=@id", new { id });
        return count == 0 ? NotFound() : NoContent();
    }
}
