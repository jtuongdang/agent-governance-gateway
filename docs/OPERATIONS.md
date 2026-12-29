# Sentinel · Vận hành từ Phase 6

## Tài khoản và phiên

Chạy `bash infra/up.sh`. Mở [console local](http://127.0.0.1:5178). Khi cài mới, script tạo mật khẩu ngẫu nhiên và mã khởi tạo TOTP theo từng tài khoản trong `.local/enrollment.json`. Tệp này chỉ được mount vào tiến trình khởi tạo. Đọc riêng bản ghi cần cấp trên thiết bị tin cậy. Nhập seed vào ứng dụng xác thực TOTP (6 chữ số, 30 giây). Không gửi tệp hoặc đưa vào Git. Phân phối riêng hai yếu tố và xóa bản sao cấp phát sau khi lưu an toàn. Việc tạo lại tệp không đặt lại mật khẩu của tài khoản đã tồn tại.

| Tài khoản lab | Công việc |
| --- | --- |
| securityadmin | Tạo tài khoản, gán vai trò và chi nhánh, cấp khóa agent, chỉnh công cụ, ngân sách, trạng thái |
| manager, support | Thử mô hình và đề xuất thao tác trong Playground |
| financeapprover | Xét phiếu trong chi nhánh |
| policyadmin | Quản lý chính sách và bật tắt công cụ đã tích hợp |
| auditor | Theo dõi truy vết, chi phí và sổ kiểm toán |

Cookie HttpOnly lưu mã phiên ngẫu nhiên. Redis giữ phiên 30 phút. Sau 5 phút, đăng nhập lại để thực hiện thao tác cần MFA mới. Thay đổi tài khoản làm mất hiệu lực các phiên mang phiên bản cũ. Vai trò được định nghĩa trong [danh sách vai trò](../infra/users.json). Không thể tự sửa quyền qua màn hình Danh tính. Mật khẩu, seed và khóa agent được cấp qua console chỉ hiện một lần. Nếu mất khóa agent, dùng chức năng thay khóa. Agent nội bộ `playground` chỉ dùng được qua console.

Để dùng OpenID Connect, đặt `OIDC_AUTHORITY` (issuer HTTPS), `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET`, `PUBLIC_ORIGIN` (origin HTTPS, không kèm path). Đăng ký callback `/v1/auth/callback` tại IdP. Cấp tài khoản bằng subject cố định của người dùng qua Danh tính trước khi tắt đăng nhập lab. Luồng authorization code có PKCE yêu cầu claim `amr` chứa `mfa` và `auth_time` trong 5 phút. Quyền lấy từ tài khoản trong Gateway.

## Làm việc với các tab

Ảnh chụp từ Chrome với dữ liệu lab

[Đăng nhập](desktop/login.png) · [Trang chủ](desktop/home.png) · [Hộp duyệt](desktop/inbox.png) · [Chính sách](desktop/policies.png) · [Trace và chi phí](desktop/monitor.png) · [Danh tính](desktop/directory.png) · [Playground](desktop/play.png) · [Công cụ](desktop/registry.png) · [Tổng quan](dashboard.png)

Sau khi đăng nhập, Sentinel mở phân hệ đầu tiên theo quyền. Bấm **Trang chủ** để xem các lối tắt của vai trò hiện tại. Dùng thanh công cụ phía trên để mở phân hệ, thanh tab phía dưới để quay lại bản nháp. Đóng tab, đăng xuất hoặc tải lại trang sẽ xóa thay đổi chưa lưu.

Trong Hộp duyệt, Chính sách và Trace & FinOps, kéo thanh dọc giữa danh sách và chi tiết để đổi độ rộng. Nhấp đúp để đặt lại. Có thể dùng Tab để chọn thanh dọc, phím trái hoặc phải để điều chỉnh và Enter để đặt lại.

**Ghi nhớ tài khoản** lưu tên đăng nhập trong trình duyệt. Bỏ chọn để xóa tên đã lưu. Trong lab, chọn **Dùng token thử nghiệm** để mở biểu mẫu dành cho token vận hành.

| Phím | Thao tác |
| --- | --- |
| F1 | Xem trợ giúp |
| Alt + 1 đến 8 | Mở phân hệ theo vị trí trên thanh công cụ desktop |
| Ctrl + PgUp hoặc PgDn | Chuyển tab |
| Ctrl + F4 | Đóng tab công việc |
| J hoặc K | Di chuyển giữa các phiếu |
| A hoặc R | Mở hộp phê duyệt hoặc từ chối |
| Ctrl hoặc ⌘ + Enter | Gửi quyết định trong hộp xác nhận sau khi nhập lý do |

Trình duyệt hoặc hệ điều hành có thể giữ một số phím tắt. Các nút trên màn hình vẫn dùng được.

## Mô hình và công cụ

Các nhóm biến `FAST_*` và `REASON_*` độc lập. Cấu hình qua môi trường khởi động Compose. Mặc định cả hai là `mock`. Để chạy mô hình cục bộ, khởi động Ollama, tải mô hình rồi chạy

```sh
ollama pull qwen2.5:1.5b
REASON_BACKEND=ollama REASON_MODEL=qwen2.5:1.5b bash infra/up.sh
```

Chọn **Suy luận** trong Playground, gửi `Read order ORD-1001` và kiểm tra mã đơn trước khi xác nhận. Chi phí Ollama ghi 0 USD vì không có hóa đơn nhà cung cấp. Đây không phải ước tính điện hay chi phí hạ tầng. Gateway dùng địa chỉ loopback khi chạy trực tiếp hoặc host.docker.internal khi chạy Compose trên Docker Desktop. Không công khai cổng Ollama.

Backend `compatible` cần `CHAT_URL` HTTPS đầy đủ đến API Chat Completions, `CHAT_SECRET`, `*_MODEL`, `*_INPUT_RATE` và `*_OUTPUT_RATE` tính bằng micro-USD trên 1.000 token. Adapter cần hỗ trợ JSON object, max_tokens, id, choices và usage. Kiểm tra điều khoản dữ liệu và giá với nhà cung cấp trước khi bật. Giới hạn đầu vào dựa trên ước lượng byte, không thay thế trần chi phí phía nhà cung cấp. Giữ backend `adapter` cho hợp đồng HTTP cũ. Không tự gửi lại yêu cầu khi mất phản hồi.

Mỗi lượt Playground tạo một trace. Xác nhận chỉ truyền trace và mã lượt gọi. Gateway đọc đề xuất đã lưu, đối chiếu người dùng, agent và thời hạn. Người dùng không được sửa tham số đã đề xuất trong bước này. Tool Registry cho bật/tắt ba công cụ có sẵn, đổi trạng thái làm tăng epoch. Thêm endpoint mới cần triển khai schema và adapter nghiệp vụ.

### MCP qua stdio

```sh
python3 -m venv .local/mcp
.local/mcp/bin/python -m pip install './agent-runtime[mcp]'
```

Cấu hình MCP host chạy `.local/mcp/bin/agg-mcp` với `AGENT_ID`, `AGENT_KEY`, `USER_JWT`, `GATEWAY_URL` do host cấp qua môi trường. Cấp đúng quyền tối thiểu. Server cung cấp order_read, order_note, order_refund và operation_status. Lệnh ghi cần UUID request_id do client cấp. Dùng trace_id và operation_id từ kết quả để theo dõi. Không tạo lại yêu cầu ghi khi chưa biết kết quả. Cấp JWT cho đúng người và đúng agent. Không cấp PEM hoặc quyền DB cho MCP host.

## Kiểm soát rủi ro

- Khoản hoàn cộng dồn trên 500.000 ₫ cần xét duyệt theo chính sách mẫu. Khi tổng vượt 1.000.000 ₫, FinanceApprover duyệt cấp 1, FinanceLead duyệt cấp 2. Cả hai phải độc lập với người yêu cầu và vẫn có quyền tại thời điểm thực thi. Hết hạn hoặc từ chối kết thúc yêu cầu. Không có công việc thanh toán sau cấp 1. Để thử với dữ liệu mới, yêu cầu `Refund ORD-1009 1100000 cd710278-72e8-4241-a502-4ef5a261b807`.
- Trong màn hình Chính sách, mở **Mô phỏng trước khi lưu** để so bản nháp với các quy tắc đang bật cho một đơn mẫu. API mô phỏng sử dụng cùng bộ kiểm tra chính sách, bỏ qua quá trình cấp phiếu và thực thi.
- Khi một phiên bản agent nhận 5 quyết định DENY trong vòng 5 phút, hệ thống khóa agent và ghi AGENT_SUSPENDED. Đây là luật theo ngưỡng cố định, có thể khóa cả agent dùng chung. SecurityAdmin kiểm tra sự kiện ở **Danh tính → AI Agent**, điều tra rồi bật lại qua biểu mẫu. Nút dừng khẩn cấp khóa agent mà không cần chờ đủ số lần. Lệnh đã gửi tới hệ thống đích có thể đã phát sinh hiệu ứng. Luôn kiểm tra biên nhận trước khi khởi tạo yêu cầu mới.


## Báo cáo và thông báo

Đăng nhập Auditor, chọn **Tổng quan**. Chọn kỳ 1, 7 hoặc 30 ngày theo UTC. Ba loại quyết định trên biểu đồ tính tại lúc đánh giá chính sách, kể cả yêu cầu đã được duyệt sau đó. Số phiếu đang chờ duyệt và công việc đang đối soát là số tồn tại thời điểm xem. Khoản chi thực tế và khoản đang giữ tách riêng. CSV gồm các nhóm agent, provider, mô hình, số yêu cầu, số bị chặn và số tiền theo micro-USD.

Thông báo lấy từ 50 sự kiện mới nhất thuộc nhóm cảnh báo, phiếu mới và hết hạn, cập nhật mỗi 30 giây. Dấu đã đọc thuộc từng người dùng, lưu trong Redis 30 ngày. Mã truy vết dùng để xem chi tiết trong Trace & FinOps. Không gửi dữ liệu qua email hoặc dịch vụ nhắn tin.


## Triển khai và kiểm tra

```sh
bash infra/https.sh
curl --cacert .local/tls/fullchain.pem https://localhost:8443/health
python3 tests/https_gate.py
bash infra/https.sh down
```

Bản HTTPS dùng project Compose `agg-https`. Nginx nhận kết nối TLS trên loopback 8443, Prometheus lắng nghe trên loopback 59090. Không mở cổng PostgreSQL, Redis, API hoặc dịch vụ đơn hàng ra máy chủ. Prometheus dùng khóa riêng để đọc `/metrics`. Trong [Prometheus](http://127.0.0.1:59090), truy vấn `up{job="sentinel"}` và `sum(rate(http_requests_received_total[5m]))` để kiểm tra tình trạng và lưu lượng. Các dịch vụ giao tiếp HTTP trong mạng riêng Compose. Cấu hình này chưa cấp mTLS nội bộ.

Chứng chỉ thử nghiệm chỉ áp dụng cho localhost, tự cấp lại khi sắp hết hạn. Trình duyệt có thể cảnh báo chứng chỉ. Để dùng chứng chỉ đã được tin cậy, đặt `TLS_DIR` là đường dẫn tuyệt đối chứa `fullchain.pem` và `privkey.pem`, đồng thời đặt `PUBLIC_ORIGIN` khớp chứng chỉ. Không nhập khóa riêng hoặc token lên Git. Giữ quyền truy cập máy chủ, Docker và thư mục .local ở phạm vi người vận hành.

### Chuyển sang SSO

1. Thiết lập OIDC trên giao diện HTTPS giới hạn nội bộ và khởi động lại. Nếu dùng CA nội bộ, mount tệp PEM cho Gateway và đặt `OIDC_CA_FILE` trong môi trường container.
2. Dùng SecurityAdmin để tạo tài khoản liên kết subject IdP, bao gồm ít nhất một quản trị viên. Kiểm tra đăng nhập và phân quyền trước khi tắt đăng nhập local.
3. Đặt `SSO_ONLY=yes` trong môi trường khởi động. Chế độ này tắt mật khẩu local và bearer token vận hành. JWT ủy quyền agent bị chặn trừ khi cấu hình `ACCESS_ISSUER` riêng, `ACCESS_KID` và mount public key tương ứng tại /config/issuer.pub. Không dùng khóa phát token lab cho dịch vụ thật. Issuer phải cung cấp các claim mà Identity kiểm tra.
4. CI trong [gateway.yml](../.github/workflows/gateway.yml) chạy khi push main, tạo PR hoặc khởi chạy thủ công. Job triển khai staging chỉ chạy khi chọn deploy trên main, dùng runner riêng nhãn sentinel-staging và môi trường staging. Runner phải có Docker, Python, OpenSSL, thư mục /opt/sentinel đã khởi tạo cùng khóa, dữ liệu và biến môi trường riêng. Luôn sao lưu trước nâng cấp. Không kết nối ứng dụng thử nghiệm này với thanh toán thật.

### Dữ liệu và khôi phục

Bước init tạo bảng accounts, thêm các cột reviewer vào approval_tickets và thay trigger trong giao dịch. Đây là nâng cấp cộng thêm cho lược đồ MVP. Dữ liệu demo HTTP và HTTPS dùng hai bộ volume và mốc đối chứng khác nhau. Tránh chạy hai bản với cùng thư mục đối chứng. Khóa cấu hình và tài khoản khởi tạo mặc định dùng chung trên một checkout. Tách checkout và bộ khóa cho môi trường độc lập.

Trước khi sao lưu nhất quán, tạm ngừng nguồn yêu cầu, đợi xử lý xong các công việc đang gửi và dừng các dịch vụ ghi dữ liệu. Ví dụ cho project HTTPS

```sh
umask 077
dir=".local/backup-$(date +%Y%m%d-%H%M%S)"
mkdir "$dir"
bash infra/https.sh stop ops-console gateway-api mock-downstream-api
for db in governance business; do
  bash infra/https.sh exec -T postgres pg_dump -U postgres -Fc "$db" > "$dir/$db.dump"
done
cp -R .local/https-witness "$dir/"
bash infra/https.sh
```

Giữ bản sao được mã hóa ở nơi tách quyền và sao lưu riêng cấu hình bí mật. Khi phục hồi, tạo DB trống với các role tương ứng, dùng `pg_restore --exit-on-error` rồi kiểm tra đầu sổ, số dư, biên nhận, mốc đối chứng, khóa ký và các yêu cầu chưa rõ kết quả trước khi mở lại. Không chép đè lên DB đang hoạt động. Phiên Redis cũ cần bị thu hồi. Bài thử tự động phục hồi hai DB tạm và so sánh dữ liệu, chưa thực hiện diễn tập mất toàn bộ máy chủ.
