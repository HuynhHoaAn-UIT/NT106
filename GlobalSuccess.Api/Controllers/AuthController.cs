using Dapper;
using GlobalSuccess.Api.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;

namespace GlobalSuccess.Api.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly IConfiguration _config;
        private readonly JwtTokenService _jwtService;
        private readonly EmailService _emailService;
        private readonly string _connectionString;
        private readonly OtpStore codes;
        private readonly ILogger<AuthController> _logger;

        public AuthController(IConfiguration config, JwtTokenService jwtService, EmailService emailService, OtpStore otpStore, ILogger<AuthController> logger)
        {
            _config = config;
            _jwtService = jwtService;
            _emailService = emailService;
            codes = otpStore;
            _logger = logger;
            // Đọc chuỗi kết nối MySQL Azure từ appsettings.json
            _connectionString = _config.GetConnectionString("DefaultConnection")
                ?? throw new InvalidOperationException("Chưa cấu hình ConnectionStrings:DefaultConnection trong appsettings.json");
        }
        // 1. API ĐĂNG KÝ: POST /api/auth/register
        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] RegisterRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
                return BadRequest("Email và Mật khẩu không được để trống.");

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();

            // Kiểm tra email đã có trong bảng Users chưa
            string checkSql = "SELECT COALESCE(status, 'ACTIVE') FROM Users WHERE email = @Email LIMIT 1";
            var status = await connection.ExecuteScalarAsync<string>(checkSql, new { Email = request.Email.Trim() });
            if (string.Equals(status, "DELETED", StringComparison.OrdinalIgnoreCase))
                return Conflict("Tài khoản đã xóa. Hãy xác minh email để khôi phục tài khoản cũ.");
            if (status != null)
                return BadRequest("Email này đã được sử dụng. Vui lòng chọn email khác.");

            // Băm mật khẩu bằng BCrypt
            string passwordHash = BCrypt.Net.BCrypt.HashPassword(request.Password);

            // Thêm người dùng mới vào bảng Users (mặc định status = 'ACTIVE')
            string insertSql = @"
                INSERT INTO Users (email, password_hash, full_name, status, created_at)
                VALUES (@Email, @PasswordHash, @FullName, 'ACTIVE', NOW());
                SELECT LAST_INSERT_ID();";

            long newUserId = await connection.ExecuteScalarAsync<long>(insertSql, new
            {
                Email = request.Email.Trim(),
                PasswordHash = passwordHash,
                FullName = request.FullName.Trim()
            });

            return Ok("Đăng ký tài khoản thành công!");
        }
        // 2. API ĐĂNG NHẬP: POST /api/auth/login
        [HttpPost("login")]
        public async Task<IActionResult> Login([FromBody] LoginRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
                return BadRequest("Vui lòng nhập Email và Mật khẩu.");

            using var connection = new MySqlConnection(_connectionString);
            await connection.OpenAsync();

            // Tìm user theo Email trong MySQL Azure (lấy thêm cột status cho Task 30.1)
            string querySql = "SELECT user_id, email, password_hash, full_name, status, CASE WHEN `role`='Admin' THEN 'Admin' WHEN is_mentor=1 THEN 'Mentor' ELSE 'User' END AS account_role FROM Users WHERE email = @Email LIMIT 1";
            dynamic? user;
            try
            {
                //sử dụng dapper để ánh xạ email vào @email
                user = await connection.QuerySingleOrDefaultAsync<dynamic>(querySql, new { request.Email });
            }
            catch (MySqlException e) when (e.Number == 1054)
            //số lỗi 1054 là để dự phòng nếu database cũ chưa có cột role thì mặc định gán 'User' để vẫn đăng nhập được
            {
                // Preserve Admin access on older databases without is_mentor.
                try
                {
                    user = await connection.QuerySingleOrDefaultAsync<dynamic>(
                        "SELECT user_id, email, password_hash, full_name, status, `role` AS account_role FROM Users WHERE email = @Email LIMIT 1",
                        new { request.Email });
                }
                catch (MySqlException legacy) when (legacy.Number == 1054)
                {
                    user = await connection.QuerySingleOrDefaultAsync<dynamic>(
                        "SELECT user_id, email, password_hash, full_name, status, 'User' AS account_role FROM Users WHERE email = @Email LIMIT 1",
                        new { request.Email });
                }
            }

            string clientIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

            if (user == null)
            {
                _logger.LogWarning("Đăng nhập thất bại: không tìm thấy tài khoản {Email} từ IP {ClientIp}", request.Email, clientIp);
                return Unauthorized("Email hoặc Mật khẩu không chính xác.");
            }

            // [Task 30.1] Chặn đăng nhập nếu tài khoản đã bị xóa hoặc vô hiệu hóa
            string accountStatus = (string?)user.status ?? "ACTIVE";
            if (!string.Equals(accountStatus, "ACTIVE", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogWarning("Đăng nhập bị chặn: tài khoản {Email} đang ở trạng thái {Status} từ IP {ClientIp}", request.Email, accountStatus, clientIp);
                return Unauthorized("Tài khoản này đã bị xóa hoặc vô hiệu hóa.");
            }

            // So khớp mật khẩu với chuỗi hash trong database
            bool isPasswordCorrect = BCrypt.Net.BCrypt.Verify(request.Password, (string)user.password_hash);
            if (!isPasswordCorrect)
            {
                _logger.LogWarning("Đăng nhập thất bại: sai mật khẩu cho {Email} từ IP {ClientIp}", request.Email, clientIp);
                return Unauthorized("Email hoặc Mật khẩu không chính xác.");
            }

            // Sinh chuỗi JWT Token (Task 26)
            string role = ((string?)user.account_role) switch { "Admin" => "Admin", "Mentor" => "Mentor", _ => "User" };
            string token = _jwtService.CreateToken((long)user.user_id, (string)user.email, (string)user.full_name, (string)user.password_hash, role);

            _logger.LogInformation("Đăng nhập thành công: UserId={UserId}, Email={Email}, Role={Role}, IP={ClientIp}", (long)user.user_id, (string)user.email, role, clientIp);

            return Ok(new AuthResponse
            {
                Token = token,
                Role = role,
                UserId = (long)user.user_id,
                Email = (string)user.email,
                FullName = (string)user.full_name
            });
        }
        // 3. API TEST BẢO MẬT BẰNG JWT
        [Authorize] // Bắt buộc phải có Bearer Token
        [HttpGet("profile")]
        public IActionResult GetProfile()
        {
            var userEmail = User.FindFirst(System.Security.Claims.ClaimTypes.Email)?.Value;
            return Ok(new { message = $"Xin chào {userEmail}, bạn đã gửi JWT Token chính xác!" });
        }
        private sealed class Account
        {
            public long Id { get; set; }
            public string Email { get; set; } = "";
            public string Status { get; set; } = "";
            public string PasswordHash { get; set; } = "";
        }

        private async Task<Account?> Find(string email)
        {
            if (string.IsNullOrWhiteSpace(email)) return null;
            using var db = new MySqlConnection(_connectionString);
            return await db.QuerySingleOrDefaultAsync<Account>("""
                SELECT user_id AS Id, email, UPPER(status) AS Status, password_hash AS PasswordHash
                FROM Users WHERE email = @Email
                """, new { Email = email.Trim() });
        }

        [HttpPost("forgot-password")]
        public Task<IActionResult> ForgotPassword(ForgotPasswordRequest request) => SendCode(request.Email, false);

        [HttpPost("restore/request")]
        public Task<IActionResult> RequestRestore(ForgotPasswordRequest request) => SendCode(request.Email, true);

        private async Task<IActionResult> SendCode(string email, bool restore)
        {
            var user = await Find(email);
            if (user == null || user.Status != (restore ? "DELETED" : "ACTIVE"))
                return NotFound("Không có tài khoản phù hợp với yêu cầu này.");

            var code = codes.Issue(user.Id, user.Status, user.PasswordHash);
            if (code == null) return StatusCode(429, "Vui lòng chờ 60 giây trước khi gửi lại mã.");
            try
            {
                // Always use the address stored on the original account.
                await _emailService.SendOtpAsync(user.Email, code, restore);
            }
            catch (Exception)
            {
                codes.Cancel(user.Id, code);
                return StatusCode(503, "Không gửi được email xác minh. Vui lòng thử lại sau.");
            }
            return Ok("Đã gửi mã OTP.");
        }

        [HttpPost("verify-otp")]
        public Task<IActionResult> VerifyOtp(VerifyOtpRequest request) => VerifyCode(request, "ACTIVE");

        [HttpPost("restore/verify")]
        public Task<IActionResult> VerifyRestore(VerifyOtpRequest request) => VerifyCode(request, "DELETED");

        private async Task<IActionResult> VerifyCode(VerifyOtpRequest request, string status)
        {
            var user = await Find(request.Email);
            if (user == null || user.Status != status || !codes.Check(user.Id, user.Status, user.PasswordHash, request.Otp, false))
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

            if (System.Text.Encoding.UTF8.GetByteCount(request.NewPassword) > 72)
                return BadRequest("Mật khẩu không được vượt quá 72 byte UTF-8.");

            var user = await Find(request.Email);
            if (user == null || user.Status != (restore ? "DELETED" : "ACTIVE")
                || !codes.Check(user.Id, user.Status, user.PasswordHash, request.Otp, true))
                return BadRequest("Mã OTP không hợp lệ hoặc đã hết hạn.");

            using var db = new MySqlConnection(_connectionString);
            var changed = await db.ExecuteAsync("""
                UPDATE Users SET password_hash = @hash, status = 'ACTIVE', deleted_at = NULL,
                    updated_at = NOW()
                WHERE user_id = @Id AND status = @Status AND email = @Email AND BINARY password_hash = BINARY @PasswordHash
                """, new { hash = BCrypt.Net.BCrypt.HashPassword(request.NewPassword), user.Id, user.Status, user.Email, user.PasswordHash });
            if (changed != 1) return Conflict("Trạng thái tài khoản đã thay đổi. Hãy yêu cầu mã mới.");
            return Ok(restore ? "Đã khôi phục tài khoản." : "Đã đặt lại mật khẩu.");
        }
    }

    // KHAI BÁO CÁC MODEL NHẬN DỮ LIỆU NGAY TẠI ĐÂY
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
        public string Role { get; set; } = "User";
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