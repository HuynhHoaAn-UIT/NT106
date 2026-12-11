using System.Buffers.Binary;
using System.IO;
using System.Net.Sockets;
using System.Text.Json;

namespace GlobalSuccess.Desktop.Services;

internal sealed class SocketClient : IDisposable
{
    private const int MaxFrameBytes = 1024 * 1024;
    private readonly TcpClient socket = new();

    //Task 30.3 Giữ kết nối Socket hiện tại để có thể đóng từ bất kỳ màn hình nào
    private static SocketClient? _current;

    public async Task ConnectAsync(CancellationToken cancellationToken)
    {
        await socket.ConnectAsync("127.0.0.1", 8085, cancellationToken);
        _current = this;
    }

    //Task 30.3 Đóng kết nối Socket đang mở (gọi khi xóa tài khoản hoặc đăng xuất)
    public static void CloseCurrent()
    {
        _current?.Dispose();
        _current = null;
    }

    public async Task SendAsync(string type, string requestId, object body, CancellationToken cancellationToken)
    {
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            header = new { version = 1, type, requestId },
            body
        });
        byte[] frame = new byte[sizeof(int) + json.Length];
        BinaryPrimitives.WriteInt32BigEndian(frame, json.Length);
        json.CopyTo(frame, sizeof(int));
        await socket.GetStream().WriteAsync(frame, cancellationToken);
    }

    public async Task<JsonDocument> ReadAsync(CancellationToken cancellationToken)
    {
        NetworkStream stream = socket.GetStream();
        byte[] length = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(length, cancellationToken);
        int size = BinaryPrimitives.ReadInt32BigEndian(length);
        if (size is <= 0 or > MaxFrameBytes)
            throw new InvalidDataException("Gói tin chat không hợp lệ.");

        byte[] json = new byte[size];
        await stream.ReadExactlyAsync(json, cancellationToken);
        return JsonDocument.Parse(json);
    }

    public void Dispose()
    {
        _current = null;
        socket.Dispose();
    }
}
