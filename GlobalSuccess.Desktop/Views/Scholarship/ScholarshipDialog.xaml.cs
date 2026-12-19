using System.Net.Http.Json;
using System.Windows;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Scholarship;

public partial class ScholarshipDialog : Window
{
    private readonly long? id;

    public ScholarshipDialog(ScholarshipItem? item)
    {
        InitializeComponent();
        id = item?.ScholarshipId;
        Title = item == null ? "Thêm học bổng" : "Sửa học bổng";
        DeadlinePicker.SelectedDate = item?.Deadline;
        TitleBox.Text = item?.Title ?? "";
        DescriptionBox.Text = item?.Description ?? "";
        Closing += (_, e) => e.Cancel = !SaveButton.IsEnabled;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var input = new { title = TitleBox.Text.Trim(), description = DescriptionBox.Text.Trim(), deadline = DeadlinePicker.SelectedDate };
        if (input.title.Length == 0 || input.description.Length == 0 || input.deadline == null)
        {
            ErrorLabel.Text = "Vui lòng nhập tên, mô tả và hạn nộp.";
            return;
        }
        SaveButton.IsEnabled = CancelButton.IsEnabled = false;
        try
        {
            using var response = id == null
                ? await ApiClient.Http.PostAsJsonAsync("api/scholarships", input)
                : await ApiClient.Http.PutAsJsonAsync($"api/scholarships/{id}", input);
            if (!response.IsSuccessStatusCode)
            {
                ErrorLabel.Text = response.StatusCode switch
                {
                    System.Net.HttpStatusCode.Forbidden => "Bạn không có quyền quản lý học bổng.",
                    System.Net.HttpStatusCode.NotFound => "Học bổng đã bị xóa.",
                    _ => "Không lưu được. Kiểm tra dữ liệu hoặc đăng nhập lại."
                };
                return;
            }
        }
        catch (Exception)
        {
            ErrorLabel.Text = "Không nhận được phản hồi. Hãy kiểm tra danh sách trước khi thử lại.";
            return;
        }
        finally { SaveButton.IsEnabled = CancelButton.IsEnabled = true; }
        DialogResult = true;
    }
}
