using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Account;

public partial class NotificationView : UserControl
{
    public sealed record Notice(long NotificationId, long ActorId, string ActorName, string Type,
        long? ReferenceId, DateTime? CreatedAtUtc, bool IsRead)
    {
        public bool CanMarkRead => !IsRead;
        public string TimeText => CreatedAtUtc?.ToLocalTime().ToString("dd/MM/yyyy HH:mm") ?? "";
        public string Summary => ActorName + (Type switch
        {
            "new_post" => " đã đăng bài viết mới.",
            "message" => " đã gửi tin nhắn cho bạn.",
            "follow" => " đã theo dõi bạn.",
            "comment" => " đã bình luận bài viết của bạn.",
            "reaction" => " đã thích bài viết của bạn.",
            _ => " có tương tác mới."
        });
    }

    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private readonly SemaphoreSlim gate = new(1, 1);
    private List<Notice> notices = new();
    private bool hasMore;
    private int pageCount = 1;

    public NotificationView()
    {
        InitializeComponent();
        timer.Tick += async (_, _) => await RefreshAsync();
        Loaded += async (_, _) => { timer.Start(); await RefreshAsync(); };
        Unloaded += (_, _) => timer.Stop();
    }

    private async Task<Notice[]> FetchPageAsync(long? before, bool unread, CancellationToken ct)
    {
        var path = $"api/notifications?unreadOnly={unread.ToString().ToLowerInvariant()}";
        if (before.HasValue) path += $"&before={before.Value}";
        return await ApiClient.Http.GetFromJsonAsync<Notice[]>(path, ct) ?? Array.Empty<Notice>();
    }

    public async Task RefreshAsync()
    {
        if (!IsLoaded || !await gate.WaitAsync(0)) return;
        try { await LoadCoreAsync(); }
        finally { gate.Release(); }
    }

    private async Task LoadCoreAsync()
    {
        var token = ApiClient.SavedToken;
        if (!IsLoaded || token == null) return;
        var unread = UnreadOnly.IsChecked == true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            var rows = new List<Notice>();
            long? before = null;
            Notice[] page = Array.Empty<Notice>();
            for (var i = 0; i < pageCount; i++)
            {
                page = await FetchPageAsync(before, unread, timeout.Token);
                rows.AddRange(page);
                if (page.Length < 50) break;
                before = page[^1].NotificationId;
            }
            if (!IsLoaded || token != ApiClient.SavedToken || unread != (UnreadOnly.IsChecked == true)) return;
            hasMore = page.Length == 50;
            OlderButton.Visibility = hasMore ? Visibility.Visible : Visibility.Collapsed;
            if (!rows.SequenceEqual(notices))
            {
                notices = rows;
                NotificationList.ItemsSource = notices;
            }
            StatusText.Text = notices.Count == 0
                ? (unread ? "Không có thông báo chưa đọc." : "Bạn chưa có thông báo.")
                : "";
        }
        catch (Exception)
        {
            if (IsLoaded && token == ApiClient.SavedToken)
                StatusText.Text = "Không tải được thông báo. Hãy kiểm tra API và thử lại.";
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void Filter_Click(object sender, RoutedEventArgs e)
    {
        pageCount = 1;
        await gate.WaitAsync();
        try { await LoadCoreAsync(); }
        finally { gate.Release(); }
    }

    private async void Older_Click(object sender, RoutedEventArgs e)
    {
        if (!hasMore) return;
        OlderButton.IsEnabled = false;
        await gate.WaitAsync();
        try { pageCount++; await LoadCoreAsync(); }
        finally { gate.Release(); OlderButton.IsEnabled = true; }
    }

    private async Task MarkAsync(string path, Button button)
    {
        var token = ApiClient.SavedToken;
        button.IsEnabled = false;
        await gate.WaitAsync();
        try
        {
            if (!IsLoaded || token == null || token != ApiClient.SavedToken) return;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            using var response = await ApiClient.Http.PutAsync(path, null, timeout.Token);
            response.EnsureSuccessStatusCode();
            await LoadCoreAsync();
            await Bell.RefreshAsync();
        }
        catch (Exception)
        {
            if (IsLoaded && token == ApiClient.SavedToken)
                MessageBox.Show("Chưa đánh dấu được thông báo. Vui lòng thử lại.");
        }
        finally
        {
            gate.Release();
            button.IsEnabled = button.DataContext is not Notice item ||
                notices.Any(n => n.NotificationId == item.NotificationId && n.CanMarkRead);
        }
    }

    private async void MarkRead_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Notice notice } button)
            await MarkAsync($"api/notifications/{notice.NotificationId}/read", button);
    }

    private async void ReadAll_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button button)
            await MarkAsync("api/notifications/read-all", button);
    }

    private void OpenActor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Notice notice } && notice.ActorId > 0)
            MainWindow.Instance?.NavigateTo(new AccountView(notice.ActorId));
    }
}
