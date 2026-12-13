using Dapper;
using GlobalSuccess.Api.Services;
using Microsoft.AspNetCore.Authorization;

using Microsoft.AspNetCore.Mvc;
using MySqlConnector;

namespace GlobalSuccess.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController(IConfiguration config, JwtTokenService jwt, EmailService emailService,
        OtpStore codes) : ControllerBase
    {
        private readonly string _connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException("Missing DefaultConnection");

        private sealed class Account
        {
            public long Id { get; set; }
            public string Email { get; set; } = "";
            public string Status { get; set; } = "";
            public long Version { get; set; }
            public string FullName { get; set; } = "";
            public string PasswordHash { get; set; } = "";
        }

        private async Task<Account?> Find(string email)
        {
            using var db = new MySqlConnection(_connectionString);
            return await db.QuerySingleOrDefaultAsync<Account>("""
                SELECT user_id AS Id, email, UPPER(status) AS Status, auth_version AS Version,
                       full_name AS FullName, password_hash AS PasswordHash
                FROM Users WHERE email = @Email
                """, new { Email = email.Trim().ToLowerInvariant() });
        }

        private IActionResult Duplicate(Account? existing) => existing?.Status == "DELETED"
            ? Conflict("Tài khoản đã xóa. Hãy xác minh email để khôi phục tài khoản cũ.")
            : BadRequest("Email này đã được sử dụng.");

        [HttpPost("register")]
        public async Task<IActionResult> Register(RegisterRequest request)
        {
            var email = request.Email.Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(request.FullName) || string.IsNullOrWhiteSpace(request.Password)
                || !new System.ComponentModel.DataAnnotations.EmailAddressAttribute().IsValid(email)
                || email.Length > 254 || request.FullName.Trim().Length > 255)
                return BadRequest("Tên, email hoặc mật khẩu không hợp lệ.");

            var existing = await Find(email);
            if (existing != null) return Duplicate(existing);
            using var db = new MySqlConnection(_connectionString);
            try
            {
                await db.ExecuteAsync("""
                    INSERT INTO Users (email, password_hash, full_name, status, created_at)
                    VALUES (@email, @hash, @name, 'ACTIVE', NOW())
                    """, new { email, hash = BCrypt.Net.BCrypt.HashPassword(request.Password), name = request.FullName.Trim() });
            }
            catch (MySqlException ex) when (ex.Number == 1062)
            {
                return Duplicate(await Find(email));
            }
            return Ok("Đăng ký tài khoản thành công!");
        }

        [HttpPost("login")]
        public async Task<IActionResult> Login(LoginRequest request)
        {
            var user = await Find(request.Email);
            if (user?.Status != "ACTIVE" || string.IsNullOrWhiteSpace(request.Password)
                || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
                return Unauthorized("Email hoặc mật khẩu không chính xác, hoặc tài khoản đã bị vô hiệu hóa.");

            return Ok(new AuthResponse
            {
                Token = jwt.CreateToken(user.Id, user.Email, user.FullName, user.Version),
                UserId = user.Id, Email = user.Email, FullName = user.FullName
            });
        }

        [Authorize]
        [HttpGet("profile")]
        public IActionResult GetProfile() => Ok(new { message = $"Xin chào {User.Identity?.Name}!" });

        [HttpPost("forgot-password")]
        public Task<IActionResult> ForgotPassword(ForgotPasswordRequest request) => SendCode(request.Email, false);

        [HttpPost("restore/request")]
        public Task<IActionResult> RequestRestore(ForgotPasswordRequest request) => SendCode(request.Email, true);

        private async Task<IActionResult> SendCode(string email, bool restore)
        {
            var user = await Find(email);
            if (user == null || user.Status != (restore ? "DELETED" : "ACTIVE"))
                return NotFound("Không có tài khoản phù hợp với yêu cầu này.");

            var code = codes.Issue(user.Id, user.Status, user.Version);
            if (code == null) return StatusCode(429, "Vui lòng chờ 60 giây trước khi gửi lại mã.");
            try
            {
                // Always use the address stored on the original account.
                await emailService.SendOtpAsync(user.Email, code, restore);
            }
            catch (Exception)
            {
                codes.Cancel(user.Id, code);
                return StatusCode(503, "Không gửi được email xác minh. Vui lòng thử lại sau.");
            }
            return Ok("Đã gửi mã OTP.");
        }

        [HttpPost("verify-otp")]
        public async Task<IActionResult> VerifyOtp(VerifyOtpRequest request)
        {
            var user = await Find(request.Email);
            if (user == null || !codes.Check(user.Id, user.Status, user.Version, request.Otp, false))
                return BadRequest("Mã OTP không hợp lệ hoặc đã hết hạn.");
            return Ok("Mã OTP chính xác!");
        }

        [HttpPost("reset-password")]
        public Task<IActionResult> ResetPassword(ResetPasswordRequest request) => Complete(request, false);

        [HttpPost("restore/confirm")]
        public Task<IActionResult> ConfirmRestore(ResetPasswordRequest request) => Complete(request, true);

        private async Task<IActionResult> Complete(ResetPasswordRequest request, bool restore)
        {
            if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
                return BadRequest("Mật khẩu mới phải có ít nhất 8 ký tự.");

            var user = await Find(request.Email);
            if (user == null || user.Status != (restore ? "DELETED" : "ACTIVE")
                || !codes.Check(user.Id, user.Status, user.Version, request.Otp, true))
                return BadRequest("Mã OTP không hợp lệ hoặc đã hết hạn.");

            using var db = new MySqlConnection(_connectionString);
            var changed = await db.ExecuteAsync("""
                UPDATE Users SET password_hash = @hash, status = 'ACTIVE', deleted_at = NULL,
                    updated_at = NOW(), auth_version = auth_version + 1
                WHERE user_id = @Id AND status = @Status AND auth_version = @Version
                """, new { hash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword), user.Id, user.Status, user.Version });
            if (changed != 1) return Conflict("Trạng thái tài khoản đã thay đổi. Hãy yêu cầu mã mới.");
            return Ok(restore ? "Đã khôi phục tài khoản." : "Đã đặt lại mật khẩu.");
        }
    }

    public class RegisterRequest
    {
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }

    public class LoginRequest
    {
        public string Email { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
    }

    public class AuthResponse
    {
        public string Token { get; set; } = string.Empty;
        public long UserId { get; set; }
        public string Email { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
    }

    public class ForgotPasswordRequest
    {
        public string Email { get; set; } = string.Empty;
    }
    public class VerifyOtpRequest
    {
        public string Email { get; set; } = string.Empty;
        public string Otp { get; set; } = string.Empty;
    }
    public class ResetPasswordRequest
    {
        public string Email { get; set; } = string.Empty;
        public string Otp { get; set; } = string.Empty;
        public string NewPassword { get; set; } = string.Empty;
    }
}