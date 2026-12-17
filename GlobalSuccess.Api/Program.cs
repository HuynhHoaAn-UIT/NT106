using GlobalSuccess.Api.Services;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using System.Security.Claims;
using Dapper;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using MySqlConnector;

var builder = WebApplication.CreateBuilder(args);

// Socket Server xác thực qua loopback. Desktop bên ngoài chỉ truy cập HTTPS.
var certDir = Environment.GetEnvironmentVariable("NT106_TLS_DIR");
if (certDir != null)
{
    builder.Configuration["Kestrel:Endpoints:Public:Url"] ??= "https://0.0.0.0:443";
    builder.Configuration["Kestrel:Endpoints:Public:Certificate:Path"] = Path.Combine(certDir, "fullchain.pem");
    builder.Configuration["Kestrel:Endpoints:Public:Certificate:KeyPath"] = Path.Combine(certDir, "privkey.pem");
}
builder.WebHost.ConfigureKestrel(options =>
{
    options.Listen(System.Net.IPAddress.Loopback, 5116);
    if (certDir != null)
    {
        options.Limits.MaxRequestBodySize = 6 * 1024 * 1024;
    }
});

// 1. Doc cau hinh tu appsettings.json
var jwtSettings = builder.Configuration.GetSection("JwtSettings");
var secretKeyStr = jwtSettings["SecretKey"];
if (string.IsNullOrWhiteSpace(secretKeyStr) || Encoding.UTF8.GetByteCount(secretKeyStr) < 32)
    throw new InvalidOperationException("Configure JwtSettings:SecretKey (32+ bytes) in user secrets or environment.");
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
            if (!long.TryParse(userId, out var id))
            {
                context.Fail("Token không hợp lệ.");
                return;
            }
            using var connection = new MySqlConnection(connStr);
            var hash = await connection.ExecuteScalarAsync<string>(
                "SELECT password_hash FROM Users WHERE user_id = @id AND status = 'ACTIVE'",
                new { id });
            if (string.IsNullOrEmpty(hash) ||
                context.Principal?.FindFirstValue("session_stamp") != JwtTokenService.SessionStamp(secretKey, hash))
                context.Fail("Phiên đăng nhập không còn hiệu lực.");
        }
    };
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = 429;
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(http =>
    {
        if (!http.Request.IsHttps || !http.Request.Path.StartsWithSegments("/api/auth"))
            return RateLimitPartition.GetNoLimiter("internal");
        return RateLimitPartition.GetFixedWindowLimiter(http.Connection.RemoteIpAddress!.ToString(),
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) });
    });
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
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => "GlobalSuccess API");
app.MapGet("/health/ready", async (CancellationToken stop) =>
{
    try
    {
        await using var db = new MySqlConnection(connStr);
        await db.OpenAsync(stop);
        await db.ExecuteAsync(new CommandDefinition(
            "SELECT user_id FROM Users LIMIT 1", cancellationToken: stop));
        return Results.Ok();
    }
    catch (MySqlException) { return Results.StatusCode(503); }
});
app.MapControllers();
app.Run();
