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

Desktop dùng AUTH và PRIVATE_MESSAGE. Socket Server cần API đang chạy tại cổng 5116 để kiểm tra phiên của người gửi và người nhận.

Mỗi gói tin gồm 4 byte độ dài big-endian và JSON UTF-8, gửi đến 127.0.0.1 cổng 8085. Ví dụ hai gói riêng biệt từ A đến server, với B có mã tài khoản 2.

```json
{"header":{"version":1,"type":"AUTH","requestId":"a1"},"body":{"token":"<JWT từ API, bỏ tiền tố Bearer>"}}
```

```json
{"header":{"version":1,"type":"PRIVATE_MESSAGE","requestId":"a2"},"body":{"receiverId":2,"text":"Chào B"}}
```

## Lưu tin nhắn riêng

Socket Server gọi `POST /api/messages` bằng JWT của người gửi. API lấy mã người gửi từ JWT, kiểm tra người nhận đang có tài khoản hoạt động và lưu vào `globalsuccess_db.Messages`. Cần quyền SELECT và INSERT trên bảng này. Dùng kết nối MySQL hiện có của API.

- Mỗi tin có một `requestId` riêng, tối đa 64 ký tự. Khi gửi lại cùng tin, dùng lại mã này. Khóa duy nhất `(sender_id, request_id)` ngăn lưu trùng.
- Phản hồi `PRIVATE_MESSAGE` gồm `messageId`, `senderId`, `receiverId`, `text` và `sentAtUtc`. Phản hồi xác nhận đã lưu, chưa xác nhận người nhận đã đọc. Nếu API không xác nhận được việc lưu, server trả lỗi và không chuyển tiếp tin.
- Người nhận đang online nhận tin qua Socket. Khi mở hội thoại, Desktop gọi `GET /api/messages/{peerId}` để lấy 50 tin gần nhất, bao gồm tin gửi lúc offline. Cuộn lên đầu để tải trang trước bằng `?before={messageId}`.
- Cột `is_read` giữ giá trị mặc định. Số tin mới trên Desktop chỉ tính trong phiên hiện tại.

Để kiểm tra trên Windows, chạy API, Socket Server và hai cửa sổ Desktop với hai tài khoản khác nhau. Gửi tin hai chiều, đóng cửa sổ B, gửi thêm một tin từ A rồi đăng nhập lại B và chọn A. Kiểm tra đủ tin, đúng thứ tự và không có tin lặp.
