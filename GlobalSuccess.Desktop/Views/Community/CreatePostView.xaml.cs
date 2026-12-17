using System.Net.Http;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Community;

public partial class CreatePostView : UserControl
{
    private Guid requestId = Guid.NewGuid();

    public CreatePostView()
    {
        InitializeComponent();
        DataContext = new CommunityProfile(ApiClient.CurrentFullName ?? "Bạn");
        PostContentTextBox.TextChanged += (_, _) => requestId = Guid.NewGuid();
        Loaded += (_, _) => PostContentTextBox.Focus();
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        if (Publish.IsEnabled) MainWindow.Instance?.NavigateTo(new CommunityView());
    }

    private async void Publish_Click(object sender, RoutedEventArgs e)
    {
        var content = PostContentTextBox.Text.Trim();
        if (content.Length == 0)
        {
            Status.Text = "Hãy nhập nội dung trước khi đăng.";
            PostContentTextBox.Focus();
            return;
        }
        if (!Publish.IsEnabled) return;
        Publish.IsEnabled = false;
        PostContentTextBox.IsReadOnly = true;
        Status.Text = "Đang đăng bài…";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var result = await ApiClient.Http.PostAsJsonAsync("api/community/posts",
                new { content, requestId }, timeout.Token);
            result.EnsureSuccessStatusCode();
            if (IsLoaded) MainWindow.Instance?.NavigateTo(new CommunityView());
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            Status.Text = "Chưa xác nhận đăng bài. Hãy thử lại.";
        }
        finally
        {
            Publish.IsEnabled = true;
            PostContentTextBox.IsReadOnly = false;
        }
    }
}
