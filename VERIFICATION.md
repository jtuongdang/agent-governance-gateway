# Kiểm thử và nghiệm thu

Tài liệu ghi lại các kết quả chạy trên máy phát triển và phạm vi chưa được nghiệm thu. Các bài thử dùng dữ liệu đơn hàng, tài khoản và thanh toán giả lập.

## Môi trường và cách chạy

Lần hồi quy gần nhất được ghi nhận trên macOS ARM64, Docker Desktop, PostgreSQL 16, Redis 7, SDK .NET 10.0.404, Node.js 24, Python 3.14 và Chrome.

```sh
bash infra/check.sh
```

Script tạo hai cơ sở dữ liệu tạm, khởi động dịch vụ, chạy kiểm thử rồi dừng dịch vụ khi kết thúc. Kiểm thử tích hợp dùng Redis DB 13. Không chạy đồng thời với bản demo HTTP.

Để kiểm tra thêm Ollama, tải Qwen 2.5 1.5B và khởi động Ollama trước khi chạy.

```sh
TEST_OLLAMA=1 bash infra/check.sh
```

## Kết quả hồi quy trên máy phát triển

| Hạng mục | Kết quả ghi nhận |
| --- | --- |
| Biên dịch | .NET và React biên dịch thành công. Bản dựng .NET không có cảnh báo hoặc lỗi |
| Unit test | 23/23 bài qua, gồm điều kiện chính sách, ranh giới số tiền, chuẩn hóa JSON, tính chi phí, nạp khóa ký và quyền vào thư mục đối chứng |
| Chrome | 13/13 kịch bản qua, gồm phê duyệt, đăng nhập, danh tính, Playground, mô phỏng chính sách, báo cáo và thao tác tab |
| MCP | Khởi tạo kết nối, liệt kê công cụ, đọc đơn, xem trạng thái và từ chối tham số sai |
| Hợp đồng API | Ba tệp OpenAPI đã được kiểm tra bằng openapi-spec-validator |
| Phụ thuộc | npm audit không báo lỗ hổng trong lần hồi quy. Kết quả chỉ có giá trị với bộ phụ thuộc tại thời điểm kiểm tra |

Các nhóm kiểm thử dưới đây chạy trên dịch vụ thật và cơ sở dữ liệu tạm.

| Nhóm | Tình huống đã kiểm tra |
| --- | --- |
| Khởi động và sức khỏe | Từ chối khởi động khi khóa ký thiếu hoặc không hợp lệ. `/health` trả 503 khi thư mục đối chứng bị khóa hoặc chỉ đọc |
| Danh tính | Sai audience, token hết hạn, khóa agent sai, sai liên kết người dùng và agent, sai mật khẩu, dùng lại mã TOTP |
| Phân quyền | Thiếu quyền, sai chi nhánh, tự sửa quyền, phiên cũ sau khi thay quyền, thu hồi và thay khóa agent |
| Chính sách | Mặc định từ chối, thứ tự ưu tiên, điều kiện theo thuộc tính, phiên bản cũ, mô phỏng không lưu thay đổi |
| Chống ghi trùng | 50 yêu cầu ghi chú cùng khóa tạo một ghi chú. Dùng lại khóa với nội dung khác bị từ chối |
| Phê duyệt | Tự duyệt, thiếu MFA, sai hash, phiếu hết hạn, 50 yêu cầu duyệt cạnh tranh và thay đổi đơn sau khi tạo phiếu |
| Hai cấp duyệt | Cấp đầu chưa tạo công việc thực thi. Người duyệt cấp đầu không duyệt cấp cuối. Các quyết định cạnh tranh chỉ tạo một khoản hoàn |
| Khôi phục thực thi | Mất phản hồi sau khi dịch vụ đơn hàng ghi dữ liệu, dừng Gateway sau commit, nhận lại công việc và đọc biên nhận cũ |
| Chi phí mô hình | Giữ chỗ đồng thời, gọi lại cùng khóa, hạn mức ngày, hạn mức trace và khoản chi chưa xác định |
| Nhật ký | Kiểm tra sau khi khởi động lại, phát hiện sửa sự kiện và xóa một dòng giữa chuỗi trong cơ sở dữ liệu tạm |
| Báo cáo | Đối chiếu tổng tiền với PostgreSQL, lọc kỳ 1/7/30 ngày, tải CSV, đánh dấu thông báo đã đọc |
| Cảnh báo agent | Khóa agent theo ngưỡng từ chối, dừng thủ công và kiểm tra trạng thái sau khi khóa |
| Sao lưu | pg_dump và pg_restore vào hai cơ sở dữ liệu mới, đối chiếu đầu sổ, số dòng và số dư |

Luồng đầu cuối đã chạy từ Python CLI qua mô hình giả lập, hộp duyệt trên Chrome, dịch vụ đơn hàng và truy vấn kết quả của agent. Với ORD-1002, khoản đề nghị 300.000 ₫ được duyệt trên số đã hoàn 250.000 ₫, kết quả còn 650.000 ₫ có thể hoàn.

## Tích hợp mô hình và đăng nhập

| Tích hợp | Bằng chứng và giới hạn |
| --- | --- |
| Ollama | Qwen 2.5 1.5B chạy cục bộ, tạo đề xuất `orders.read` và nhận kết quả `EXECUTED`. Đây là lần kiểm tra riêng có bật `TEST_OLLAMA` |
| Chat Completions | Máy chủ HTTPS giả lập kiểm tra cách đọc token, lọc dữ liệu và từ chối đề xuất sai mã đơn |
| OIDC | Nhà cung cấp định danh tạm kiểm tra discovery qua TLS, PKCE, phiên đăng nhập, yêu cầu MFA và chặn token thử nghiệm trong chế độ chỉ dùng SSO |
| HTTPS Compose | `tests/https_gate.py` đã qua trên máy phát triển và runner Linux của GitHub Actions, kiểm tra cookie Secure/HttpOnly, phiên, báo cáo, đăng xuất và Prometheus |

Nhà cung cấp AI bên ngoài và IdP của tổ chức chưa được nghiệm thu.

## Giao diện

Các kịch bản Chrome kiểm tra ở kích thước 1440 × 900 và 390 × 844. Nội dung kiểm tra gồm giữ bản nháp khi chuyển tab, đóng tab, kéo khung bằng chuột, điều chỉnh bằng bàn phím, trợ giúp và mở thông báo trên màn hình nhỏ. Tùy chọn ghi nhớ chỉ lưu tên tài khoản.

[Xem ảnh giao diện](README.vi.md#giao-diện-sentinel) · [Phím tắt và thao tác](docs/OPERATIONS.md#làm-việc-với-các-tab)

## Đo tải cục bộ

Lần hồi quy gần nhất gửi 150 yêu cầu đọc có xác thực, dùng 15 luồng và luân phiên gọi tổng quan với thông báo.

| Chỉ số | Giá trị |
| --- | ---: |
| Phản hồi thành công | 150/150 |
| Trung vị p50 | 13,7 ms |
| p95 | 22,5 ms |
| Thông lượng | 1.013,5 yêu cầu/giây |

Phép đo dùng API chạy trực tiếp trên máy phát triển và dữ liệu nhỏ. Chưa đo tải ghi kéo dài, tải hoàn tiền hoặc thời gian phản hồi của mô hình ở quy mô triển khai thực tế.

## Trạng thái CI

Workflow [gateway.yml](.github/workflows/gateway.yml) chạy khi push lên `main`, tạo pull request hoặc khởi chạy thủ công. Kết quả trên runner được công bố tại [GitHub Actions](https://github.com/jtuongdang/agent-governance-gateway/actions).

Tại lần rà soát tài liệu này, [bản chạy 2efbc54](https://github.com/jtuongdang/agent-governance-gateway/actions/runs/52791350508) trên `main` đã qua toàn bộ job `verify`, gồm kiểm thử trên cơ sở dữ liệu tạm và bước kiểm tra HTTPS cùng telemetry. Job triển khai staging không chạy trong lần này.

## Phạm vi chưa nghiệm thu

- Triển khai nhiều replica, chia vùng mạng, lệch đồng hồ và tải dài hạn.
- Khôi phục sau khi mất toàn bộ máy chủ, bao gồm khóa, dữ liệu và mốc đối chứng.
- Kho đối chứng độc lập về quyền quản trị, HSM và mTLS giữa các dịch vụ.
- Đối soát hóa đơn nhà cung cấp AI và xử lý tự động các khoản phí chưa rõ kết quả.
- Thanh toán thật, nhiều tổ chức và thông báo qua email hoặc hệ thống trực vận hành.

Xem [hướng dẫn vận hành](docs/OPERATIONS.md) để biết cách khởi động, quản lý tài khoản và sao lưu.
