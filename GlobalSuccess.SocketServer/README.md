# Kiểm tra nhắn tin riêng trên Socket Server

Từ thư mục gốc NT106, dùng .NET 10 SDK và chạy lệnh sau.

```powershell
dotnet run --project GlobalSuccess.SocketServer -- --self-test
```

Bài test tự mở ba kết nối TCP trên cổng loopback tạm, dùng JWT ký bằng khóa ngẫu nhiên và dừng sau khi kiểm tra. Không cần API, MySQL hoặc tài khoản thật. Khi thành công, dòng cuối bắt đầu bằng `PASS`. Bài test kiểm tra JWT sai chữ ký, JWT hết hạn, gửi khi chưa xác thực, người nhận offline, giả mạo người gửi, A và B nhắn hai chiều, C không nhận tin riêng và cả ba nhận tin chung.

## Chạy với API

Đặt cùng giá trị `JwtSettings__SecretKey` trên hai tiến trình API và Socket Server. Ví dụ sau tạo khóa tạm cho một phiên PowerShell. Nếu API đang chạy với khóa khác, hãy dùng cùng cấu hình cho cả hai và đăng nhập lại sau khi đổi khóa.

```powershell
$bytes = New-Object byte[] 32
$rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$env:JwtSettings__SecretKey = [Convert]::ToBase64String($bytes)
Start-Process dotnet -ArgumentList 'run --project GlobalSuccess.Api'
dotnet run --project GlobalSuccess.SocketServer
```

API cần cấu hình MySQL và Azure Email riêng. Nếu API đã đổi issuer hoặc audience, đặt cả `JwtSettings__Issuer` và `JwtSettings__Audience` cho khớp. Thiếu khóa hoặc khóa ngắn hơn 32 byte UTF-8 sẽ tắt nhắn riêng. Không đưa khóa thật hoặc JWT lên GitHub.

## Giao thức cho Desktop

Desktop hiện chỉ gửi CHAT_JOIN và CHAT_SEND vào phòng chung local-demo. Mọi thành viên trong phòng đều thấy nội dung đó. Để nhắn riêng, mỗi bên phải gửi AUTH sau khi kết nối hoặc kết nối lại và đợi AUTH_RESULT trước khi gửi PRIVATE_MESSAGE. Khi JWT hết hạn, xác thực lại bằng token mới.

Mỗi gói tin gồm 4 byte độ dài big-endian và JSON UTF-8, gửi đến 127.0.0.1 cổng 8085. Ví dụ hai gói riêng biệt từ A đến server, với B có mã tài khoản 2.

```json
{"header":{"version":1,"type":"AUTH","requestId":"a1"},"body":{"token":"<JWT từ API, bỏ tiền tố Bearer>"}}
```

```json
{"header":{"version":1,"type":"PRIVATE_MESSAGE","requestId":"a2"},"body":{"receiverId":2,"text":"Chào B"}}
```

Server lấy senderId từ JWT. Gói PRIVATE_MESSAGE trả về chứa senderId, receiverId, text và sentAtUtc. Server gửi đến các phiên còn hạn của B và phản hồi cho kết nối gửi của A khi đã xếp hàng tin nhắn. Phản hồi này chưa xác nhận B đã đọc tin. Server không lưu lịch sử hoặc tin chờ khi B offline. Gói ERROR chứa code và message cho lỗi xác thực hoặc người nhận không khả dụng.
