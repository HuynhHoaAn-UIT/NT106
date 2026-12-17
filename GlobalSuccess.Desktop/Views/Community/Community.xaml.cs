using System.Collections.ObjectModel;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Community;

internal sealed record CommunityProfile(string FullName)
{
    public string Initials => Abbreviate(FullName);

    public static string Abbreviate(string name) => string.Concat(name
        .Split(' ', StringSplitOptions.RemoveEmptyEntries).TakeLast(2)
        .Select(word => System.Globalization.StringInfo.GetNextTextElement(word).ToUpperInvariant()));
}

public partial class CommunityView : UserControl
{
    private sealed record Post(long PostId, string Author, string Content, DateTime CreatedUtc)
    {
        public string Initials => CommunityProfile.Abbreviate(Author);
        public string DisplayTime => CreatedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    }

    private readonly ObservableCollection<Post> posts = new();
    private bool loading;

    public CommunityView()
    {
        InitializeComponent();
        DataContext = new CommunityProfile(ApiClient.CurrentFullName ?? "Bạn");
        Feed.ItemsSource = posts;
        Loaded += async (_, _) => await LoadAsync(false);
    }

    private void Compose_Click(object sender, RoutedEventArgs e) =>
        MainWindow.Instance?.NavigateTo(new CreatePostView());

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync(false);
    private async void More_Click(object sender, RoutedEventArgs e) => await LoadAsync(true);

    private async Task LoadAsync(bool older)
    {
        if (loading) return;
        loading = true;
        FeedStatus.Text = "Đang tải bài viết…";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var url = "api/community/posts";
            if (older && posts.Count > 0) url += $"?before={posts[^1].PostId}";
            var page = await ApiClient.Http.GetFromJsonAsync<Post[]>(url, timeout.Token);
            if (!IsLoaded || page == null) return;
            if (!older) posts.Clear();
            foreach (var post in page) posts.Add(post);
            More.Visibility = page.Length == 20 ? Visibility.Visible : Visibility.Collapsed;
            FeedStatus.Text = posts.Count == 0 ? "Chưa có bài viết. Hãy chia sẻ bài đầu tiên!" : "";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            FeedStatus.Text = "Không tải được bài viết. Nhấn Làm mới để thử lại.";
        }
        finally { loading = false; }
    }
}
