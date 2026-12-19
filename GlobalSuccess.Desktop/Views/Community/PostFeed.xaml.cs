using System.Collections.ObjectModel;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using GlobalSuccess.Desktop.Services;
using GlobalSuccess.Desktop.Views.Account;

namespace GlobalSuccess.Desktop.Views.Community;

public partial class PostFeed : UserControl
{
    public bool Mine { get; set; }
    public long? AuthorId { get; set; }

    private sealed record Post(long PostId, long AuthorId, string Author, string? AvatarUrl, string Content, DateTime CreatedUtc)
    {
        public System.Windows.Media.Imaging.BitmapImage? Photo => ProfileButton.Avatar(AvatarUrl);
        public string Initials => CommunityProfile.Abbreviate(Author);
        public string DisplayTime => CreatedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    }

    private readonly ObservableCollection<Post> posts = new();
    private bool loading;

    public PostFeed()
    {
        InitializeComponent();
        Feed.ItemsSource = posts;
        Loaded += async (_, _) => await LoadAsync(false);
    }

    private void OpenAuthor(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: Post post } && post.AuthorId > 0)
            MainWindow.Instance?.NavigateTo(new AccountView(post.AuthorId));
    }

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
            var url = $"api/community/posts?mine={Mine}";
            if (!Mine && AuthorId.HasValue) url += $"&authorId={AuthorId.Value}";
            if (older && posts.Count > 0) url += $"&before={posts[^1].PostId}";
            var page = await ApiClient.Http.GetFromJsonAsync<Post[]>(url, timeout.Token);
            if (!IsLoaded) return;
            if (page == null) throw new JsonException();
            if (AuthorId.HasValue && page.Any(post => post.AuthorId != AuthorId.Value))
            {
                FeedStatus.Text = "Dữ liệu không khớp hồ sơ. Vui lòng khởi động lại API mới nhất.";
                return;
            }
            if (!older) posts.Clear();
            foreach (var post in page) posts.Add(post);
            More.Visibility = page.Length == 20 ? Visibility.Visible : Visibility.Collapsed;
            FeedStatus.Text = posts.Count > 0 ? "" : Mine
                ? "Bạn chưa đăng bài viết nào."
                : AuthorId.HasValue ? "Người này chưa đăng bài viết nào."
                : "Chưa có bài viết. Hãy chia sẻ bài đầu tiên!";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            FeedStatus.Text = "Không tải được bài viết. Nhấn Làm mới để thử lại.";
        }
        finally { loading = false; }
    }
}
