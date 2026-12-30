# Sentinel · Hướng dẫn vận hành

Tài liệu dành cho người cài đặt và quản trị môi trường thử nghiệm. Các lệnh chạy từ thư mục gốc của repository.

## Khởi động và dừng dịch vụ

| Môi trường | Khởi động | Truy cập | Dừng |
| --- | --- | --- | --- |
| HTTPS | `bash infra/https.sh` | [localhost:8443](https://localhost:8443) | `bash infra/https.sh down` |
| HTTP trên máy phát triển | `bash infra/up.sh` | [127.0.0.1:5178](http://127.0.0.1:5178) | `bash infra/down.sh` |

Bản HTTPS dùng project Compose `agg-https`. Bản HTTP dùng `agg-lab`. Hai project có volume dữ liệu và thư mục đối chứng riêng.

Lần cài đặt đầu tạo khóa cấu hình trong `infra/.env`, khóa ký trong `.local/` và thông tin cấp phát tài khoản trong `.local/enrollment.json`. Giữ các tệp này qua các lần khởi động. Hai môi trường trên cùng checkout dùng chung khóa và tài khoản cấp phát. Dùng checkout cùng bộ khóa riêng khi cần môi trường độc lập.

## Tài khoản và phiên

Mỗi bản ghi trong `.local/enrollment.json` có tên đăng nhập, mật khẩu ngẫu nhiên và `seed` TOTP. Thêm seed vào ứng dụng xác thực hỗ trợ mã sáu chữ số, chu kỳ 30 giây, rồi đăng nhập bằng cả mật khẩu lẫn mã xác thực.

Tệp cấp phát chứa bí mật và không được đưa vào Git. Chỉ cấp bản ghi của người nhận qua kênh quản lý tài khoản. Tạo lại tệp không đặt lại mật khẩu của tài khoản đã tồn tại trong cơ sở dữ liệu.

| Tài khoản mẫu | Vai trò | Công việc |
| --- | --- | --- |
| `securityadmin` | SecurityAdmin | Tạo tài khoản, gán vai trò và chi nhánh, quản lý agent, khóa và hạn mức |
| `manager` | Manager | Thử mô hình, đọc đơn, thêm ghi chú và đề nghị hoàn tiền |
| `support` | Support | Thử mô hình, đọc đơn và thêm ghi chú |
| `financeapprover` | FinanceApprover | Xét duyệt cấp đầu trong chi nhánh |
| `financelead` | FinanceLead | Xét duyệt cấp cuối với khoản cần hai người duyệt |
| `policyadmin` | PolicyAdmin | Sửa chính sách và bật hoặc tắt công cụ đã tích hợp |
| `auditor` | Auditor | Xem truy vết, chi phí và kiểm tra sổ nhật ký |

Các vai trò và quyền được định nghĩa trong [infra/users.json](../infra/users.json). Màn hình Danh tính gán vai trò có sẵn. Hệ thống kiểm tra quyền phía máy chủ cho từng thao tác.

Cookie HttpOnly chứa mã phiên ngẫu nhiên. Phiên lưu trong Redis có thời hạn 30 phút. Các thao tác cần MFA mới yêu cầu xác thực trong vòng năm phút. Khi quá thời gian này, đăng nhập lại trước khi thao tác. Thay đổi phiên bản quyền của tài khoản làm phiên cũ mất hiệu lực.

Mật khẩu, seed và khóa agent mới cấp qua giao diện chỉ hiện một lần. Nếu mất khóa agent, dùng chức năng thay khóa. Agent `playground` dành riêng cho phiên tương tác trong giao diện.

## Làm việc với các tab

Sau khi đăng nhập, Sentinel mở phân hệ đầu tiên mà tài khoản được cấp quyền. Thanh công cụ phía trên mở phân hệ. Thanh tab phía dưới chuyển giữa các cửa sổ đang mở và giữ bản nháp trong phiên.

Đóng tab, tải lại trang hoặc đăng xuất sẽ xóa thay đổi chưa lưu. Tùy chọn **Ghi nhớ tài khoản** chỉ lưu tên đăng nhập trong trình duyệt. Bỏ chọn để xóa tên đã lưu.

Trong Hộp duyệt, Chính sách và Trace & FinOps, kéo thanh ngăn giữa danh sách với chi tiết để đổi độ rộng. Nhấp đúp để đặt lại. Có thể chọn thanh ngăn bằng Tab, dùng phím trái hoặc phải để chỉnh và Enter để đặt lại.

| Phím | Thao tác |
| --- | --- |
| F1 | Mở trợ giúp |
| Alt + 1 đến 8 | Mở phân hệ theo thứ tự trên thanh công cụ |
| Ctrl + PgUp hoặc PgDn | Chuyển tab |
| Ctrl + F4 | Đóng tab hiện tại |
| J hoặc K | Chuyển phiếu trong Hộp duyệt |
| A hoặc R | Mở hộp phê duyệt hoặc từ chối |
| Ctrl hoặc ⌘ + Enter | Gửi quyết định sau khi nhập lý do trong hộp xác nhận |

Một số phím có thể do trình duyệt hoặc hệ điều hành xử lý. Khi đó dùng nút tương ứng trên giao diện.

[Xem bộ ảnh giao diện](../README.vi.md#giao-diện-sentinel).

## Mô hình và công cụ

Hai tuyến `cheap_fast` và `reasoning` cấu hình độc lập bằng các biến có tiền tố `FAST_` và `REASON_`.

| Cấu hình | Ý nghĩa |
| --- | --- |
| `*_BACKEND` | `mock`, `ollama`, `compatible` hoặc `adapter` |
| `*_MODEL` | Tên mô hình của tuyến |
| `*_INPUT_RATE` | Đơn giá đầu vào, micro-USD trên 1.000 token |
| `*_OUTPUT_RATE` | Đơn giá đầu ra, micro-USD trên 1.000 token |

Mặc định cả hai tuyến dùng `mock`. Backend này sinh đề xuất theo mẫu câu lệnh và không gửi prompt ra ngoài.

### Ollama

Khởi động Ollama, tải mô hình rồi chạy bản HTTP với tuyến suy luận trỏ tới Ollama.

```sh
ollama pull qwen2.5:1.5b
REASON_BACKEND=ollama REASON_MODEL=qwen2.5:1.5b bash infra/up.sh
```

Trong Playground, chọn **Suy luận**, gửi `Read order ORD-1001` và kiểm tra mã đơn trước khi xác nhận. Mỗi yêu cầu tạo một trace riêng.

Gateway dùng địa chỉ loopback khi chạy trực tiếp và `host.docker.internal` khi chạy Compose trên Docker Desktop. Chi phí gọi Ollama được ghi là 0 USD, không bao gồm điện và hạ tầng chạy mô hình.

### API Chat Completions

Backend `compatible` cần `CHAT_URL` là URL HTTPS đầy đủ, `CHAT_SECRET`, tên mô hình và đơn giá cho từng tuyến. Nhà cung cấp phải hỗ trợ `response_format=json_object`, `max_tokens` và các trường phản hồi `id`, `choices`, `usage`.

Giới hạn đầu vào được ước lượng từ số byte. Trước khi dùng nhà cung cấp mới, kiểm tra cách tính token và phí với hợp đồng của nhà cung cấp. Yêu cầu mất phản hồi được giữ ở trạng thái chưa rõ kết quả, không tự gửi lại để tạo lượt tính phí mới.

Backend `adapter` dùng hợp đồng HTTP riêng trong [Provider.cs](../gateway-api/src/Gateway.Infrastructure/Provider.cs). Không trỏ adapter này tới API Chat Completions nếu chưa có lớp chuyển đổi hợp đồng.

### Đề xuất và thực thi

Trong Playground, mô hình chỉ tạo đề xuất. Khi người dùng nhấn **Xác nhận thao tác**, giao diện gửi trace và mã lượt gọi. Gateway lấy đề xuất đã lưu, kiểm tra chủ sở hữu, thời hạn và quyền trước khi xử lý. Bước xác nhận không nhận tham số thay thế từ trình duyệt.

Danh mục công cụ cho phép bật hoặc tắt ba công cụ đã tích hợp. Thay đổi trạng thái tăng epoch của công cụ. Tích hợp công cụ mới cần bổ sung schema, quyền và adapter nghiệp vụ trong mã nguồn.

### MCP qua stdio

```sh
python3 -m venv .local/mcp
.local/mcp/bin/python -m pip install './agent-runtime[mcp]'
```

Cấu hình MCP host khởi chạy `.local/mcp/bin/agg-mcp`. Host cấp `AGENT_ID`, `AGENT_KEY`, `USER_JWT` và `GATEWAY_URL` qua biến môi trường.

Server cung cấp `order_read`, `order_note`, `order_refund` và `operation_status`. Lệnh ghi cần UUID `request_id` do client cấp. Giữ nguyên mã yêu cầu khi xử lý lại cùng ý định và dùng `trace_id` với `operation_id` từ kết quả để theo dõi.

JWT phải được cấp đúng người dùng và agent. MCP host chỉ cần thông tin gọi Gateway, không cần khóa ký hay quyền truy cập cơ sở dữ liệu.

## Chính sách và phê duyệt

Với chính sách mẫu, tổng hoàn của một đơn vượt 500.000 ₫ cần xét duyệt. Khi tổng vượt 1.000.000 ₫, FinanceApprover duyệt cấp đầu và FinanceLead duyệt cấp cuối. Hai người duyệt phải khác nhau và độc lập với người yêu cầu.

Sau cấp đầu, Gateway chưa tạo công việc thanh toán. Quyền, phiên bản đơn và nội dung đã duyệt được kiểm tra lại trước khi thực thi. Phiếu đã từ chối hoặc hết hạn không được mở lại.

Để thử hai cấp duyệt với dữ liệu mới, gửi yêu cầu sau.

```sh
bash infra/agent.sh 'Refund ORD-1009 1100000 cd710278-72e8-4241-a502-4ef5a261b807' --wait 180
```

Trong Chính sách, mở **Mô phỏng trước khi lưu** để đánh giá bản nháp cùng các quy tắc đang bật trên một đơn mẫu. Mô phỏng không lưu chính sách, cấp phiếu hoặc thực thi thao tác.

Khi cùng một phiên bản agent nhận năm quyết định `DENY` trong năm phút, hệ thống khóa agent và ghi sự kiện `AGENT_SUSPENDED`. SecurityAdmin xem sự kiện trong **Danh tính → AI Agent**, điều tra rồi bật lại nếu phù hợp. Nút **Dừng khẩn cấp** khóa agent ngay. Với lệnh đã gửi, cần tra biên nhận để xác định kết quả trước khi tạo yêu cầu mới.

## Báo cáo và thông báo

Auditor mở **Tổng quan** để chọn kỳ một, bảy hoặc 30 ngày theo UTC. Biểu đồ đếm quyết định tại thời điểm đánh giá chính sách. Các yêu cầu được duyệt về sau vẫn thuộc nhóm quyết định ban đầu.

Số phiếu chờ duyệt và công việc đối soát phản ánh thời điểm xem. Báo cáo tách khoản đã chi với khoản đang giữ. CSV tổng hợp theo agent, nhà cung cấp và mô hình, kèm số lượt gọi, số lần bị chặn và số tiền tính bằng micro-USD.

Thông báo hiển thị 50 sự kiện gần nhất thuộc nhóm cảnh báo, phiếu mới và hết hạn. Giao diện cập nhật mỗi 30 giây. Trạng thái đã đọc thuộc từng người dùng, lưu trong Redis 30 ngày. Dùng mã truy vết để mở chi tiết trong Trace & FinOps.

## HTTPS và giám sát

Sau khi khởi động bản HTTPS, kiểm tra dịch vụ bằng các lệnh sau.

```sh
curl --cacert .local/tls/fullchain.pem https://localhost:8443/health
python3 tests/https_gate.py
```

Bài kiểm tra HTTPS dùng chứng chỉ localhost do script tạo và tài khoản khởi tạo. Xem [kết quả nghiệm thu](../VERIFICATION.md#trạng-thái-ci) để đối chiếu với trạng thái CI.

Nginx nhận kết nối TLS trên loopback 8443. Prometheus lắng nghe tại [127.0.0.1:59090](http://127.0.0.1:59090) và dùng khóa riêng để đọc `/metrics`. Truy vấn `up{job="sentinel"}` kiểm tra khả năng thu thập dữ liệu, còn `sum(rate(http_requests_received_total[5m]))` xem lưu lượng yêu cầu.

Bản HTTPS không công bố cổng PostgreSQL, Redis, Gateway hoặc dịch vụ đơn hàng ra máy chủ. Các dịch vụ giao tiếp HTTP trong mạng Compose. Chưa cấu hình mTLS nội bộ.

Chứng chỉ tự ký dành cho localhost được cấp lại khi thời hạn còn dưới một giờ lúc khởi động script. Để dùng chứng chỉ riêng, đặt `TLS_DIR` tới thư mục chứa `fullchain.pem` và `privkey.pem`, đồng thời đặt `PUBLIC_ORIGIN` khớp origin của chứng chỉ.

## Chuyển sang SSO

1. Đặt `OIDC_AUTHORITY`, `OIDC_CLIENT_ID`, `OIDC_CLIENT_SECRET` và `PUBLIC_ORIGIN` trong môi trường khởi động Compose. Issuer và origin phải dùng HTTPS. Đăng ký callback `/v1/auth/callback` tại IdP.
2. Dùng SecurityAdmin tạo tài khoản gắn với subject cố định từ IdP, bao gồm tài khoản quản trị. Kiểm tra đăng nhập và phân quyền trước khi tắt đăng nhập cục bộ.
3. Đặt `SSO_ONLY=yes` rồi khởi động lại. Chế độ này tắt mật khẩu cục bộ và token vận hành thử nghiệm.
4. Nếu agent dùng JWT từ issuer riêng, cấu hình `ACCESS_ISSUER`, `ACCESS_KID` và khóa công khai tương ứng được mount tại `/config/issuer.pub`.

Luồng đăng nhập dùng authorization code và PKCE. IdP phải cung cấp `amr` chứa `mfa` và `auth_time` trong vòng năm phút. Quyền nghiệp vụ được lấy từ tài khoản hiện hành trong Gateway.

Nếu dùng CA nội bộ, Gateway hỗ trợ `OIDC_CA_FILE`. Khi chạy Compose, cần bổ sung cả biến môi trường lẫn volume mount cho tệp CA trong cấu hình triển khai.

## Triển khai từ GitHub Actions

Workflow [gateway.yml](../.github/workflows/gateway.yml) chạy kiểm thử khi push lên `main` hoặc tạo pull request. Job triển khai staging chỉ chạy khi khởi chạy thủ công, bật `deploy` trên nhánh `main` và job kiểm thử đã thành công.

Runner staging cần nhãn `sentinel-staging`, môi trường GitHub `staging`, Docker, Python, OpenSSL và thư mục `/opt/sentinel` đã khởi tạo khóa cùng cấu hình. Job chép bản mã đã kiểm thử vào thư mục này và chạy `infra/https.sh`. Sao lưu trước khi nâng cấp.

Trong bản HTTPS, Gateway chạy bằng UID và GID của người chạy `infra/https.sh`, không có capability nào. Người dùng đó phải sở hữu `.local/service.pem` và `.local/https-witness`. Đặt `GATEWAY_USER=uid:gid` nếu hai đường dẫn này thuộc người dùng khác.

## Sao lưu và phục hồi

Bước khởi tạo hiện tại tạo bảng tài khoản, thêm cột xét duyệt và cập nhật trigger trong giao dịch. Dự án chưa có bộ migration quản lý đầy đủ việc nâng cấp giữa các phiên bản.

Để sao lưu nhất quán, dừng nguồn yêu cầu mới, đợi các công việc đang gửi hoàn tất rồi dừng dịch vụ ghi. Ví dụ dưới đây dành cho project HTTPS.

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

Lưu bản sao dữ liệu ở nơi được mã hóa và tách quyền truy cập. Sao lưu cấu hình bí mật cùng bộ khóa theo quy trình riêng.

Khi phục hồi, tạo cơ sở dữ liệu trống với các role tương ứng rồi chạy `pg_restore --exit-on-error`. Trước khi mở lại nguồn yêu cầu, kiểm tra đầu sổ, số dư, biên nhận, mốc đối chứng, khóa ký và các thao tác chưa rõ kết quả. Thu hồi các phiên Redis cũ.

Bộ kiểm thử đã phục hồi hai cơ sở dữ liệu tạm và đối chiếu dữ liệu. Chưa diễn tập khôi phục toàn bộ máy chủ. Không dùng bản sao lưu để ghi đè cơ sở dữ liệu đang hoạt động.
