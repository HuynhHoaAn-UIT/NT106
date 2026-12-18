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
        [param: Required, StringLength(10000)] string Description);

    private const string Select = """
        SELECT scholarship_id AS scholarshipId, title, description,
               created_by AS createdBy, created_at AS createdAt FROM Scholarships
        """;

    [HttpGet]
    public async Task<IActionResult> List()
    {
        await using var db = new MySqlConnection(connectionString);
        return Ok(await db.QueryAsync(Select + " ORDER BY scholarship_id DESC"));
    }

    [HttpGet("{id:long}")]
    public async Task<IActionResult> Detail(long id)
    {
        await using var db = new MySqlConnection(connectionString);
        var row = await db.QuerySingleOrDefaultAsync(Select + " WHERE scholarship_id=@id", new { id });
        if (row == null) return NotFound();
        return Ok(row);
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
            INSERT INTO Scholarships(title, description, created_by) VALUES (@title, @description, @author);
            SELECT LAST_INSERT_ID();
            """, new { title = input.Title.Trim(), description = input.Description.Trim(), author });
        return CreatedAtAction(nameof(Detail), new { id }, new { scholarshipId = id });
    }

    [HttpPut("{id:long}"), Authorize(Roles = "Admin")]
    public async Task<IActionResult> Update(long id, Input input)
    {
        await using var db = new MySqlConnection(connectionString);
        if (await AdminId(db) == null) return Forbid();
        var count = await db.ExecuteAsync("""
            UPDATE Scholarships SET title=@title, description=@description WHERE scholarship_id=@id
            """, new { title = input.Title.Trim(), description = input.Description.Trim(), id });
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
