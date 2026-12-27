using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Account;

public partial class NotificationBell : UserControl
{
    private sealed record UnreadCount(long Count);
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(3) };
    private bool loading;

    public NotificationBell()
    {
        InitializeComponent();
        timer.Tick += async (_, _) => await RefreshAsync();
    }

    private async void ControlLoaded(object sender, RoutedEventArgs e)
    {
        timer.Start();
        await RefreshAsync();
    }

    private void ControlUnloaded(object sender, RoutedEventArgs e)
    {
        timer.Stop();
        UnreadBadge.Visibility = Visibility.Collapsed;
    }

    public async Task RefreshAsync()
    {
        if (loading || !IsLoaded) return;
        var token = ApiClient.SavedToken;
        if (string.IsNullOrWhiteSpace(token))
        {
            UnreadBadge.Visibility = Visibility.Collapsed;
            return;
        }
        loading = true;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var result = await ApiClient.Http.GetFromJsonAsync<UnreadCount>(
                "api/notifications/unread-count", timeout.Token);
            if (!IsLoaded || token != ApiClient.SavedToken || result == null) return;
            CountText.Text = result.Count > 99 ? "99+" : result.Count.ToString();
            UnreadBadge.Visibility = result.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception)
        {
            // Keep the last known count; the next polling cycle will retry.
        }
        finally { loading = false; }
    }

    private void OpenNotifications(object sender, RoutedEventArgs e)
    {
        if (ApiClient.SavedToken != null &&
            MainWindow.Instance != null &&
            Window.GetWindow(this) is MainWindow)
        {
            if (FindNotificationPage() is { } page)
                _ = page.RefreshAsync();
            else
                MainWindow.Instance.NavigateTo(new NotificationView());
        }
        e.Handled = true;
    }

    private NotificationView? FindNotificationPage()
    {
        DependencyObject? node = this;
        while (node != null)
        {
            if (node is NotificationView page) return page;
            node = System.Windows.Media.VisualTreeHelper.GetParent(node);
        }
        return null;
    }
}
