using System.IO;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using GlobalSuccess.Desktop.Services;
using GlobalSuccess.Desktop.Views.Home;

namespace GlobalSuccess.Desktop.Views.Messages;

public partial class MessageView : UserControl
{
    private const string RoomId = "local-demo";
    private readonly Button sendButton;
    private readonly TextBox composer;
    private readonly ScrollViewer history;
    private readonly StackPanel messages;
    private readonly HashSet<string> pending = new();
    private CancellationTokenSource? session;
    private SocketClient? connection;

    public MessageView()
    {
        InitializeComponent();
        var controls = HomeView.Descendants(this).ToArray();
        sendButton = controls.OfType<Button>().Single(button => Equals(button.Content, "Gửi"));
        var composerGrid = (Grid)sendButton.Parent;
        composer = HomeView.Descendants(composerGrid).OfType<TextBox>().Single();
        var chatGrid = (Grid)((Border)composerGrid.Parent).Parent;
        history = chatGrid.Children.OfType<ScrollViewer>().Single();
        messages = (StackPanel)history.Content;
        messages.Children.Clear();
        composer.Clear();
        composer.MaxLength = 4096;
        sendButton.IsEnabled = false;
        sendButton.Click += Send_Click;
        Loaded += Connect;
        Unloaded += (_, _) => session?.Cancel();

        foreach (var button in controls.OfType<Button>().Where(button =>
            button.Content is StackPanel panel &&
            panel.Children.OfType<TextBlock>().Any(label => label.Text == "Trang chủ")))
        {
            button.Click += (_, _) => MainWindow.Instance?.NavigateTo(new HomeView());
        }
    }

    private async void Connect(object sender, RoutedEventArgs args)
    {
        session?.Cancel();
        using var lifetime = new CancellationTokenSource();
        session = lifetime;
        CancellationToken token = lifetime.Token;

        try
        {
            while (!token.IsCancellationRequested)
            {
                using var client = new SocketClient();
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                    timeout.CancelAfter(TimeSpan.FromSeconds(5));
                    await client.ConnectAsync(timeout.Token);
                    string joinId = Guid.NewGuid().ToString("N");
                    await client.SendAsync("CHAT_JOIN", joinId, new { roomId = RoomId }, timeout.Token);
                    using var reply = await client.ReadAsync(timeout.Token);
                    JsonElement header = reply.RootElement.GetProperty("header");
                    if (header.GetProperty("type").GetString() != "CHAT_JOIN_RESULT" ||
                        header.GetProperty("requestId").GetString() != joinId)
                        throw new InvalidDataException("Không vào được phòng chat.");

                    connection = client;
                    sendButton.IsEnabled = true;
                    sendButton.ToolTip = null;
                    while (!token.IsCancellationRequested)
                    {
                        using var packet = await client.ReadAsync(token);
                        Receive(packet.RootElement);
                    }
                }
                catch (Exception error) when (!token.IsCancellationRequested &&
                    error is IOException or SocketException or JsonException or
                    ObjectDisposedException or OperationCanceledException)
                {
                    sendButton.ToolTip = "Đang kết nối lại Socket Server.";
                }
                finally
                {
                    if (ReferenceEquals(session, lifetime))
                    {
                        connection = null;
                        pending.Clear();
                        sendButton.IsEnabled = false;
                    }
                }

                await Task.Delay(TimeSpan.FromSeconds(2), token);
            }
        }
        catch (Exception error) when (token.IsCancellationRequested &&
            error is OperationCanceledException or IOException or SocketException or ObjectDisposedException)
        {
            // Màn hình đã đóng.
        }
        finally
        {
            if (ReferenceEquals(session, lifetime))
                session = null;
        }
    }

    private async void Send_Click(object sender, RoutedEventArgs args)
    {
        if (connection is not { } client || session is not { } lifetime)
            return;

        string text = composer.Text.Trim();
        if (text.Length == 0)
            return;

        string requestId = Guid.NewGuid().ToString("N");
        pending.Add(requestId);
        sendButton.IsEnabled = false;
        try
        {
            await client.SendAsync("CHAT_SEND", requestId, new { roomId = RoomId, text }, lifetime.Token);
            if (composer.Text.Trim() == text)
                composer.Clear();
        }
        catch (Exception error) when (error is IOException or SocketException or
            ObjectDisposedException or OperationCanceledException or InvalidOperationException)
        {
            pending.Remove(requestId);
            client.Dispose();
            if (!lifetime.IsCancellationRequested)
                MessageBox.Show("Chưa gửi được tin nhắn. Hãy thử lại sau khi kết nối.");
        }
        finally
        {
            sendButton.IsEnabled = ReferenceEquals(connection, client);
        }
    }

    private void Receive(JsonElement packet)
    {
        JsonElement header = packet.GetProperty("header");
        string? type = header.GetProperty("type").GetString();
        string? requestId = header.GetProperty("requestId").GetString();
        JsonElement body = packet.GetProperty("body");
        bool own = requestId != null && pending.Remove(requestId);
        if (type == "ERROR" && own)
        {
            MessageBox.Show(body.GetProperty("message").GetString() ?? "Chưa gửi được tin nhắn.");
            return;
        }

        if (type != "CHAT_MESSAGE" || body.GetProperty("roomId").GetString() != RoomId)
            return;

        var text = new TextBlock
        {
            Text = body.GetProperty("text").GetString(),
            Style = (Style)FindResource("ChatMessageTextStyle"),
            TextWrapping = TextWrapping.Wrap
        };
        messages.Children.Add(new Border
        {
            Background = new SolidColorBrush(own ? Color.FromRgb(238, 237, 250) : Color.FromRgb(241, 245, 249)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 9, 12, 9),
            HorizontalAlignment = own ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MaxWidth = 360,
            Margin = new Thickness(0, 0, 0, 7),
            Child = text
        });
        history.ScrollToEnd();
    }
}
