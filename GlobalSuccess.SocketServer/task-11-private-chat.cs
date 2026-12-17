using System.Net.Http.Json;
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
    private sealed record Session(long Id, DateTime Expires, string Token);
    private readonly Func<string, Task<bool>> active;
    private static readonly HttpClient api = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
        { Timeout = TimeSpan.FromSeconds(4) };

    private static async Task<bool> CheckApiAsync(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "http://127.0.0.1:5116/api/auth/profile");
        request.Headers.Authorization = new("Bearer", token);
        try
        {
            using var response = await api.SendAsync(request);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    internal record Receipt(long MessageId, DateTime SentAtUtc, string? Error = null);
    internal delegate Task<Receipt> SaveMessage(string token, long receiverId, string text, string requestId);
    private readonly SaveMessage save;

    private static async Task<Receipt> SaveAsync(string token, long receiverId, string text, string requestId)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "http://127.0.0.1:5116/api/messages")
        {
            Content = JsonContent.Create(new { receiverId, text, requestId })
        };
        request.Headers.Authorization = new("Bearer", token);
        try
        {
            using var response = await api.SendAsync(request);
            if (!response.IsSuccessStatusCode)
                return new(0, default, (int)response.StatusCode switch
                {
                    401 or 403 => "AUTH_REQUIRED",
                    404 => "INVALID_RECEIVER",
                    409 => "REQUEST_CONFLICT",
                    _ => "SAVE_FAILED"
                });

            var result = await response.Content.ReadFromJsonAsync<Receipt>();
            if (result is { MessageId: > 0 }) return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or IOException)
        {
            // Không xác nhận gửi thành công nếu API chưa trả về mã tin nhắn.
        }
        return new(0, default, "SAVE_FAILED");
    }

    private readonly Dictionary<ChatClient, Session> sessions = new();
    private readonly TokenValidationParameters? validation;

    internal PrivateChat(string? secret, string issuer, string audience, Func<string, Task<bool>> check, SaveMessage persist)
    {
        active = check;
        save = persist;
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
        Environment.GetEnvironmentVariable("JwtSettings__Audience") ?? "GlobalSuccessDesktopClient", CheckApiAsync, SaveAsync);

    public void Leave(ChatClient client)
    {
        lock (sessions) sessions.Remove(client);
    }

    private static void Error(ChatClient client, string requestId, string code, string message) =>
        client.Send(Frame("ERROR", requestId, new { code, message }));

    public async Task AuthenticateAsync(ChatClient client, string requestId, JsonElement body)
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
                if (long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out long userId) && userId > 0 && await active(token))
                {
                    lock (sessions)
                    {
                        if (client.Send(Frame("AUTH_RESULT", requestId, new { userId })))
                            sessions[client] = new Session(userId, validated.ValidTo, token);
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

    public async Task DeliverAsync(ChatClient client, string requestId, JsonElement body)
    {
        long receiverId = body.GetProperty("receiverId").GetInt64();
        string? text = body.GetProperty("text").GetString();
        if (receiverId <= 0 || string.IsNullOrWhiteSpace(text) || text.Length > 4096)
            throw new FormatException();

        Session? sender;
        lock (sessions) sessions.TryGetValue(client, out sender);
        if (sender == null || sender.Expires <= DateTime.UtcNow)
        {
            Leave(client);
            Error(client, requestId, "AUTH_REQUIRED", "Authenticate first.");
            return;
        }
        long senderId = sender.Id;
        if (receiverId == senderId)
        {
            Error(client, requestId, "INVALID_RECEIVER", "Choose another account.");
            return;
        }

        // API xác minh JWT và lưu trước khi gửi tới bất kỳ kết nối nào.
        var receipt = await save(sender.Token, receiverId, text, requestId);
        if (receipt.Error is { } error)
        {
            if (error == "AUTH_REQUIRED") Leave(client);
            Error(client, requestId, error, "Could not confirm message.");
            return;
        }
        var message = Frame("PRIVATE_MESSAGE", requestId, new
        {
            messageId = receipt.MessageId, senderId, receiverId, text,
            sentAtUtc = DateTime.SpecifyKind(receipt.SentAtUtc, DateTimeKind.Utc)
        });
        KeyValuePair<ChatClient, Session>[] peers;
        lock (sessions)
        {
            if (ReferenceEquals(sessions.GetValueOrDefault(client), sender)) client.Send(message);
            peers = sessions.Where(x => x.Value.Id == receiverId && x.Value.Expires > DateTime.UtcNow).ToArray();
        }
        var allowed = await Task.WhenAll(peers.Select(x => active(x.Value.Token)));
        lock (sessions)
        {
            var now = DateTime.UtcNow;
            for (int i = 0; i < peers.Length; i++)
            {
                var (peer, session) = peers[i];
                if (allowed[i] && session.Expires > now && ReferenceEquals(sessions.GetValueOrDefault(peer), session))
                    peer.Send(message);
            }
        }
    }
}
