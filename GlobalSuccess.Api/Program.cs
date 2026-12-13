using GlobalSuccess.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Security.Claims;
using Dapper;
using MySqlConnector;

var builder = WebApplication.CreateBuilder(args);

// Co dinh cong 5116 cho Server
builder.WebHost.UseUrls("http://localhost:5116");

// 1. Doc cau hinh tu appsettings.json
var jwtSettings = builder.Configuration.GetSection("JwtSettings");
var secretKeyStr = jwtSettings["SecretKey"];
if (string.IsNullOrWhiteSpace(secretKeyStr) || Encoding.UTF8.GetByteCount(secretKeyStr) < 32 ||
    string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("DefaultConnection")))
    throw new InvalidOperationException("Run Start-Local.ps1 or set JwtSettings__SecretKey (32+ bytes) and ConnectionStrings__DefaultConnection.");
var secretKey = Encoding.UTF8.GetBytes(secretKeyStr);
var issuer = jwtSettings["Issuer"] ?? "GlobalSuccessBackend";
var audience = jwtSettings["Audience"] ?? "GlobalSuccessDesktopClient";
var connStr = builder.Configuration.GetConnectionString("DefaultConnection");

// 2. Cau hinh JWT Authentication
builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = false;
    options.SaveToken = true;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidIssuer = issuer,

        ValidateAudience = true,
        ValidAudience = audience,

        ValidateIssuerSigningKey = true,
        IssuerSigningKey = new SymmetricSecurityKey(secretKey),

        ValidateLifetime = true,
        ClockSkew = TimeSpan.Zero
    };
    //task 30.2 Vô hiệu hóa jwt nếu tài khoản không còn trạng thái active
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            // Lấy user_id từ Claims của jwt đang gửi lên
            var userId = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
            if (!long.TryParse(userId, out var id) ||
                !long.TryParse(context.Principal?.FindFirstValue("auth_version"), out var version))
            {
                context.Fail("Token không hợp lệ.");
                return;
            }
            using var connection = new MySqlConnection(connStr);
            bool isActive = await connection.ExecuteScalarAsync<int>(
                "SELECT COUNT(1) FROM Users WHERE user_id = @id AND status = 'ACTIVE' AND auth_version = @version",
                new { id, version }) > 0;
            if (!isActive)
                context.Fail("Tài khoản đã bị xóa hoặc vô hiệu hóa.");
        }
    };
});

builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddScoped<EmailService>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<OtpStore>();

var wwwroot = Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
if (!Directory.Exists(wwwroot))
{
    Directory.CreateDirectory(wwwroot);
}

var app = builder.Build();

app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

// Endpoint kiem tra nhanh tren trinh duyet Web
app.MapGet("/", () => ">>> GlobalSuccess API dang chay thanh cong tai cong 5116! <<<");

app.MapControllers();

Console.WriteLine("==================================================");
Console.WriteLine(">>> SERVER GLOBAL SUCCESS API DANG HOAT DONG! <<<");
Console.WriteLine(">>> Dia chi lang nghe: http://localhost:5116  <<<");
Console.WriteLine("==================================================");

app.Run();
