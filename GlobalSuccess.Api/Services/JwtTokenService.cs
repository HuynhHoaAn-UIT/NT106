using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;

namespace GlobalSuccess.Api.Services
{
    public class JwtTokenService
    {
        private readonly IConfiguration _config;

        public JwtTokenService(IConfiguration config)
        {
            _config = config;
        }

        // Đổi mật khẩu khi khôi phục làm mất hiệu lực JWT cũ mà không thêm cột DB.
        internal static string SessionStamp(byte[] key, string passwordHash) =>
            Convert.ToHexString(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes("session:" + passwordHash)));

        public string CreateToken(long userId, string email, string fullName, string passwordHash, string role = "User")
        {
            var jwtSettings = _config.GetSection("JwtSettings");
            //signature
            var secretKey = jwtSettings["SecretKey"]
                ?? throw new InvalidOperationException("Chưa cấu hình SecretKey trong appsettings.json");

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secretKey));
            //Tạo creds bằng thuật toán HmacSha256 — đây chính là phần tạo ra Header ("alg": "HS256") và công thức ký Signature.
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

            // Các Claims mang thông tin định danh của người dùng (payload)
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, userId.ToString()),
                new Claim(ClaimTypes.Role, role),
                new Claim(ClaimTypes.Email, email),
                new Claim(ClaimTypes.Name, fullName),
                //Lấy password_hash hiện tại của user trong MySQL,
                //đem băm với secretKey (bằng HMACSHA256) rồi nhét kết quả vào JWT dưới tên "session_stamp"
                new Claim("session_stamp", SessionStamp(Encoding.UTF8.GetBytes(secretKey), passwordHash)),
                //Tại sao cần: Bình thường JWT có hạn 120 phút, nên nếu user đổi mật khẩu giữa chừng thì token cũ vẫn còn hạn và kẻ xấu vẫn dùng được.
                //Nhờ có session_stamp, mỗi lần gọi API, Program.cs (OnTokenValidated) sẽ lấy password_hash mới nhất trong DB tính lại SessionStamp để so sánh.
                //Nếu user đã đổi mật khẩu → password_hash đổi → session_stamp lệch nhau → token cũ bị vô hiệu hóa ngay lập tức (mà không cần tạo thêm cột mới trong DB).
                new Claim(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString())
                //Gắn cho mỗi token một mã định danh duy nhất
            };

            var expiryMinutes = double.Parse(jwtSettings["ExpiryMinutes"] ?? "120");

            var token = new JwtSecurityToken(
                issuer: jwtSettings["Issuer"],
                audience: jwtSettings["Audience"],
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(expiryMinutes),
                signingCredentials: creds // // -> Dùng SecretKey + HS256 để ký
            );
            //header sẽ được sinh ra tại đây luôn {"alg": "HS256", "typ": "JWT"}
            //rồi mã hóa Base64Url ghép vào đầu chuỗi JWT luôn.
            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}