# Sentinel · AI Agent Governance Gateway

Sentinel kiểm soát các thao tác do AI agent đề xuất trên đơn hàng. Gateway xác thực người dùng và agent, đánh giá chính sách, yêu cầu phê duyệt khi cần và lưu nhật ký thực thi. Giao diện quản trị cung cấp công cụ xét duyệt, quản lý quyền và theo dõi chi phí mô hình.

Dự án dùng đơn hàng, hồ sơ hoàn tiền và dịch vụ thanh toán giả lập trong phạm vi một tổ chức. Các khoản hoàn được tính bằng VND.

[Hướng dẫn vận hành](docs/OPERATIONS.md) · [Kiến trúc](ARCHITECTURE.md) · [Sơ đồ UML và ERD](docs/UML/README.md) · [Kết quả kiểm thử](VERIFICATION.md)

## Chức năng

| Nhóm | Chức năng hiện có |
| --- | --- |
| Danh tính | Tài khoản có mật khẩu và TOTP, đăng nhập OIDC, quyền theo vai trò và chi nhánh |
| Công cụ nghiệp vụ | Đọc đơn hàng, thêm ghi chú, đề nghị hoàn tiền |
| Chính sách | Điều kiện theo thuộc tính, thứ tự ưu tiên, mô phỏng bản nháp, kiểm tra phiên bản khi ghi |
| Phê duyệt | Một hoặc hai cấp theo ngưỡng hoàn cộng dồn, kiểm tra người duyệt và nội dung đã duyệt |
| Thực thi | Công việc lưu trong PostgreSQL, chống ghi trùng, tra biên nhận sau khi mất phản hồi |
| Giám sát | Truy vết sự kiện, kiểm tra chuỗi nhật ký, hạn mức chi phí, báo cáo và xuất CSV |
| Tích hợp | Python CLI, MCP qua stdio, Ollama và API Chat Completions tương thích |

## Giao diện Sentinel

Giao diện React tổ chức theo cửa sổ công việc, với thanh công cụ, tab và bảng dữ liệu. Ảnh dưới đây chụp từ Chrome bằng dữ liệu thử nghiệm.

[![Hộp duyệt Sentinel với danh sách phiếu và chi tiết khoản hoàn cho đơn ORD-1002](docs/desktop/inbox.png)](docs/desktop/inbox.png)

<details>
<summary><strong>Xem thêm 9 ảnh giao diện</strong></summary>

| Đăng nhập | Trang chủ |
| :---: | :---: |
| [![Đăng nhập bằng tài khoản và mã xác thực](docs/desktop/login.png)](docs/desktop/login.png) | [![Trang chủ và lối tắt theo vai trò](docs/desktop/home.png)](docs/desktop/home.png) |
| **Chính sách** | **Danh tính và phân quyền** |
| [![Ma trận chính sách và trình sửa điều kiện](docs/desktop/policies.png)](docs/desktop/policies.png) | [![Quyền sử dụng công cụ và ngân sách của agent](docs/desktop/directory.png)](docs/desktop/directory.png) |
| **AI Playground** | **Danh mục công cụ** |
| [![Đề xuất đọc đơn hàng và kết quả thực thi](docs/desktop/play.png)](docs/desktop/play.png) | [![Trạng thái và phiên bản công cụ](docs/desktop/registry.png)](docs/desktop/registry.png) |
| **Trace và chi phí** | **Tổng quan vận hành** |
| [![Lượt gọi mô hình và nhật ký sự kiện](docs/desktop/monitor.png)](docs/desktop/monitor.png) | [![Quyết định theo ngày, chi phí và thông báo](docs/dashboard.png)](docs/dashboard.png) |

**Tổng quan trên điện thoại**

<a href="docs/dashboard-mobile.png"><img src="docs/dashboard-mobile.png" width="300" alt="Báo cáo vận hành trên màn hình rộng 390 px"></a>

</details>

## Khởi chạy

Cần Docker Desktop hoặc Docker Engine có Compose từ 2.24.4, Python từ 3.11 và OpenSSL. Chạy các lệnh từ thư mục gốc. Lần đầu khởi động cần kết nối mạng để tải image và package.

### HTTPS

```sh
bash infra/https.sh
```

Mở [Sentinel](https://localhost:8443). Chứng chỉ tự ký được tạo cho localhost nên trình duyệt có thể yêu cầu xác nhận chứng chỉ.

Tài khoản và thông tin đăng ký TOTP nằm trong `.local/enrollment.json`. Chọn bản ghi của tài khoản cần dùng, thêm `seed` vào ứng dụng xác thực rồi đăng nhập bằng tên tài khoản, mật khẩu và mã sáu chữ số. Tệp cấp phát chứa thông tin bí mật, chỉ dùng trên máy cài đặt. Xem [quản lý tài khoản](docs/OPERATIONS.md#tài-khoản-và-phiên).

Dừng dịch vụ, giữ nguyên dữ liệu và khóa cấu hình bằng lệnh sau.

```sh
bash infra/https.sh down
```

### HTTP trên máy phát triển

```sh
bash infra/up.sh
```

Mở [Sentinel](http://127.0.0.1:5178). Gateway lắng nghe tại `http://127.0.0.1:57443`. Bản HTTP và HTTPS dùng volume dữ liệu riêng.

Để thử yêu cầu từ agent, chạy từng lệnh trong terminal.

```sh
bash infra/agent.sh 'Read ORD-1001'
bash infra/agent.sh 'ORD-1001 note: Đã nhận hàng trả'
bash infra/agent.sh 'Refund ORD-1002 300000 cd710278-72e8-4241-a502-4ef5a261b802' --wait 180
```

Lệnh hoàn tiền chờ người vận hành xử lý tối đa 180 giây. Với dữ liệu khởi tạo, ORD-1002 đã hoàn 250.000 ₫. Khoản đề nghị mới 300.000 ₫ làm tổng hoàn đạt 550.000 ₫ và cần phê duyệt.

Đăng nhập bằng tài khoản `financeapprover`, chọn phiếu ORD-1002 và đối chiếu số tiền cùng dữ liệu gốc. Nhấn **Phê duyệt**, nhập lý do rồi xác nhận. Khi thực thi thành công, agent nhận kết quả qua truy vấn trạng thái và số tiền còn có thể hoàn là 650.000 ₫.

Môi trường thử nghiệm cũng hỗ trợ token vận hành. Lệnh sau sao chép token vào clipboard trên macOS.

```sh
python3 infra/issue.py FinanceApprover | pbcopy
```

Ở màn hình đăng nhập, chọn **Dùng token thử nghiệm**, dán token và chọn **Mở console**. Token cần được cấp lại khi hết hiệu lực MFA. Các vai trò khác và cách cấp quyền được mô tả trong [hướng dẫn vận hành](docs/OPERATIONS.md).

Dừng bản HTTP bằng lệnh sau.

```sh
bash infra/down.sh
```

## Kiểm thử

Máy chạy kiểm thử cần Docker, SDK .NET 10.0.x, Node.js 22.12 trở lên hoặc 24, Python từ 3.11, npm, Google Chrome và OpenSSL. Các cổng `5178`, `55432`, `56379`, `57443`, `57444` phải còn trống. Dừng bản demo HTTP trước khi chạy.

```sh
bash infra/check.sh
```

Script biên dịch .NET và React, chạy unit test, kiểm thử HTTP, trình duyệt và MCP. Mỗi lần chạy tạo cơ sở dữ liệu riêng, dùng Redis DB 13 và tự dừng dịch vụ khi kết thúc.

Kiểm thử Ollama cần mô hình Qwen 2.5 1.5B đã được tải và dịch vụ Ollama đang chạy.

```sh
TEST_OLLAMA=1 bash infra/check.sh
```

Xem [phạm vi và kết quả kiểm thử](VERIFICATION.md). [GitHub Actions](https://github.com/jtuongdang/agent-governance-gateway/actions) hiển thị kết quả chạy trên runner.

## Mã nguồn và API

| Thành phần | Trách nhiệm |
| --- | --- |
| [Gateway.Domain](gateway-api/src/Gateway.Domain) | Quy tắc nghiệp vụ, điều kiện chính sách, chuẩn hóa JSON và trạng thái chi phí |
| [Gateway.Application](gateway-api/src/Gateway.Application) | Lệnh, truy vấn và giao diện kết nối nhà cung cấp |
| [Gateway.Infrastructure](gateway-api/src/Gateway.Infrastructure) | PostgreSQL, Redis, xác thực, phê duyệt, thực thi và nhật ký |
| [Gateway.Api](gateway-api/src/Gateway.Api) | HTTP, phiên đăng nhập, quản trị và tiến trình nền |
| [mock-downstream-api](mock-downstream-api/Program.cs) | Đơn hàng, hoàn tiền, ghi chú và biên nhận giả lập |
| [agent-runtime](agent-runtime/src/agent_runtime) | CLI, MCP, lọc dữ liệu đầu vào và theo dõi kết quả |
| [ops-console](ops-console/src) | Giao diện quản trị React và TypeScript |
| [tests](tests/check.py) | Kiểm thử tích hợp trên dịch vụ và cơ sở dữ liệu tạm |

Hợp đồng API được lưu trong [Gateway API](contracts/gateway.openapi.yaml), [Console API](contracts/console.openapi.yaml) và [Orders API](contracts/orders.openapi.yaml).

## Cấu hình mô hình

Mặc định, nhà cung cấp giả lập tạo đề xuất công cụ theo mẫu câu lệnh và không gửi dữ liệu ra ngoài. Hai tuyến `cheap_fast` và `reasoning` có cấu hình độc lập.

Sentinel hỗ trợ Ollama cục bộ, API Chat Completions tương thích và adapter HTTP riêng. Xem [cấu hình mô hình](docs/OPERATIONS.md#mô-hình-và-công-cụ) để chọn backend, tên mô hình và đơn giá.

## Phạm vi sử dụng

Bản hiện tại phục vụ phát triển và thử nghiệm. Dữ liệu mẫu chỉ có ba công cụ nghiệp vụ, một tổ chức và các vai trò cố định. Triển khai nhiều replica, đối soát hóa đơn nhà cung cấp, khôi phục sau mất máy chủ và tích hợp thanh toán thật chưa được nghiệm thu.

Các tệp `infra/.env` và thư mục `.local/` chứa khóa, tài khoản cấp phát và mốc đối chứng. Giữ chúng cùng dữ liệu qua các lần khởi động. Thay khóa khi giữ nguyên cơ sở dữ liệu có thể làm thông tin xác thực hoặc dữ liệu đã ký mất hiệu lực.

Mã nguồn sử dụng giấy phép [PolyForm Noncommercial 1.0.0](LICENSE).
