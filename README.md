# Global Success · NT106

## Chạy Desktop trên Windows

Cần Git, .NET 10 SDK và máy chủ đã triển khai. Mở PowerShell và chạy:

```powershell
git clone https://github.com/HuynhHoaAn-UIT/NT106.git
Set-Location NT106
.\Start.cmd
```

Mỗi lần mở `Start.cmd` chạy một cửa sổ. Đăng nhập bằng tài khoản ứng dụng. Người dùng không cần SSH, MySQL, khóa JWT hoặc Azure Email. Launcher chỉ build Desktop, kiểm tra HTTPS với `/health/ready`, rồi kết nối chat qua TLS khi mở Tin nhắn. Không chuyển sang HTTP khi chứng chỉ lỗi.

Nếu đã clone, đóng Desktop, chạy `git pull --ff-only origin main` rồi mở lại `Start.cmd`. Khi báo máy chủ chưa sẵn sàng, kiểm tra tình trạng triển khai với quản trị viên.

## Triển khai trên VM của nhóm

Chỉ quản trị viên thực hiện. Repo không tự triển khai khi push. Máy chủ đích lấy từ [server-ip.txt](deploy/server-ip.txt). Dùng IP công cộng tĩnh thuộc quyền quản lý của nhóm. Nếu IP thay đổi, cập nhật file, cấu hình admin và triển khai lại trước khi phân phối Desktop.

1. VM Ubuntu 22.04 x86-64 cần MySQL đang chạy, `snapd`, Python 3, curl và OpenSSL. Kiểm tra `globalsuccess_db` đã có các bảng của nhóm gồm Users, Messages, UserActivities, SupportTickets. Script chỉ khởi tạo CommunityPosts nếu thiếu. Tài khoản MySQL ứng dụng cần dùng được từ 127.0.0.1 và có quyền tương ứng trên các bảng.
2. Cấu hình NSG và firewall. Cho phép TCP 80 từ Internet để cấp và gia hạn chứng chỉ, 443 cho API và 8443 cho chat từ các máy dùng ứng dụng. Giới hạn 22 cho quản trị viên. Không cần công khai 3306, 5116 hay 8085. Đảm bảo 80, 443 và 8443 chưa bị dịch vụ khác chiếm khi cài lần đầu.
3. Trên máy Windows của quản trị viên, dùng OpenSSH và tar có sẵn trên Windows. Xác minh khóa máy chủ SSH trước, tài khoản cần sudo không tương tác. Script đọc từ User Secrets của GlobalSuccess.Api các giá trị `ConnectionStrings:DefaultConnection`, `AzureEmail:ConnectionString`, `AzureEmail:SenderAddress`. Chuỗi kết nối phải trỏ đúng IP trong repo. Bản sao trên VM dùng loopback. Không ghi bí mật vào Git.
4. Đọc [điều khoản Let's Encrypt](https://letsencrypt.org/repository/). Nếu đồng ý và đã xác nhận đúng VM, chạy từ thư mục gốc:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\deploy\Deploy.ps1 -KeyFile D:\db.pem -AgreeLetsEncryptTos
```

Script publish hai dịch vụ Linux self-contained rồi chuyển qua SSH. Cấu hình riêng được truyền qua stdin của SSH. Khóa JWT do VM tạo lần đầu và giữ cho các lần cập nhật. Đăng nhập lại sau khi chuyển máy chủ. API và Socket Server dùng systemd và tự khởi động lại. Ảnh mới lưu ở `/var/lib/nt106/wwwroot/uploads`. Ảnh cũ trên máy local không tự chuyển.

Chứng chỉ IP dùng Certbot bản snap hỗ trợ `--ip-address` và profile `shortlived`. Để TCP 80 sẵn sàng cho việc gia hạn. Kiểm tra sau khi triển khai và định kỳ trên VM:

```bash
sudo systemctl status nt106-Api nt106-SocketServer --no-pager
sudo journalctl -u nt106-Api -u nt106-SocketServer -n 40 --no-pager
sudo /snap/bin/certbot certificates
sudo /snap/bin/certbot renew --cert-name nt106 --dry-run
systemctl list-timers --all | grep certbot
```

Hook gia hạn cập nhật chứng chỉ và khởi động lại hai dịch vụ. Khi cập nhật code, chạy lại lệnh triển khai, kiểm tra đăng nhập, gửi OTP và chat hai chiều bằng hai tài khoản. Bản phát hành nằm trong `/opt/nt106/release-*`, liên kết `/opt/nt106/current` chọn bản đang chạy. Cấu hình tại `/etc/nt106` cần giữ kín. Trước khi cho người khác dùng, thu hồi và thay các khóa từng chia sẻ nếu có.

## Phát triển local

Khi chạy trực tiếp từ IDE và không đặt `NT106_SERVER`, Desktop vẫn kết nối local. Xem [hướng dẫn Socket Server](GlobalSuccess.SocketServer/README.md). Chế độ Azure chỉ cho phép AUTH và PRIVATE_MESSAGE trên cổng TLS. Phòng thử nghiệm và truyền file của lab vẫn dành cho local.
