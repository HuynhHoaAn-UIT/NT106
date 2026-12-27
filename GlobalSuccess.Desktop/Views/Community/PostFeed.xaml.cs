using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Net.Http;
using System.Net.Http.Json;
using System.Runtime.CompilerServices;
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
    public bool SavedOnly { get; set; }

    private sealed record CommentItem(long CommentId, long AuthorId, string Author, string? AvatarUrl,
        string Content, DateTime CreatedUtc)
    {
        public string DisplayTime => CreatedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
    }

    // Dùng INotifyPropertyChanged để UI tự cập nhật khi sửa bài, thả tim, bình luận hoặc lưu bài.
    private sealed class Post : INotifyPropertyChanged 
    {
        private string content = "";
        private int likeCount;
        private int commentCount;
        private bool isLiked;
        private bool isSaved;
        private bool isCommentsOpen;
        private string newCommentText = "";
        private string commentStatus = "";

        public long PostId { get; init; }
        public long AuthorId { get; init; }
        public string Author { get; init; } = "";
        public string? AvatarUrl { get; init; }
        public DateTime CreatedUtc { get; init; }
        public bool CanEdit { get; init; }
        public bool CanDelete { get; init; }
        public bool CommentsLoaded { get; set; }
        public ObservableCollection<CommentItem> Comments { get; } = new();

        public string Content
        {
            get => content;
            set { content = value; OnPropertyChanged(); }
        }

        public int LikeCount
        {
            get => likeCount;
            set { likeCount = value; OnPropertyChanged(); OnPropertyChanged(nameof(LikeLabel)); }
        }

        public int CommentCount
        {
            get => commentCount;
            set { commentCount = value; OnPropertyChanged(); OnPropertyChanged(nameof(CommentLabel)); }
        }

        public bool IsLiked
        {
            get => isLiked;
            set
            {
                isLiked = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(LikeLabel));
                OnPropertyChanged(nameof(LikeColor));
            }
        }

        public bool IsSaved
        {
            get => isSaved;
            set
            {
                isSaved = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SaveLabel));
                OnPropertyChanged(nameof(SaveColor));
            }
        }

        public bool IsCommentsOpen
        {
            get => isCommentsOpen;
            set { isCommentsOpen = value; OnPropertyChanged(); }
        }

        public string NewCommentText
        {
            get => newCommentText;
            set { newCommentText = value; OnPropertyChanged(); }
        }

        public string CommentStatus
        {
            get => commentStatus;
            set { commentStatus = value; OnPropertyChanged(); }
        }

        public bool ShowMenu => CanEdit || CanDelete;
        public System.Windows.Media.Imaging.BitmapImage? Photo => ProfileButton.Avatar(AvatarUrl);
        public string Initials => CommunityProfile.Abbreviate(Author);
        public string DisplayTime => CreatedUtc.ToLocalTime().ToString("dd/MM/yyyy HH:mm");
        public string LikeLabel => IsLiked ? $"♥ Đã thích ({LikeCount})" : $"♡ Thích ({LikeCount})";
        public string LikeColor => IsLiked ? "#E11D48" : "#475569";
        public string CommentLabel => $"💬 Bình luận ({CommentCount})";
        public string SaveLabel => IsSaved ? "★ Đã lưu" : "☆ Lưu";
        public string SaveColor => IsSaved ? "#211B70" : "#475569";

        public event PropertyChangedEventHandler? PropertyChanged;
        private void OnPropertyChanged([CallerMemberName] string? name = null) =>
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    private readonly ObservableCollection<Post> posts = new();
    private bool loading;

    public PostFeed()
    {
        InitializeComponent();
        Feed.ItemsSource = posts;
        Loaded += async (_, _) => await LoadAsync(false);
    }
    //Chuyển sang accountview người được bấm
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
            var url = $"api/community/posts?mine={Mine}&savedOnly={SavedOnly}";
            if (!Mine && AuthorId.HasValue) url += $"&authorId={AuthorId.Value}";
            if (older && posts.Count > 0) url += $"&before={posts[^1].PostId}";
            var page = await ApiClient.Http.GetFromJsonAsync<Post[]>(url, timeout.Token);
            if (!IsLoaded) return;
            if (page == null) throw new JsonException();
            //chủ động ném lỗi nếu JSON trả về null để nhảy xuống catch
            if (AuthorId.HasValue && page.Any(post => post.AuthorId != AuthorId.Value))
            //duyệt qua từng phần tử trong mảng page, trả về true ngay lập tức nếu
            //tìm thấy ít nhất một phần tử thỏa mãn điều kiện bên trong ngoặc
            //đây là chỗ kiểm tra an toàn khi xem trang cá nhân của người dùng cụ thể
            //api không thể trả về nhầm bài viết của ngkhac
            {
                FeedStatus.Text = "Dữ liệu không khớp hồ sơ. Vui lòng khởi động lại API mới nhất.";
                return;
            }
            if (!older) posts.Clear();
            foreach (var post in page) posts.Add(post);
            //Đưa từng bài vào ObservableCollection<Post>.
            //Giao diện WPF sẽ tự động vẽ thêm từng thẻ bài viết ngay lập tức.
            More.Visibility = page.Length == 20 ? Visibility.Visible : Visibility.Collapsed;
            UpdateEmptyStatus();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            FeedStatus.Text = "Không tải được bài viết. Nhấn Làm mới để thử lại.";
        }
        finally { loading = false; }
    }

    private void UpdateEmptyStatus()
    {
        if (posts.Count > 0)
            FeedStatus.Text = ""; // Có bài viết -> xóa sạch dòng thông báo
        else if (SavedOnly)
            FeedStatus.Text = "Bạn chưa lưu bài viết nào.";
        else if (Mine)
            FeedStatus.Text = "Bạn chưa đăng bài viết nào.";
        else if (AuthorId.HasValue)
            FeedStatus.Text = "Người này chưa đăng bài viết nào.";
        else
            FeedStatus.Text = "Chưa có bài viết. Hãy chia sẻ bài đầu tiên!";
    }

    private void MenuButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { ContextMenu: not null } btn)
        {
            // Gán DataContext thủ công vì ContextMenu nằm ngoài visual tree của card bài viết.
            btn.ContextMenu.PlacementTarget = btn;
            btn.ContextMenu.DataContext = btn.DataContext;
            //Gán thủ công dòng này giúp truyền đúng object
            //Post từ nút ⋯ sang cho ContextMenu
            btn.ContextMenu.IsOpen = true;
        }
    }

    private async void EditPost_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: Post post }) return;

        var edited = ShowEditDialog(post.Content);
        if (edited == null || edited == post.Content) return;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var res = await ApiClient.Http.PutAsJsonAsync(
                $"api/community/posts/{post.PostId}", new { content = edited }, timeout.Token);
            res.EnsureSuccessStatusCode();
            post.Content = edited;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            MessageBox.Show("Không sửa được bài viết. Vui lòng thử lại.", "Lỗi",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void DeletePost_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: Post post }) return;

        var confirm = MessageBox.Show("Bạn có chắc muốn xóa bài viết này?", "Xác nhận xóa",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (confirm != MessageBoxResult.Yes) return;

        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var res = await ApiClient.Http.DeleteAsync(
                $"api/community/posts/{post.PostId}", timeout.Token);
            res.EnsureSuccessStatusCode();
            posts.Remove(post);
            UpdateEmptyStatus();
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            MessageBox.Show("Không xóa được bài viết. Vui lòng thử lại.", "Lỗi",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private async void Like_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Post post } btn) return;
        btn.IsEnabled = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var url = $"api/community/posts/{post.PostId}/like";
            using var res = post.IsLiked
                ? await ApiClient.Http.DeleteAsync(url, timeout.Token)
                : await ApiClient.Http.PostAsync(url, null, timeout.Token);
            res.EnsureSuccessStatusCode();

            post.IsLiked = !post.IsLiked;
            post.LikeCount = Math.Max(0, post.LikeCount + (post.IsLiked ? 1 : -1));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            MessageBox.Show("Không cập nhật được lượt thích.", "Lỗi",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { btn.IsEnabled = true; }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Post post } btn) return;
        btn.IsEnabled = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var url = $"api/community/posts/{post.PostId}/saved";
            using var res = post.IsSaved
                ? await ApiClient.Http.DeleteAsync(url, timeout.Token)
                : await ApiClient.Http.PostAsync(url, null, timeout.Token);
            res.EnsureSuccessStatusCode();

            post.IsSaved = !post.IsSaved;
            // Nếu đang ở màn hình Mục đã lưu mà bỏ lưu thì gỡ bài khỏi danh sách ngay.
            if (SavedOnly && !post.IsSaved)
            {
                posts.Remove(post);
                UpdateEmptyStatus();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            MessageBox.Show("Không cập nhật được trạng thái lưu.", "Lỗi",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { btn.IsEnabled = true; }
    }

    private async void ToggleComments_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Post post }) return;

        post.IsCommentsOpen = !post.IsCommentsOpen;
        if (!post.IsCommentsOpen || post.CommentsLoaded) return;

        post.CommentStatus = "Đang tải bình luận…";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var items = await ApiClient.Http.GetFromJsonAsync<CommentItem[]>(
                $"api/community/posts/{post.PostId}/comments", timeout.Token);
            if (!IsLoaded) return;
            post.Comments.Clear();
            if (items != null)
                foreach (var item in items) post.Comments.Add(item);
            post.CommentsLoaded = true;
            post.CommentStatus = post.Comments.Count == 0 ? "Chưa có bình luận nào." : "";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            post.CommentStatus = "Không tải được bình luận.";
        }
    }

    private async void SendComment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: Post post } btn) return;
        var text = post.NewCommentText.Trim();
        if (text.Length == 0) return;

        btn.IsEnabled = false;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var res = await ApiClient.Http.PostAsJsonAsync(
                $"api/community/posts/{post.PostId}/comments", new { content = text }, timeout.Token);
            res.EnsureSuccessStatusCode();

            var created = await res.Content.ReadFromJsonAsync<CommentItem>(timeout.Token);
            if (created != null) post.Comments.Add(created);
            post.CommentsLoaded = true;
            post.CommentCount++;
            post.NewCommentText = "";
            post.CommentStatus = "";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            MessageBox.Show("Không gửi được bình luận. Vui lòng thử lại.", "Lỗi",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally { btn.IsEnabled = true; }
    }

    // Tạo hộp thoại sửa bài viết gọn bằng code để không phải thêm file XAML riêng.
    private string? ShowEditDialog(string currentContent)
    {
        var dialog = new Window
        {
            Title = "Sửa bài viết",
            Width = 460,
            Height = 280,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ResizeMode = ResizeMode.NoResize,
            Owner = Window.GetWindow(this)
        };

        var box = new TextBox
        {
            Text = currentContent,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Padding = new Thickness(10),
            FontSize = 13,
            Margin = new Thickness(0, 0, 0, 12)
        };

        string? result = null;
        var cancelBtn = new Button { Content = "Hủy", Width = 80, Height = 32, Margin = new Thickness(0, 0, 8, 0) };
        cancelBtn.Click += (_, _) => dialog.Close();

        var saveBtn = new Button { Content = "Lưu", Width = 80, Height = 32, IsDefault = true };
        saveBtn.Click += (_, _) =>
        {
            var trimmed = box.Text.Trim();
            if (trimmed.Length == 0)
            {
                MessageBox.Show("Nội dung không được để trống.", "Thông báo");
                return;
            }
            result = trimmed;
            dialog.Close();
        };

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancelBtn);
        buttons.Children.Add(saveBtn);

        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(box, 0);
        Grid.SetRow(buttons, 1);
        root.Children.Add(box);
        root.Children.Add(buttons);

        dialog.Content = root;
        dialog.ShowDialog();
        return result;
    }
}
