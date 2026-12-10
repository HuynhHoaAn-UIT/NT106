using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using GlobalSuccess.Desktop.Services;
using GlobalSuccess.Desktop.Views.Authentication;
using GlobalSuccess.Desktop.Views.Home;

namespace GlobalSuccess.Desktop.Views.Messages;

public partial class MessageView : UserControl
{
    private sealed record DirectoryUser(long UserId, string? FullName);
    private sealed record Pending(string RequestId, long PeerId, string Text)
    {
        public TaskCompletionSource Reply { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Chat(long id) : INotifyPropertyChanged
    {
        public long Id { get; } = id;
        public string Name { get; private set; } = $"Tài khoản {id}";
        public string Summary => Unread == 0 ? $"ID {Id}" : $"ID {Id} · {Unread} tin mới";
        public int Unread { get; private set; }
        public string Draft = "";
        public readonly Queue<(bool Mine, string Text)> Lines = new();
        public event PropertyChangedEventHandler? PropertyChanged;

        public void Update(int unread, string? name = null)
        {
            Unread = unread;
            if (!string.IsNullOrWhiteSpace(name)) Name = name;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
        }
    }

    private readonly Dictionary<long, Chat> chats = new();
    private CancellationTokenSource? lifetime;
    private SocketClient? connection;
    private long myId;
    private Chat? selected;
    private Pending? pending;

    public MessageView()
    {
        InitializeComponent();
        Loaded += Connect;
        Unloaded += (_, _) => lifetime?.Cancel();
    }

    private void Home_Click(object sender, RoutedEventArgs e) =>
        MainWindow.Instance?.NavigateTo(new HomeView());

    private void Logout_Click(object sender, RoutedEventArgs e)
    {
        lifetime?.Cancel();
        ApiClient.ClearToken();
        MainWindow.Instance?.NavigateTo(new SignInView());
    }

    private void RefreshControls()
    {
        OpenChat.IsEnabled = connection != null;
        SendButton.IsEnabled = Composer.IsEnabled =
            connection != null && selected != null && pending == null;
        if (selected != null) ChatTitle.Text = $"{selected.Name} · ID {selected.Id}";
    }

    private async void Connect(object sender, RoutedEventArgs e)
    {
        if (lifetime != null) return;
        string? jwt = ApiClient.SavedToken;
        if (string.IsNullOrWhiteSpace(jwt))
        {
            ConnectionStatus.Text = "Bạn cần đăng nhập lại để nhắn tin.";
            return;
        }

        var name = ApiClient.CurrentFullName?.Trim();
        if (!string.IsNullOrEmpty(name))
        {
            AccountName.Text = name;
            Initials.Text = name[..1].ToUpperInvariant();
        }

        using var session = new CancellationTokenSource();
        lifetime = session;
        var stop = session.Token;
        try
        {
            while (!stop.IsCancellationRequested)
            {
                using var client = new SocketClient();
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
                    timeout.CancelAfter(TimeSpan.FromSeconds(6));
                    await client.ConnectAsync(timeout.Token);
                    string id = Guid.NewGuid().ToString("N");
                    await client.SendAsync("AUTH", id, new { token = jwt }, timeout.Token);
                    using var reply = await client.ReadAsync(timeout.Token);
                    var header = reply.RootElement.GetProperty("header");
                    var body = reply.RootElement.GetProperty("body");
                    if (header.GetProperty("type").GetString() != "AUTH_RESULT" ||
                        header.GetProperty("requestId").GetString() != id)
                    {
                        ConnectionStatus.Text = body.TryGetProperty("code", out var code) &&
                            code.GetString() == "AUTH_UNAVAILABLE"
                            ? "Server chưa cấu hình JwtSettings__SecretKey."
                            : "Xác thực thất bại. Kiểm tra khóa JWT của API và server, sau đó đăng nhập lại.";
                        return;
                    }

                    stop.ThrowIfCancellationRequested();
                    long confirmed = body.GetProperty("userId").GetInt64();
                    if (confirmed <= 0 || (myId != 0 && myId != confirmed))
                        throw new InvalidDataException();
                    myId = confirmed;
                    MyId.Text = $"ID của bạn: {myId}";
                    ConnectionStatus.Text = "Đã kết nối · Nhắn tin riêng";
                    connection = client;
                    RefreshControls();
                    _ = LoadUsersAsync(client, stop);
                    while (!stop.IsCancellationRequested)
                    {
                        using var packet = await client.ReadAsync(stop);
                        if (!Receive(packet.RootElement)) return;
                    }
                }
                catch (Exception ex) when (ex is IOException or SocketException or JsonException or
                    InvalidOperationException or OperationCanceledException or KeyNotFoundException or
                    InvalidDataException or FormatException)
                {
                    if (stop.IsCancellationRequested) return;
                    ConnectionStatus.Text = "Mất kết nối với Socket Server. Đang thử lại…";
                }
                finally
                {
                    connection = null;
                    if (pending != null)
                        Notice.Text = $"Chưa xác nhận được tin gửi tới ID {pending.PeerId}.";
                    pending?.Reply.TrySetResult();
                    pending = null;
                    RefreshControls();
                }

                await Task.Delay(2000, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            lifetime = null;
        }
    }

    private Chat GetChat(long id)
    {
        if (chats.TryGetValue(id, out var chat)) return chat;
        chat = new Chat(id);
        chats.Add(id, chat);
        Contacts.Items.Add(chat);
        return chat;
    }

    private async Task LoadUsersAsync(SocketClient client, CancellationToken stop)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var users = await ApiClient.Http.GetFromJsonAsync<DirectoryUser[]>("api/user/list", timeout.Token);
            if (stop.IsCancellationRequested || connection != client) return;
            foreach (var user in users ?? Array.Empty<DirectoryUser>())
            {
                if (user == null || user.UserId <= 0 || user.UserId == myId) continue;
                var chat = GetChat(user.UserId);
                chat.Update(chat.Unread, user.FullName);
            }
            DirectoryHint.Text = "Chọn tên bên dưới hoặc nhập ID người nhận.";
            RefreshControls();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
            JsonException or NotSupportedException or IOException)
        {
            if (!stop.IsCancellationRequested && connection == client)
                DirectoryHint.Text = "Chưa tải được danh sách. Nhập ID hiển thị ở cửa sổ người nhận.";
        }
    }

    private void Recipient_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !OpenChat.IsEnabled) return;
        e.Handled = true;
        Open_Click(sender, e);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (!long.TryParse(RecipientId.Text.Trim(), out long id) || id <= 0 || id == myId)
        {
            Notice.Text = "Nhập ID hợp lệ của một tài khoản khác.";
            return;
        }
        Notice.Text = "";
        Contacts.SelectedItem = GetChat(id);
        Contacts.ScrollIntoView(Contacts.SelectedItem);
        RecipientId.Text = id.ToString();
        Composer.Focus();
    }

    private void SelectChat(object sender, SelectionChangedEventArgs e)
    {
        if (Contacts.SelectedItem is not Chat chat) return;
        if (selected != null) selected.Draft = Composer.Text;
        selected = chat;
        chat.Update(0);
        RecipientId.Text = chat.Id.ToString();
        Composer.Text = chat.Draft;
        Notice.Text = "";
        Messages.Children.Clear();
        foreach (var line in chat.Lines) Draw(line.Mine, line.Text);
        History.ScrollToEnd();
        RefreshControls();
    }

    private void Composer_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !SendButton.IsEnabled) return;
        e.Handled = true;
        Send_Click(sender, e);
    }

    private async void Send_Click(object sender, RoutedEventArgs e)
    {
        if (connection is not { } client || selected == null || pending != null || lifetime == null)
            return;
        if (!long.TryParse(RecipientId.Text.Trim(), out long target) || target != selected.Id)
        {
            Notice.Text = "ID đã thay đổi. Chọn Mở chat để xác nhận người nhận trước khi gửi.";
            return;
        }
        string text = Composer.Text.Trim();
        if (text.Length == 0) return;
        var request = new Pending(Guid.NewGuid().ToString("N"), selected.Id, text);
        pending = request;
        Notice.Text = "";
        RefreshControls();
        try
        {
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            deadline.CancelAfter(TimeSpan.FromSeconds(10));
            await client.SendAsync("PRIVATE_MESSAGE", request.RequestId,
                new { receiverId = request.PeerId, text }, deadline.Token);
            await request.Reply.Task.WaitAsync(deadline.Token);
        }
        catch (Exception ex) when (ex is IOException or SocketException or
            OperationCanceledException or InvalidOperationException)
        {
            // Không tự gửi lại khi chưa rõ server đã tiếp nhận tin hay chưa.
            if (connection == client && pending == request) client.Dispose();
        }
    }

    private bool Receive(JsonElement packet)
    {
        var header = packet.GetProperty("header");
        string? type = header.GetProperty("type").GetString();
        string? requestId = header.GetProperty("requestId").GetString();
        var body = packet.GetProperty("body");
        if (type == "ERROR")
        {
            if (pending is not { } failed || failed.RequestId != requestId) return true;
            failed.Reply.TrySetResult();
            pending = null;
            RefreshControls();
            string? code = body.TryGetProperty("code", out var value) ? value.GetString() : null;
            if (code == "AUTH_REQUIRED")
            {
                ConnectionStatus.Text = "Phiên hết hạn. Hãy đăng nhập lại.";
                return false;
            }
            Notice.Text = code == "USER_OFFLINE"
                ? $"ID {failed.PeerId} chưa online. Hãy nhờ người nhận mở mục Tin nhắn."
                : $"Không thể gửi tới ID {failed.PeerId}. Kiểm tra người nhận.";
            Composer.Focus();
            return true;
        }
        if (type != "PRIVATE_MESSAGE") return true;
        long from = body.GetProperty("senderId").GetInt64();
        long to = body.GetProperty("receiverId").GetInt64();
        string? text = body.GetProperty("text").GetString();
        bool mine = from == myId;
        if ((!mine && to != myId) || from == to || from <= 0 || to <= 0 || string.IsNullOrWhiteSpace(text))
            return true;

        var chat = GetChat(mine ? to : from);
        if (mine && pending is { } sent && sent.RequestId == requestId && sent.PeerId == to)
        {
            sent.Reply.TrySetResult();
            pending = null;
            chat.Draft = "";
            if (selected == chat && Composer.Text.Trim() == sent.Text) Composer.Clear();
            RefreshControls();
            if (selected == chat) Composer.Focus();
        }
        chat.Lines.Enqueue((mine, text));
        if (chat.Lines.Count > 200) chat.Lines.Dequeue();
        if (selected == null && string.IsNullOrWhiteSpace(RecipientId.Text)) Contacts.SelectedItem = chat;
        else if (selected == chat)
        {
            Draw(mine, text);
            History.ScrollToEnd();
        }
        else if (!mine) chat.Update(chat.Unread + 1);
        return true;
    }

    private void Draw(bool mine, string text)
    {
        if (Messages.Children.Count >= 200) Messages.Children.RemoveAt(0);
        Messages.Children.Add(new Border
        {
            Background = (Brush)FindResource(mine ? "ChatBubbleMine" : "ChatBubbleOther"),
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MaxWidth = 360, Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 7), CornerRadius = new CornerRadius(10),
            Child = new TextBlock { Text = text, Style = (Style)FindResource("ChatMessageTextStyle") }
        });
    }
}
