# NT106 · GlobalSuccess

## Chạy trên Windows

Cài .NET 10 SDK và mở Docker Desktop ở chế độ Linux containers. Giải nén repo, mở PowerShell tại thư mục có `GlobalSuccess.slnx` rồi chạy

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Start-Local.ps1
```

Script build ba project, khởi động MariaDB và Mailpit, tạo khóa JWT ngẫu nhiên dùng chung cho API và Socket Server rồi mở ứng dụng WPF. Cần Internet ở lần tải package và image đầu tiên. Cần các cổng 3307, 1025, 8025, 5116 và 8085. Đóng ứng dụng để dừng demo. Dữ liệu vẫn nằm trong Docker volume.

**Demo chỉ dùng tài khoản giả.** Mở [hộp thư Mailpit](http://127.0.0.1:8025) để lấy OTP. Mailpit giữ thư trên máy, không gửi tới Gmail thật. Ai truy cập được hộp thư thử nghiệm cũng đọc được mã.

## Xóa và khôi phục

1. Đăng ký rồi đăng nhập. Trong phần cài đặt tài khoản, chọn **Xóa tài khoản** và xác nhận.
2. Chọn **Đăng ký** với cùng email. Điền đủ form và đồng ý khôi phục khi được hỏi. Tên và mật khẩu vừa nhập không ghi đè hồ sơ cũ.
3. Nhập OTP từ thư khôi phục rồi đặt mật khẩu mới. Đăng nhập lại để xem hồ sơ cũ.

| API | Tác dụng |
|---|---|
| `DELETE /api/user/account` | Dùng Bearer JWT của chính mình. Chuyển sang DELETED, giữ email và user_id. |
| `POST /api/auth/register` | Email đang dùng trả 400, email đã xóa trả 409 để Desktop đề nghị khôi phục. |
| `POST /api/auth/restore/request` | Nhận `email`, gửi OTP đến địa chỉ trong bản ghi DELETED. |
| `POST /api/auth/verify-otp` | Nhận `email` và `otp`, chỉ kiểm tra mã. |
| `POST /api/auth/restore/confirm` | Nhận `email`, `otp`, `newPassword` từ 8 ký tự. Kiểm tra lại mã và cập nhật đúng bản ghi cũ. |

OTP lưu trong RAM của một API, hết hạn sau 5 phút, tối đa 5 lần sai và chờ 60 giây để gửi lại. Khởi động lại API sẽ hủy mã. Đổi mật khẩu và xóa tài khoản tăng `auth_version`, làm mất hiệu lực JWT cũ trên API và chat riêng. Socket Server kiểm tra lại qua API khi xác thực và khi chuyển tin riêng.

## Dùng MySQL và email thật

Không chạy script demo trên dữ liệu thật. Với DB hiện có, sao lưu, kiểm tra `Users.email` có ràng buộc duy nhất không phân biệt hoa thường, `user_id` là ID số duy nhất và `status` cho phép ACTIVE, DELETED. Chạy [upgrade.sql](GlobalSuccess.Api/Database/upgrade.sql) trong đúng database trước khi chạy bản mới. Script chỉ bổ sung các cột còn thiếu, giữ nguyên khóa hiện có. [local.sql](GlobalSuccess.Api/Database/local.sql) dành riêng cho DB trống của demo.

Cấu hình riêng `ConnectionStrings__DefaultConnection`, `AzureEmail__ConnectionString`, `AzureEmail__SenderAddress` cho API và cùng `JwtSettings__SecretKey` ngẫu nhiên tối thiểu 32 byte cho API và Socket Server. Tắt `LocalMailpit`. Chạy từng project bằng `dotnet run --project <tên project>` ở các terminal riêng. Đăng nhập lại sau khi nâng cấp. Không commit bí mật.

## Kiểm thử

Trong khi demo chạy, từ terminal khác chạy `python tests/recovery.py` với Python 3. Script tạo hai tài khoản thử, kiểm tra xóa, khôi phục, OTP sai, dùng lại mã, JWT cũ, danh bạ và chat riêng. Để kiểm tra riêng giao thức socket, chạy `dotnet run --project GlobalSuccess.SocketServer -- --self-test`.
