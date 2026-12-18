using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using GlobalSuccess.Desktop.Services;
using GlobalSuccess.Desktop.Views.Home;

namespace GlobalSuccess.Desktop.Views.Scholarship;

public sealed record ScholarshipItem(long ScholarshipId, string Title, string Description, DateTime CreatedAt)
{
    public Visibility AdminVisibility => ApiClient.IsAdmin ? Visibility.Visible : Visibility.Collapsed;
}

public partial class ScholarshipDetailView : UserControl
{
    public long ScholarshipId { get; }

    public ScholarshipDetailView(long scholarshipId)
    {
        InitializeComponent();
        ScholarshipId = scholarshipId;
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
            DateLabel.Text = $"Ngày đăng {item.CreatedAt:dd/MM/yyyy}";
            Body.Text = item.Description;
        }
        catch (Exception)
        {
            Heading.Text = "Không tải được học bổng. Hãy quay lại danh sách và thử lại.";
        }
    }

    private void Back_Click(object sender, RoutedEventArgs e) => MainWindow.Instance?.NavigateTo(new HomeView());
}
