using System.Buffers.Binary;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;

// Chạy với --self-test. Khóa tạm và cổng tạm chỉ dành cho router của bài test.
internal static class PrivateChatTest
{
    public static async Task RunAsync()
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var ct = stop.Token;
        string secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var router = new ChatRouter(new PrivateChat(secret, "test", "desktop", _ => Task.FromResult(true),
            (_, _, text, _) => Task.FromResult(text == "fail"
                ? new PrivateChat.Receipt(0, default, "SAVE_FAILED")
                : new PrivateChat.Receipt(123, DateTime.UtcNow))));
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var workers = new List<Task>();
        using var a = new TcpClient();
        using var b = new TcpClient();
        using var c = new TcpClient();

        string Token(long id, bool expired = false, bool forged = false)
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(forged ? secret + "x" : secret);
            var key = new SymmetricSecurityKey(bytes);
            var jwt = new JwtSecurityToken("test", "desktop",
                new[] { new Claim(ClaimTypes.NameIdentifier, id.ToString()) },
                expires: DateTime.UtcNow.AddMinutes(expired ? -1 : 5),
                signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
            return new JwtSecurityTokenHandler().WriteToken(jwt);
        }

        async Task Send(TcpClient peer, string type, object body)
        {
            var frame = ChatRouter.Frame(type, Guid.NewGuid().ToString("N"), body);
            await peer.GetStream().WriteAsync(frame, ct);
        }

        async Task<JsonElement> Read(TcpClient peer, string expected, string? code = null)
        {
            var stream = peer.GetStream();
            var prefix = new byte[4];
            await stream.ReadExactlyAsync(prefix, ct);
            int size = BinaryPrimitives.ReadInt32BigEndian(prefix);
            if (size is <= 0 or > 1048576) throw new InvalidDataException("Bad length");
            var data = new byte[size];
            await stream.ReadExactlyAsync(data, ct);
            var packet = JsonSerializer.Deserialize<JsonElement>(data);
            string? type = packet.GetProperty("header").GetProperty("type").GetString();
            var body = packet.GetProperty("body");
            if (type != expected || (code != null && body.GetProperty("code").GetString() != code))
                throw new InvalidDataException($"Expected {expected} {code}, received {type}");
            return body;
        }

        try
        {
            foreach (var peer in new[] { a, b, c })
            {
                await peer.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port, ct);
                workers.Add(router.HandleClientAsync(await listener.AcceptTcpClientAsync(ct), ct));
                await Send(peer, "CHAT_JOIN", new { roomId = "local-demo" });
                await Read(peer, "CHAT_JOIN_RESULT");
            }

            var dm = new { receiverId = 2, senderId = 999, text = "Chào B" };
            await Send(a, "PRIVATE_MESSAGE", dm);
            await Read(a, "ERROR", "AUTH_REQUIRED");
            foreach (string bad in new[] { Token(1, expired: true), Token(1, forged: true) })
            {
                await Send(a, "AUTH", new { token = bad });
                await Read(a, "ERROR", "INVALID_TOKEN");
            }

            foreach (var (peer, id) in new[] { (a, 1), (b, 2), (c, 3) })
            {
                await Send(peer, "AUTH", new { token = Token(id) });
                var result = await Read(peer, "AUTH_RESULT");
                if (result.GetProperty("userId").GetInt64() != id) throw new InvalidDataException();
            }

            await Send(a, "PRIVATE_MESSAGE", new { receiverId = 4, text = "offline" });
            var offline = await Read(a, "PRIVATE_MESSAGE");
            if (offline.GetProperty("messageId").GetInt64() != 123) throw new InvalidDataException();
            await Send(a, "PRIVATE_MESSAGE", new { receiverId = 2, text = "fail" });
            await Read(a, "ERROR", "SAVE_FAILED");
            await Send(a, "PRIVATE_MESSAGE", dm);
            foreach (var peer in new[] { a, b })
            {
                var msg = await Read(peer, "PRIVATE_MESSAGE");
                if (msg.GetProperty("senderId").GetInt64() != 1 ||
                    msg.GetProperty("receiverId").GetInt64() != 2 ||
                    msg.GetProperty("text").GetString() != dm.text) throw new InvalidDataException();
            }
            await Send(b, "PRIVATE_MESSAGE", new { receiverId = 1, text = "Chào A" });
            await Read(a, "PRIVATE_MESSAGE");
            await Read(b, "PRIVATE_MESSAGE");

            // C phải nhận tin chung đầu tiên. Nếu có tin riêng bị lộ, thứ tự này sẽ sai.
            await Send(a, "CHAT_SEND", new { roomId = "local-demo", text = "hello room" });
            foreach (var peer in new[] { c, a, b })
                await Read(peer, "CHAT_MESSAGE");
        }
        finally
        {
            stop.Cancel();
            listener.Stop();
            await Task.WhenAll(workers);
        }
        Console.WriteLine("PASS: JWT, private A <-> B, C isolated, offline receipt, failed save, public chat.");
    }
}
