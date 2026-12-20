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
    private sealed record DirectoryUser(long UserId, string? FullName, long LastMessageId);
    private sealed record Line(long MessageId, long SenderId, long ReceiverId, string Text);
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
        public readonly SortedDictionary<long, Line> Lines = new();
        public string? RetryId;
        public string? RetryText;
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
    private int historyVersion;
    private bool loading;
    private long? before;

    public MessageView()
    {
        InitializeComponent();
        RecipientId.TextChanged += (_, _) => FilterDirectory();
        Loaded += Connect;
        History.ScrollChanged += (_, e) =>
        {
            if (e.VerticalChange < 0 && History.VerticalOffset <= 1 && before.HasValue &&
                selected != null && !loading) _ = LoadHistoryAsync(selected, before);
        };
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

    private void OpenChatProfile(object sender, RoutedEventArgs e)
    {
        if (selected == null || pending != null) return;
        if ((!string.IsNullOrWhiteSpace(Composer.Text) || chats.Values.Any(c => c != selected && c.Draft.Length > 0))
            && MessageBox.Show("Rời tin nhắn sẽ mất bản nháp. Mở hồ sơ?", "Xem hồ sơ",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        MainWindow.Instance?.NavigateTo(new Account.AccountView(selected.Id));
    }

    private void RefreshControls()
    {
        ChatProfile.IsEnabled = selected != null && pending == null;
        OpenChat.IsEnabled = connection != null && directoryReady && Matches.Items.Count == 1;
        SendButton.IsEnabled = Composer.IsEnabled =
            connection != null && selected != null && pending == null &&
            active.Contains(selected.Id) && string.IsNullOrWhiteSpace(RecipientId.Text);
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

        using var session = new CancellationTokenSource();
        lifetime = session;
        var stop = session.Token;
        try
        {
            _ = WatchDirectoryAsync(stop);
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
                    if (selected != null) _ = LoadHistoryAsync(selected);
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

    private HashSet<long> active = new();
    private bool directoryReady;
    private bool firstList = true;

    // Mỗi máy có thể chạy Socket Server riêng. Danh bạ lấy từ API dùng chung dữ liệu.
    private async Task WatchDirectoryAsync(CancellationToken stop)
    {
        try
        {
            while (!stop.IsCancellationRequested)
            {
                await LoadUsersAsync(stop);
                await Task.Delay(directoryReady ? 2000 : 5000, stop);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
    }

    private async Task LoadUsersAsync(CancellationToken stop)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stop);
            timeout.CancelAfter(TimeSpan.FromSeconds(5));
            var users = await ApiClient.Http.GetFromJsonAsync<DirectoryUser[]>("api/user/list", timeout.Token);
            if (stop.IsCancellationRequested) return;
            if (users == null) throw new JsonException();
            var next = new HashSet<long>();
            Chat? recent = null;
            foreach (var user in users)
            {
                if (user == null || user.UserId <= 0 || user.UserId == myId || !next.Add(user.UserId)) continue;
                var chat = GetChat(user.UserId);
                if (!active.Contains(chat.Id) && !Contacts.Items.Contains(chat)) Contacts.Items.Add(chat);
                if (chat.Name != user.FullName) chat.Update(chat.Unread, user.FullName);
                if (user.LastMessageId > 0) recent ??= chat;
            }
            active = next;
            directoryReady = true;
            foreach (var item in Contacts.Items.Cast<Chat>().Where(c => !active.Contains(c.Id)).ToArray())
                Contacts.Items.Remove(item);
            if (firstList && recent != null && selected == null && string.IsNullOrWhiteSpace(RecipientId.Text))
            {
                Contacts.SelectedItem = recent;
                Contacts.ScrollIntoView(recent);
            }
            firstList = false;
            FilterDirectory();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
            JsonException or NotSupportedException or IOException)
        {
            if (stop.IsCancellationRequested) return;
            directoryReady = false;
            FilterDirectory();
        }
    }

    private void FilterDirectory()
    {
        string query = RecipientId.Text.Trim();
        bool searching = query.Length > 0;
        bool numeric = long.TryParse(query, out long id);
        var results = !searching ? Array.Empty<Chat>() : active.Select(key => chats[key])
            .Where(c => numeric ? c.Id == id : c.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .OrderBy(c => c.Name).ThenBy(c => c.Id).ToArray();
        if (!Matches.Items.Cast<Chat>().SequenceEqual(results)) Matches.ItemsSource = results;
        Contacts.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        Matches.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        Matches.IsEnabled = directoryReady;
        ListTitle.Text = searching ? "Kết quả tìm kiếm" : "Danh sách trò chuyện";
        DirectoryHint.Text = !directoryReady ? "Chưa tải được danh sách. Đang thử lại…"
            : !searching ? "Nhập tên hoặc ID để tìm người nhận."
            : results.Length == 0 ? "Không tìm thấy người nhận đang hoạt động."
            : results.Length == 1 ? "Chọn kết quả hoặc nhấn Enter."
            : "Chọn đúng người theo ID bên dưới.";
        RefreshControls();
    }

    private void ChooseMatch(object sender, SelectionChangedEventArgs e)
    {
        if (Matches.SelectedItem is Chat chat && directoryReady) OpenRecipient(chat);
    }

    private void OpenRecipient(Chat chat)
    {
        if (!active.Contains(chat.Id)) return;
        RecipientId.Clear();
        Notice.Text = "";
        if (Contacts.SelectedItem == chat) _ = LoadHistoryAsync(chat);
        else Contacts.SelectedItem = chat;
        Contacts.ScrollIntoView(chat);
        Composer.Focus();
    }

    private void Recipient_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || !OpenChat.IsEnabled) return;
        e.Handled = true;
        Open_Click(sender, e);
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if (directoryReady && Matches.Items.Count == 1 && Matches.Items[0] is Chat chat)
            OpenRecipient(chat);
    }

    private void SelectChat(object sender, SelectionChangedEventArgs e)
    {
        if (Contacts.SelectedItem is not Chat chat) return;
        if (selected != null) selected.Draft = Composer.Text;
        selected = chat;
        chat.Update(0);
        RecipientId.Clear();
        Composer.Text = chat.Draft;
        Notice.Text = "";
        Render(chat);
        RefreshControls();
        _ = LoadHistoryAsync(chat);
    }

    private void Render(Chat chat)
    {
        Messages.Children.Clear();
        foreach (var line in chat.Lines.Values) Draw(line.SenderId == myId, line.Text);
        History.ScrollToEnd();
    }

    private const string HistoryError = "Chưa tải được lịch sử. Tìm và mở lại người nhận để thử lại.";

    private async Task LoadHistoryAsync(Chat chat, long? cursor = null)
    {
        if (lifetime == null) return;
        if (Notice.Text == HistoryError) Notice.Text = "";
        int version = ++historyVersion;
        loading = true;
        if (cursor == null) before = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var url = $"api/messages/{chat.Id}" + (cursor.HasValue ? $"?before={cursor}" : "");
            var page = await ApiClient.Http.GetFromJsonAsync<Line[]>(url, timeout.Token);
            if (version != historyVersion || selected != chat || timeout.IsCancellationRequested || page == null) return;

            // Cùng một message_id có thể đến từ cả API lẫn Socket.
            double oldHeight = History.ExtentHeight;
            double offset = History.VerticalOffset;
            before = page.Length == 50 ? page[0].MessageId : null;
            if (cursor == null)
            {
                // Giữ tin mới nhận trong lúc tải, bỏ trang cũ để con trỏ khớp với đầu danh sách.
                if (before is long first)
                    foreach (var id in chat.Lines.Keys.TakeWhile(id => id < first).ToArray())
                        chat.Lines.Remove(id);
                foreach (var line in page) chat.Lines[line.MessageId] = line;
                Render(chat);
            }
            else
            {
                foreach (var line in page.Reverse())
                    if (chat.Lines.TryAdd(line.MessageId, line))
                        Draw(line.SenderId == myId, line.Text, prepend: true);
                History.UpdateLayout();
                History.ScrollToVerticalOffset(offset + History.ExtentHeight - oldHeight);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or
            JsonException or NotSupportedException or IOException)
        {
            if (version == historyVersion && lifetime?.IsCancellationRequested == false)
                Notice.Text = HistoryError;
        }
        finally
        {
            if (version == historyVersion) loading = false;
        }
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
        if (!string.IsNullOrWhiteSpace(RecipientId.Text) || !active.Contains(selected.Id))
        {
            Notice.Text = "Chọn người nhận đang hoạt động trước khi gửi.";
            return;
        }
        string text = Composer.Text.Trim();
        if (text.Length == 0) return;
        // Nếu mất phản hồi, gửi lại cùng nội dung với mã cũ để tránh lưu hai lần.
        if (selected.RetryText != text || selected.RetryId == null)
        {
            selected.RetryId = Guid.NewGuid().ToString("N");
            selected.RetryText = text;
        }
        var request = new Pending(selected.RetryId, selected.Id, text);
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
            Notice.Text = code == "SAVE_FAILED"
                ? "Chưa xác nhận lưu tin nhắn. Hãy thử gửi lại."
                : $"Không thể gửi tới ID {failed.PeerId}. Kiểm tra người nhận.";
            Composer.Focus();
            return true;
        }
        if (type != "PRIVATE_MESSAGE") return true;
        long messageId = body.GetProperty("messageId").GetInt64();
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
            chat.RetryId = chat.RetryText = null;
            if (selected == chat && Composer.Text.Trim() == sent.Text) Composer.Clear();
            RefreshControls();
            if (selected == chat) Composer.Focus();
        }
        if (!chat.Lines.TryAdd(messageId, new Line(messageId, from, to, text))) return true;
        if (selected == null && string.IsNullOrWhiteSpace(RecipientId.Text)) Contacts.SelectedItem = chat;
        else if (selected == chat)
        {
            if (messageId == chat.Lines.Keys.Last()) Draw(mine, text);
            else Render(chat);
            History.ScrollToEnd();
        }
        else if (!mine) chat.Update(chat.Unread + 1);
        return true;
    }

    private void Draw(bool mine, string text, bool prepend = false)
    {
        Messages.Children.Insert(prepend ? 0 : Messages.Children.Count, new Border
        {
            Background = (Brush)FindResource(mine ? "ChatBubbleMine" : "ChatBubbleOther"),
            HorizontalAlignment = mine ? HorizontalAlignment.Right : HorizontalAlignment.Left,
            MaxWidth = 360, Padding = new Thickness(12, 9, 12, 9),
            Margin = new Thickness(0, 0, 0, 7), CornerRadius = new CornerRadius(10),
            Child = new TextBlock { Text = text, Style = (Style)FindResource("ChatMessageTextStyle") }
        });
    }
}
