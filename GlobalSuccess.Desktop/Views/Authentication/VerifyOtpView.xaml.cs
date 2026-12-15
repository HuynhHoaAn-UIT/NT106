using System.Net.Http.Json;
using System.Windows;
using System.Windows.Controls;
using GlobalSuccess.Desktop.Services;

namespace GlobalSuccess.Desktop.Views.Authentication
{
    public partial class VerifyOtpView : UserControl
    {
        // Biến lưu email được truyền sang từ màn hình trước
        private readonly bool _restore;
        private string _email = string.Empty;

        public VerifyOtpView()
        {
            InitializeComponent();
        }

        // HÀM TẠO NHẬN THAM SỐ EMAIL (Sẽ xóa lỗi đỏ ở ForgotPasswordView)
        public VerifyOtpView(string email, bool restore = false) : this()
        {
            _restore = restore;
            if (restore) StepLabel.Text = "KHÔI PHỤC TÀI KHOẢN · BƯỚC 2/3";
            _email = email;
            txtDisplayEmail.Text = email; // Hiển thị email lên giao diện
        }

        // 1. Bấm nút "Xác thực mã"
        private async void BtnVerifyOtp_Click(object sender, RoutedEventArgs e)
        {
            // Lấy mã OTP và xóa khoảng trắng thừa nếu có
            string otp = OtpTextBox.Text.Trim().Replace(" ", "");

            if (otp.Length != 6 || !otp.All(char.IsAsciiDigit))
            {
                MessageBox.Show("Vui lòng nhập mã OTP gồm 6 chữ số!", "Thông báo", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                // Gửi mã OTP lên Server kiểm tra
                var response = await ApiClient.Http.PostAsJsonAsync(_restore ? "api/auth/restore/verify" : "api/auth/verify-otp", new
                {
                    Email = _email,
                    Otp = otp
                });

                if (response.IsSuccessStatusCode)
                {
                    // Mã đúng! Chuyển sang màn hình Đặt lại mật khẩu mới
                    MainWindow.Instance?.NavigateTo(new ResetPasswordView(_email, otp, _restore));
                }
                else
                {
                    string errorMsg = await response.Content.ReadAsStringAsync();
                    MessageBox.Show(errorMsg, "Xác thực thất bại", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Không thể kết nối Server: {ex.Message}", "Lỗi mạng", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // 2. Bấm nút "Gửi lại mã"
        private async void BtnResendOtp_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var response = await ApiClient.Http.PostAsJsonAsync(_restore ? "api/auth/restore/request" : "api/auth/forgot-password", new { Email = _email });
                if (response.IsSuccessStatusCode)
                {
                    MessageBox.Show("Đã gửi mã OTP mới!\n(Kiểm tra hộp thư của bạn)", "Thành công", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                else MessageBox.Show(await response.Content.ReadAsStringAsync());
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Lỗi gửi lại mã: {ex.Message}", "Lỗi mạng", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        // 3. Bấm "Đổi email" -> Quay về ForgotPasswordView
        private void BtnChangeEmail_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new ForgotPasswordView(_restore));
        }

        // 4. Bấm "Quay lại đăng nhập" -> Về SignInView
        private void BtnBackToSignIn_Click(object sender, RoutedEventArgs e)
        {
            MainWindow.Instance?.NavigateTo(new SignInView());
        }
    }
}