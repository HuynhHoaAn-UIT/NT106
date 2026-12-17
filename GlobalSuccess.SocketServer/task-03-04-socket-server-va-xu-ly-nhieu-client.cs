using System.Security.Cryptography.X509Certificates;
// Chạy từ thư mục gốc: dotnet run --project GlobalSuccess.SocketServer
// Khi mở MessageView, WPF gọi await client.ConnectAsync("127.0.0.1", 8085).
// Mở hai phiên WPF trên cùng máy và kiểm tra server ghi Accepted cho cả hai.

using System.Net;
using System.Net.Sockets;

if (args.Contains("--self-test"))
{
    await PrivateChatTest.RunAsync();
    return;
}

var certDir = Environment.GetEnvironmentVariable("NT106_TLS_DIR");
using var certificate = certDir == null ? null : X509Certificate2.CreateFromPemFile(
    Path.Combine(certDir, "fullchain.pem"), Path.Combine(certDir, "privkey.pem"));
var intermediates = new X509Certificate2Collection();
if (certDir != null) intermediates.ImportFromPemFile(Path.Combine(certDir, "chain.pem"));
var tls = certificate == null ? null : System.Net.Security.SslStreamCertificateContext.Create(
    certificate, intermediates, offline: true);
using var shutdown = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    shutdown.Cancel();
};

var listener = tls == null ? new TcpListener(IPAddress.Loopback, 8085) : new TcpListener(IPAddress.Any, 8443);
var router = new ChatRouter(PrivateChat.FromEnvironment(), tls);
var clientTasks = new List<Task>();

try
{
    listener.Start();
    Console.WriteLine($"Listening on {listener.LocalEndpoint}");

    while (!shutdown.IsCancellationRequested)
    {
        clientTasks.RemoveAll(task => task.IsCompletedSuccessfully);
        if (clientTasks.Count >= SocketLimits.MaxClients)
        {
            Task completedClient = await Task.WhenAny(clientTasks).WaitAsync(shutdown.Token);
            await completedClient;
            continue;
        }

        TcpClient client = await listener.AcceptTcpClientAsync(shutdown.Token);
        clientTasks.Add(router.HandleClientAsync(client, shutdown.Token));
    }
}
catch (OperationCanceledException) when (shutdown.IsCancellationRequested)
{
    // Ctrl+C yêu cầu dừng server.
}
finally
{
    listener.Stop();
    shutdown.Cancel();
    await Task.WhenAll(clientTasks);
}
