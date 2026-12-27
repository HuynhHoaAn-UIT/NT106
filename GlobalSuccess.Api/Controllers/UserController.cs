using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;

namespace GlobalSuccess.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize] // Bắt buộc phải có JWT Token mới được truy cập
    public class UserController : ControllerBase
    {
        private readonly string _connectionString;

        public UserController(IConfiguration config)
        {
            _connectionString = config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Chưa cấu hình ConnectionStrings:DefaultConnection trong appsettings.json");
        }

        // 1. API XEM HỒ SƠ: GET /api/user/profile
        [HttpGet("profile")]
        public async Task<IActionResult> GetProfile()
        {
            // Trích xuất UserId từ Token JWT của người dùng đang gửi request
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !long.TryParse(userIdStr, out long userId))
                return Unauthorized("Token không hợp lệ hoặc không xác định được người dùng.");

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();

            string sql = @"
                SELECT 
                    user_id AS UserId, 
                    email AS Email, 
                    full_name AS FullName, 
                    avatar_url AS AvatarUrl, 
                    created_at AS CreatedAt 
                FROM Users 
                WHERE user_id = @UserId 
                  AND status = 'ACTIVE' -- [Task 30.1] Chỉ trả về hồ sơ nếu tài khoản còn hoạt động
                LIMIT 1";

            var user = await connection.QuerySingleOrDefaultAsync<UserProfileResponse>(sql, new { UserId = userId });

            if (user == null)
                return NotFound("Không tìm thấy thông tin người dùng trong hệ thống.");

            return Ok(user);
        }

        public sealed record Participation(bool IsMentor, bool IsStudent);

        [HttpGet("participation")]
        public async Task<IActionResult> GetParticipation()
        {
            if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
                return Unauthorized();
            await using var db = new MySqlConnection(_connectionString);
            var result = await db.QuerySingleOrDefaultAsync(
                "SELECT (`role` <> 'Admin' AND is_mentor=1) AS isMentor, (`role` <> 'Admin' AND COALESCE(is_mentor,0)=0) AS isStudent FROM Users WHERE user_id=@id AND status='ACTIVE'",
                new { id });
            if (result == null) return NotFound();
            return Ok(new Participation(Convert.ToBoolean(result.isMentor), Convert.ToBoolean(result.isStudent)));
        }

        [HttpPut("participation")]
        public async Task<IActionResult> SetParticipation(Participation input)
        {
            if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
                return Unauthorized();
            await using var db = new MySqlConnection(_connectionString);
            if (await db.ExecuteScalarAsync<bool>("SELECT EXISTS(SELECT 1 FROM Users WHERE user_id=@id AND `role`='Admin')", new { id }))
                return Forbid();
            await db.ExecuteAsync("""
                UPDATE Users SET is_mentor=@IsMentor, is_student=@IsUser
                WHERE user_id=@id AND status='ACTIVE' AND `role` <> 'Admin'
                """, new { input.IsMentor, IsUser = !input.IsMentor, id });
            return NoContent();
        }

        // 2. API CẬP NHẬT HỒ SƠ: PUT /api/user/profile
        [HttpPut("profile")]
        public async Task<IActionResult> UpdateProfile([FromBody] UpdateProfileRequest request)
        {
            // Trích xuất UserId từ Token JWT
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !long.TryParse(userIdStr, out long userId))
                return Unauthorized("Token không hợp lệ.");

            if (string.IsNullOrWhiteSpace(request.FullName))
                return BadRequest("Họ và tên không được để trống.");

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();

            string sql = @"
                UPDATE Users 
                SET full_name = @FullName, 
                    avatar_url = @AvatarUrl,
                    updated_at = NOW() 
                WHERE user_id = @UserId
                  AND status = 'ACTIVE'"; // [Task 30.1] Không cho phép cập nhật hồ sơ nếu tài khoản đã bị xóa

            int rowsAffected = await connection.ExecuteAsync(sql, new
            {
                FullName = request.FullName.Trim(),
                AvatarUrl = request.AvatarUrl?.Trim(),
                UserId = userId
            });

            if (rowsAffected == 0)
                return NotFound("Không thể cập nhật hồ sơ, người dùng không tồn tại.");

            return Ok(new { message = "Cập nhật hồ sơ thành công!" });
        }

        // 3. API TẢI LÊN ẢNH ĐẠI DIỆN: POST /api/user/upload-avatar
        [HttpPost("upload-avatar")]
        public async Task<IActionResult> UploadAvatar(IFormFile? file)
        {
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !long.TryParse(userIdStr, out long userId))
                return Unauthorized("Token không hợp lệ.");

            file ??= Request.Form.Files.FirstOrDefault();
            if (file == null || file.Length == 0)
                return BadRequest("Vui lòng chọn một file ảnh hợp lệ.");

            if (file.Length > 5 * 1024 * 1024)
                return BadRequest("Dung lượng ảnh không được vượt quá 5MB.");

            var allowedExtensions = new[] { ".jpg", ".jpeg", ".png", ".webp" };
            var extension = Path.GetExtension(file.FileName).ToLowerInvariant();
            if (!allowedExtensions.Contains(extension))
                return BadRequest("Định dạng file không được hỗ trợ. Vui lòng chọn ảnh JPG, PNG hoặc WEBP.");

            var uploadsFolder = Path.Combine(Directory.GetCurrentDirectory(), "wwwroot", "uploads", "avatars");
            if (!Directory.Exists(uploadsFolder))
                Directory.CreateDirectory(uploadsFolder);

            string uniqueFileName = $"avatar_{userId}_{DateTime.UtcNow.Ticks}{extension}";
            string filePath = Path.Combine(uploadsFolder, uniqueFileName);

            using (var stream = new FileStream(filePath, FileMode.Create))
            {
                await file.CopyToAsync(stream);
            }

            string avatarUrl = $"{Request.Scheme}://{Request.Host}/uploads/avatars/{uniqueFileName}";
            return Ok(new { avatarUrl });
        }

        [HttpGet("list")]
        public async Task<IActionResult> ListUsers()
        {
            if (!long.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
                return Unauthorized();

            using var db = new MySqlConnection(_connectionString);
            // Tra hai chiều theo chỉ mục (sender_id, receiver_id, message_id).
            return Ok(await db.QueryAsync("""
                SELECT u.user_id AS userId, u.full_name AS fullName, u.avatar_url AS avatarUrl,
                       GREATEST(
                           COALESCE((SELECT MAX(m.message_id) FROM Messages m
                                     WHERE m.sender_id = @id AND m.receiver_id = u.user_id), 0),
                           COALESCE((SELECT MAX(m.message_id) FROM Messages m
                                     WHERE m.sender_id = u.user_id AND m.receiver_id = @id), 0)
                       ) AS lastMessageId
                FROM Users u WHERE u.status = 'ACTIVE' AND u.user_id <> @id
                ORDER BY lastMessageId DESC, u.full_name, u.user_id
                """, new { id }));
        }

        // 4. [Task 30.1] API XÓA TÀI KHOẢN (SOFT DELETE): DELETE /api/user/account
        // Chức năng: Cập nhật trạng thái tài khoản thành 'DELETED' và ghi nhận thời gian xóa (deleted_at)
        // thay vì xóa cứng dòng dữ liệu để bảo toàn toàn vẹn khóa ngoại (Ticket hỗ trợ, lịch sử hoạt động...).
        [HttpDelete("account")]
        public async Task<IActionResult> DeleteAccount([FromBody] DeleteAccountRequest? request = null)
        {
            // Bước 1: Trích xuất UserId từ JWT Token của người dùng đang gửi request
            var userIdStr = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userIdStr) || !long.TryParse(userIdStr, out long userId))
                return Unauthorized("Token không hợp lệ hoặc không xác định được người dùng.");

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();

            // Bước 2: Truy vấn thông tin hiện tại của tài khoản trong bảng Users
            string checkSql = @"
                SELECT user_id, password_hash, status
                FROM Users
                WHERE user_id = @UserId
                LIMIT 1";
            var user = await connection.QuerySingleOrDefaultAsync<dynamic>(checkSql, new { UserId = userId });

            if (user == null)
                return NotFound("Không tìm thấy tài khoản trong hệ thống.");

            // Bước 3: Kiểm tra nếu tài khoản đã bị xóa trước đó thì không thực hiện lại
            string currentStatus = (string?)user.status ?? "ACTIVE";
            if (string.Equals(currentStatus, "DELETED", StringComparison.OrdinalIgnoreCase))
                return BadRequest("Tài khoản này đã bị xóa trước đó.");

            // Bước 4: (Tùy chọn) Nếu Client gửi kèm mật khẩu xác nhận thì đối chiếu BCrypt
            if (!string.IsNullOrWhiteSpace(request?.Password))
            {
                bool isPasswordValid = BCrypt.Net.BCrypt.Verify(request.Password, (string)user.password_hash);
                if (!isPasswordValid)
                    return Unauthorized("Mật khẩu xác nhận không chính xác.");
            }

            // Bước 5: Thực hiện Soft Delete - cập nhật status = 'DELETED' và deleted_at = NOW()
            string deleteSql = @"
                UPDATE Users
                SET status = 'DELETED',
                    deleted_at = NOW(),
                    updated_at = NOW()
                WHERE user_id = @UserId
                  AND status <> 'DELETED'";

            int rowsAffected = await connection.ExecuteAsync(deleteSql, new { UserId = userId });
            if (rowsAffected == 0)
                return NotFound("Không thể xóa tài khoản, vui lòng thử lại.");

            // Ghi chú cho Task 30.2: Sau bước này sẽ bổ sung thu hồi Jti (JWT Blacklist) tại đây.
            return Ok(new { message = "Tài khoản đã được xóa thành công." });
        }
    }

    // DTO (Data Transfer Object) dùng để trả về thông tin hồ sơ an toàn (không lộ password)
    public class UserProfileResponse
    {
        public long UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    // DTO nhận dữ liệu gửi lên khi muốn cập nhật
    public class UpdateProfileRequest
    {
        public string FullName { get; set; } = string.Empty;
        public string? AvatarUrl { get; set; }
    }

    // [Task 30.1] DTO nhận mật khẩu xác nhận khi xóa tài khoản (không bắt buộc nếu client gọi DELETE không kèm body)
    public class DeleteAccountRequest
    {
        public string? Password { get; set; }
    }
}
