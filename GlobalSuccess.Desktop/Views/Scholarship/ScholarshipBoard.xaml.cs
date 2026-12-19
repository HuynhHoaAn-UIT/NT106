using System.Net;
using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Scholarship;

public sealed record ScholarshipItem(long ScholarshipId, string Title, string Description,
    DateTime? Deadline, int Saved, int Mentoring)
{
    public string DeadlineText => Deadline is DateTime day ? $"Hạn nộp {day:dd/MM/yyyy}" : "Chưa có hạn nộp";
    public string SaveLabel => Saved == 1 ? "Bỏ lưu" : "Lưu";
    public bool CanJoin => Mentoring == 0;
    public string JoinLabel => CanJoin ? "Làm mentor" : "Đã làm mentor";
}

public partial class ScholarshipBoard : UserControl
{
    public bool SavedOnly { get; set; }
    private ScholarshipItem[] items = [];
    private int request;
    private string term = "";

    public ScholarshipBoard() => InitializeComponent();

    private void ResizeCards(object sender, SizeChangedEventArgs e)
    {
        double width = e.NewSize.Width;
        Cards.Tag = Math.Max(1, width >= 880 ? Math.Floor(width / 2) : width);
    }

    private async void BoardLoaded(object sender, RoutedEventArgs e)
    {
        if (SavedOnly) Heading.Text = "Học bổng đã lưu";
        Add.Visibility = ApiClient.IsAdmin && !SavedOnly ? Visibility.Visible : Visibility.Collapsed;
        await Reload();
    }

    private async Task Reload()
    {
        int version = ++request;
        Status.Text = "Đang tải…";
        try
        {
            var path = SavedOnly ? "api/scholarships?saved=true" : "api/scholarships";
            var data = await ApiClient.Http.GetFromJsonAsync<ScholarshipItem[]>(path);
            if (version != request) return;
            items = data ?? [];
            Search(term);
        }
        catch (Exception)
        {
            if (version == request) Status.Text = "Không tải được học bổng. Kiểm tra API và cập nhật ScholarshipMentors.sql.";
        }
    }

    public void Search(string query)
    {
        term = query.Trim();
        var visible = items.Where(i => i.Title.Contains(term, StringComparison.CurrentCultureIgnoreCase)
            || i.Description.Contains(term, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        Cards.ItemsSource = visible;
        Status.Text = visible.Length > 0 ? "" : term.Length > 0 ? "Không có kết quả phù hợp."
            : SavedOnly ? "Bạn chưa lưu học bổng nào." : "Chưa có học bổng nào.";
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await Reload();

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!ApiClient.IsAdmin) return;
        var dialog = new ScholarshipDialog(null) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true)
        {
            MainWindow.Instance?.NavigateTo(new Home.HomeView());
        }
    }

    private void Detail_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkContentElement { DataContext: ScholarshipItem item })
            MainWindow.Instance?.NavigateTo(new ScholarshipDetailView(item.ScholarshipId, SavedOnly));
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ScholarshipItem item } button)
            await Change(button, item, false);
    }

    private async void Join_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ScholarshipItem item } button)
            await Change(button, item, true);
    }

    private async Task Change(Button button, ScholarshipItem item, bool join)
    {
        button.SetCurrentValue(IsEnabledProperty, false);
        try
        {
            var path = $"api/scholarships/{item.ScholarshipId}/" + (join ? "mentors/me" : "saved");
            using var result = !join && item.Saved == 1
                ? await ApiClient.Http.DeleteAsync(path)
                : await ApiClient.Http.PutAsync(path, null);
            if (join && result.StatusCode == HttpStatusCode.Forbidden)
            {
                MessageBox.Show("Bạn không phải mentor");
                return;
            }
            result.EnsureSuccessStatusCode();
            await Reload();
        }
        catch (Exception) { MessageBox.Show("Chưa cập nhật được. Hãy làm mới danh sách và thử lại."); }
        finally { button.SetCurrentValue(IsEnabledProperty, true); }
    }

    private void Find_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: ScholarshipItem item })
            new MentorDialog(item) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
}
