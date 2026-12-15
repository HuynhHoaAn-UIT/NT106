using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Authentication
{
    public partial class ForgotPasswordView : UserControl
    {
        private readonly bool _restore;

        public ForgotPasswordView(bool restore, string email = "") : this()
        {
            _restore = restore;
            txtEmail.Text = email;
            if (!restore) return;
            StepLabel.Text = "KHÔI PHỤC TÀI KHOẢN · BƯỚC 1/3";
            FormTitle.Text = "Khôi phục tài khoản";
            FormHint.Text = "Nhập email của tài khoản đã xóa. Sau khi xác minh OTP và đặt mật khẩu mới, bạn sẽ lấy lại hồ sơ cũ.";
        }

        public ForgotPasswordView()
        {
            InitializeComponent();
        }

        // 1. Bấm nút "Quay lại đăng nhập"
        private void BtnBackToSignIn_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new SignInView());
        }

        // 2. Bấm nút "Gửi mã xác thực"
        private async void BtnSendOtp_Click(object sender, RoutedEventArgs e)
        {
            string email = txtEmail.Text.Trim();

            if (string.IsNullOrEmpty(email))
            {
                MessageBox.Show("Vui lòng nhập email của bạn!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // Gửi yêu cầu lên Server để sinh mã OTP
                var response = await ApiClient.Http.PostAsJsonAsync(_restore ? "api/auth/restore/request" : "api/auth/forgot-password", new { Email = email });

                if (response.IsSuccessStatusCode || response.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                {
                    // Chuyển sang màn hình xác thực OTP và gửi kèm email vừa nhập
                    MainWindow.Instance?.NavigateTo(new VerifyOtpView(email, _restore));

                    MessageBox.Show(response.IsSuccessStatusCode
                        ? "Mã OTP đã được gửi. Hãy kiểm tra hộp thư của bạn."
                        : "Hãy dùng mã vừa gửi hoặc chờ 60 giây để gửi lại.");
                }
                else
                {
                    string errorMsg = await response.Content.ReadAsStringAsync();
                    MessageBox.Show($"Lỗi: {errorMsg}", "Thất bại", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Không thể kết nối Server: {ex.Message}", "Lỗi mạng", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}