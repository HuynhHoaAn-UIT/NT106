# Kiểm thử phần người 1 trên Windows

Dùng .NET 10 SDK và cấu hình cũ của nhóm. Chạy `.\Start.cmd -Clients 2` tại thư mục gốc để build, mở API trên cổng 5116, Socket Server trên cổng 8085 và hai cửa sổ Desktop. Giữ terminal mở. Nhấn Enter tại terminal để dừng máy chủ sau khi test.

Nếu máy cũ lưu cấu hình trong User Secrets, bản clone dùng lại cùng UserSecretsId. Nếu nhóm dùng appsettings.Local.json thì chép riêng file từ thư mục cũ sang cạnh Start.cmd. Không commit file này.

## Cập nhật database chung một lần

Trên VM, sau khi có Users, Scholarships và SavedScholarships như schema của nhóm, chạy từ thư mục repo

```bash
sudo mysql globalsuccess_db < GlobalSuccess.Api/Database/ScholarshipMentors.sql
sudo mysql globalsuccess_db < GlobalSuccess.Api/Database/PublicProfiles.sql
```

Hai script thêm deadline, bảng ScholarshipMentors và bảng PublicProfiles lưu ảnh bìa cùng lời giới thiệu. Chạy lại được và giữ nguyên dữ liệu cũ. Học bổng cũ chưa có hạn nộp có thể được Admin sửa bằng cách bấm vào tiêu đề.

## Kiểm tra database trước khi thử

Chạy trên VM bằng tài khoản quản trị database. Lệnh chỉ đọc.

```bash
sudo mysql globalsuccess_db -e "SHOW COLUMNS FROM Users WHERE Field IN ('role','is_mentor','is_student'); SHOW COLUMNS FROM Scholarships; SELECT COUNT(*) AS active_admins FROM Users WHERE role='Admin' AND status='ACTIVE';"
```

Cần đủ ba cột trên và các cột scholarship_id, title, description, created_by, created_at, deadline của Scholarships. Nếu chưa có Admin, người quản trị chọn một tài khoản test đã đăng ký và được phép cấp quyền. Thay email ví dụ bằng đúng email đó trước khi chạy trên VM.

```bash
sudo mysql globalsuccess_db -e "UPDATE Users SET role='Admin' WHERE email='admin-test@example.com' AND status='ACTIVE' AND role='User' LIMIT 1; SELECT ROW_COUNT() AS changed;"
```

Đăng nhập lại sau khi đổi quyền. Nếu chỉ cấp tạm, đổi lại role thành User cho đúng tài khoản đó sau khi kiểm thử.

## Hai cửa sổ, hai tài khoản khác nhau

1. Đăng nhập Admin ở cửa sổ A và User ở B. Chỉ A thấy nút + Thêm học bổng. Bấm tiêu đề để mở chi tiết, nơi Admin có thể sửa hoặc xóa.
2. A tạo một học bổng thử có tiêu đề riêng, mô tả tiếng Việt và hạn nộp. B bấm Làm mới, tìm tên, xem chi tiết, quay lại. A sửa mô tả. B làm mới và kiểm tra nội dung mới.
3. B vào Tài khoản → Trạng thái. Thử từng lựa chọn rồi chọn cả hai. Lưu và đăng nhập lại để kiểm tra. Thử bỏ cả hai, ứng dụng phải yêu cầu chọn ít nhất một.
4. B bấm Lưu, vào Mục đã lưu và kiểm tra. Bấm Bỏ lưu. Khi chỉ chọn Student, thử Làm mentor và kiểm tra thông báo. Sau đó bật Mentor, bấm Làm mentor ở một học bổng. A bấm Tìm người mentor để xem B. Kiểm tra B không xuất hiện ở học bổng khác nếu chưa đăng ký.
5. Mở Trung tâm hỗ trợ và kiểm tra địa chỉ email. Thử đổi tên trong Cài đặt tài khoản, đăng bài và nhắn tin giữa A với B. Kiểm tra lại lịch sử sau khi đăng nhập lại.
6. A thử hủy xóa rồi xác nhận xóa đúng học bổng vừa tạo. B làm mới để kiểm tra. Khóa ngoại của nhóm có thể xóa cả đơn và lượt lưu liên quan.
7. Đăng xuất A rồi đăng nhập User ở cùng cửa sổ, kiểm tra không còn nút Admin. Nếu thử OTP hoặc khôi phục, chỉ dùng tài khoản test có hộp thư truy cập được.

## Bàn giao

- Trang chủ dùng ScholarshipItem.ScholarshipId. Trang chi tiết nhận ID qua hàm tạo ScholarshipDetailView(long scholarshipId) và có thuộc tính ScholarshipId.
- API học bổng dùng GET và POST tại /api/scholarships, GET, PUT và DELETE tại /api/scholarships/{id}. Dữ liệu gửi gồm title, description, deadline (ngày ISO). API kiểm tra quyền ghi.
- GET và PUT tại /api/user/participation dùng isMentor và isStudent. Hai lựa chọn độc lập với quyền Admin và trạng thái ACTIVE hoặc DELETED.
- PUT và DELETE /api/scholarships/{id}/saved để lưu hoặc bỏ lưu. GET /api/scholarships?saved=true để lấy danh sách cá nhân.
- PUT /api/scholarships/{id}/mentors/me đăng ký cho chính mình. GET /api/scholarships/{id}/mentors chỉ trả về Mentor đang hoạt động đã đăng ký học bổng đó. Khi bỏ chọn Mentor, hồ sơ bị ẩn và sẽ hiện lại khi bật Mentor.
- Phần ứng tuyển, lưu bài viết và thông báo do các thành viên khác tích hợp sau.


## Hồ sơ công khai

- Bấm avatar phía trên bên phải hoặc chọn Tài khoản. Bấm Sửa hồ sơ để chọn ảnh bìa JPG hoặc PNG và nhập giới thiệu (tối đa 500 ký tự). Hủy để bỏ bản nháp hoặc Lưu để cập nhật. Tên và ảnh đại diện vẫn nằm trong Cài đặt tài khoản.
- Dùng tài khoản khác mở Tìm người mentor, bấm vào hàng của Mentor và đối chiếu ảnh bìa, tên, avatar, giới thiệu và trạng thái. Không có nút chỉnh sửa hay email trên hồ sơ người khác. Avatar trên cùng luôn mở hồ sơ của người đang đăng nhập.
