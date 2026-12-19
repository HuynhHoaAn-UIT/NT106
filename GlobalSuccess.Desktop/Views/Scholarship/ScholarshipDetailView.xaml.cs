using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using GlobalSuccess.Desktop.Services;
using GlobalSuccess.Desktop.Views.Home;

namespace GlobalSuccess.Desktop.Views.Scholarship;

public partial class ScholarshipDetailView : UserControl
{
    public long ScholarshipId { get; }

    private ScholarshipItem? current;
    private readonly bool fromSaved;

    public ScholarshipDetailView(long scholarshipId, bool fromSaved = false)
    {
        InitializeComponent();
        ScholarshipId = scholarshipId;
        this.fromSaved = fromSaved;
        AccountName.Text = ApiClient.CurrentFullName ?? "Bạn";
        Loaded += LoadDetails;
    }

    private async void LoadDetails(object sender, RoutedEventArgs e)
    {
        try
        {
            using var response = await ApiClient.Http.GetAsync($"api/scholarships/{ScholarshipId}");
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                Heading.Text = "Học bổng không còn tồn tại.";
                return;
            }
            response.EnsureSuccessStatusCode();
            var item = await response.Content.ReadFromJsonAsync<ScholarshipItem>() ?? throw new InvalidOperationException();
            Heading.Text = item.Title;
            DateLabel.Text = item.DeadlineText;
            current = item;
            Manage.Visibility = ApiClient.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
            Body.Text = item.Description;
        }
        catch (Exception)
        {
            Heading.Text = "Không tải được học bổng. Hãy quay lại danh sách và thử lại.";
        }
    }

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (current == null || !ApiClient.IsAdmin) return;
        var dialog = new ScholarshipDialog(current) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) Back_Click(sender, e);
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (current == null || !ApiClient.IsAdmin) return;
        if (MessageBox.Show("Xóa học bổng cùng đơn, lượt lưu và đăng ký mentor liên quan?",
            "Xác nhận xóa", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No)
            != MessageBoxResult.Yes) return;
        Manage.IsEnabled = false;
        try
        {
            using var response = await ApiClient.Http.DeleteAsync($"api/scholarships/{ScholarshipId}");
            response.EnsureSuccessStatusCode();
            if (IsLoaded) Back_Click(sender, e);
        }
        catch (Exception) { MessageBox.Show("Không xác nhận được kết quả xóa. Hãy làm mới danh sách."); }
        finally { Manage.IsEnabled = true; }
    }

    private void Back_Click(object sender, RoutedEventArgs e) =>
        MainWindow.Instance?.NavigateTo(fromSaved ? new SavedItems.SavedItemsView() : new HomeView());
}
