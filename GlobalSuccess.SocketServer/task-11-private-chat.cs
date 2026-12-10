using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using static ChatRouter;

// Phiên riêng chỉ tồn tại trên kết nối đã xác thực. Phòng CHAT_JOIN vẫn hoạt động độc lập.
internal sealed class PrivateChat
{
    private sealed record Session(long Id, DateTime Expires);
    private readonly Dictionary<ChatClient, Session> sessions = new();
    private readonly TokenValidationParameters? validation;

    internal PrivateChat(string? secret, string issuer, string audience)
    {
        if (string.IsNullOrWhiteSpace(secret) || Encoding.UTF8.GetByteCount(secret) < 32)
        {
            Console.WriteLine("Private chat disabled: set JwtSettings__SecretKey (at least 32 UTF-8 bytes).");
            return;
        }

        validation = new TokenValidationParameters
        {
            RequireSignedTokens = true, ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(secret)),
            ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
            ValidateIssuer = true, ValidIssuer = issuer,
            ValidateAudience = true, ValidAudience = audience,
            ValidateLifetime = true, RequireExpirationTime = true, ClockSkew = TimeSpan.Zero
        };
    }

    public static PrivateChat FromEnvironment() => new(
        Environment.GetEnvironmentVariable("JwtSettings__SecretKey"),
        Environment.GetEnvironmentVariable("JwtSettings__Issuer") ?? "GlobalSuccessBackend",
        Environment.GetEnvironmentVariable("JwtSettings__Audience") ?? "GlobalSuccessDesktopClient");

    public void Leave(ChatClient client)
    {
        lock (sessions) sessions.Remove(client);
    }

    private static void Error(ChatClient client, string requestId, string code, string message) =>
        client.Send(Frame("ERROR", requestId, new { code, message }));

    public void Authenticate(ChatClient client, string requestId, JsonElement body)
    {
        Leave(client);
        if (validation is null)
        {
            Error(client, requestId, "AUTH_UNAVAILABLE", "Private chat is not configured.");
            return;
        }

        string? token = body.GetProperty("token").GetString();
        if (token is { Length: > 0 and <= 16384 })
        {
            try
            {
                var handler = new JwtSecurityTokenHandler { MapInboundClaims = false };
                var principal = handler.ValidateToken(token, validation, out var validated);
                var id = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long userId) && userId > 0)
                {
                    lock (sessions)
                    {
                        if (client.Send(Frame("AUTH_RESULT", requestId, new { userId })))
                            sessions[client] = new Session(userId, validated.ValidTo);
                    }
                    return;
                }
            }
            catch (Exception ex) when (ex is SecurityTokenException or ArgumentException or FormatException)
            {
                // Không ghi JWT hoặc chi tiết lỗi xác thực vào log.
            }
        }
        Error(client, requestId, "INVALID_TOKEN", "Invalid or expired token.");
    }

    public void Deliver(ChatClient client, string requestId, JsonElement body)
    {
        long receiverId = body.GetProperty("receiverId").GetInt64();
        string? text = body.GetProperty("text").GetString();
        if (receiverId <= 0 || string.IsNullOrWhiteSpace(text) || text.Length > 4096)
            throw new FormatException();

        lock (sessions)
        {
            var now = DateTime.UtcNow;
            if (!sessions.TryGetValue(client, out var sender) || sender.Expires <= now)
            {
                sessions.Remove(client);
                Error(client, requestId, "AUTH_REQUIRED", "Authenticate first.");
                return;
            }

            long senderId = sender.Id;
            if (receiverId == senderId)
            {
                Error(client, requestId, "INVALID_RECEIVER", "Choose another account.");
                return;
            }

            // Chỉ gửi đến các phiên còn hạn của người nhận. Không tin senderId do client gửi.
            byte[] message = Frame("PRIVATE_MESSAGE", requestId, new { senderId, receiverId, text, sentAtUtc = now });
            bool queued = false;
            foreach (var (peer, session) in sessions)
                if (session.Id == receiverId && session.Expires > now)
                    queued |= peer.Send(message);

            if (queued) client.Send(message);
            else Error(client, requestId, "USER_OFFLINE", "Recipient is unavailable.");
        }
    }
}
