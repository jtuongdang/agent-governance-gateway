# AI Agent Governance Gateway

Gateway kiểm soát thao tác của AI Agent trên đơn hàng VND giả lập. Sentinel cung cấp tài khoản TOTP hoặc SSO, phân quyền, Playground, xét duyệt một hoặc hai cấp, kiểm toán và theo dõi chi phí. Đây là môi trường thử nghiệm một tổ chức.

[Giao diện Sentinel](docs/OPERATIONS.md#làm-việc-với-các-tab) · [Hướng dẫn vận hành](docs/OPERATIONS.md) · [API Console](contracts/console.openapi.yaml) · [Kết quả kiểm thử](VERIFICATION.md)

[Kiến trúc hệ thống](ARCHITECTURE.md) · [Sơ đồ UML và ERD](docs/UML/README.md) · [API Gateway](contracts/gateway.openapi.yaml) · [API nội bộ](contracts/orders.openapi.yaml)

## Giao diện Sentinel

Bản xem trước giao diện desktop với dữ liệu giả lập. Trong hộp duyệt, người vận hành có thể đối chiếu số tiền đã thu, đã hoàn và số dư sau giao dịch trước khi ra quyết định.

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

## Chạy bản HTTPS

Cần Docker Compose v2.24.4 trở lên, Python 3.11+, OpenSSL và Docker đang chạy. Từ thư mục gốc chạy `bash infra/https.sh` để mở [Sentinel qua HTTPS](https://localhost:8443). Bản local dùng chứng chỉ tự ký. Tài khoản khởi tạo và mã TOTP nằm trong `.local/enrollment.json`. Xem [cách cấp tài khoản và cấu hình nhà cung cấp AI](docs/OPERATIONS.md). Dừng bằng `bash infra/https.sh down`. Bản HTTPS dùng volume riêng với bản demo HTTP.

## Chạy demo HTTP trên macOS ARM64

Cần Docker Desktop đang chạy, Docker Compose v2, Python 3.11 trở lên và OpenSSL. Chạy lệnh từ thư mục gốc repo. Lần đầu cần mạng để tải image và package.

```sh
bash infra/up.sh
```

Mở [Sentinel](http://127.0.0.1:5178). Script khởi tạo khóa cục bộ, PostgreSQL 16, Redis 7, mock đơn hàng, Gateway .NET 10 và console React. Dịch vụ phát token thử nghiệm chạy bằng CLI riêng. Không gửi khóa ký hoặc mật khẩu DB cho agent.

1. Chạy một trong các lệnh sau để đọc đơn, ghi chú và đề nghị hoàn. Chạy từng lệnh riêng. Lệnh cuối đợi tối đa 3 phút để người vận hành xử lý phiếu.

   ```sh
   bash infra/agent.sh 'Read ORD-1001'
   bash infra/agent.sh 'ORD-1001 note: Đã nhận hàng trả'
   bash infra/agent.sh 'Refund ORD-1002 300000 cd710278-72e8-4241-a502-4ef5a261b802' --wait 180
   ```

2. Trong terminal thứ hai, tạo token phê duyệt và chọn **Dùng token thử nghiệm** ở màn hình đăng nhập, dán token và chọn **Mở console**. Lệnh dùng clipboard của macOS. Chỉ sử dụng token lab trên máy cá nhân.

   ```sh
   python3 infra/issue.py FinanceApprover | pbcopy
   ```

3. Chọn phiếu ORD-1002. Đơn đã hoàn 250.000 ₫, đề nghị mới 300.000 ₫, cộng dồn 550.000 ₫ nên phải duyệt. Kiểm tra JSON và số tiền. Nhấn A, ghi lý do rồi ⌘+Enter. Nhấn R để mở hộp từ chối. Phí và số dư chỉ thay đổi ở hệ thống giả lập.
4. Agent nhận kết quả qua polling. Sau khi duyệt thành công, số tiền còn có thể hoàn là 650.000 ₫. Một case_id thành công chỉ được ghi một lần. Với dữ liệu ban đầu, có thể thử thêm `Refund ORD-1001 600000 cd710278-72e8-4241-a502-4ef5a261b801`. Tạo lại token khi hết cửa sổ MFA 5 phút. Hạn tối đa của phiếu là 15 phút.
5. Đăng xuất rồi dùng token Auditor để tra trace từ kết quả CLI và xác minh sổ. Chọn ngày UTC của yêu cầu. PolicyAdmin có thể quản lý rule. Mọi lần thay đổi rule đều tăng epoch của công cụ và có thể làm mất hiệu lực phiếu cũ.

```sh
python3 infra/issue.py Auditor | pbcopy
python3 infra/issue.py PolicyAdmin | pbcopy
```

Mỗi lệnh trên ghi một token khác nhau vào clipboard. Chạy riêng cho từng phiên. Khi xong, dừng stack và giữ volume cùng khóa lab.

```sh
bash infra/down.sh
```

Nếu muốn chạy Python trong container, thực hiện sau khi stack đã lên.

```sh
USER_JWT="$(python3 infra/issue.py Manager billing-agent)" docker compose -f infra/compose.yaml --profile client run --rm --build --no-deps agent-runtime 'Read ORD-1001'
```

## Chạy kiểm thử

Ngoài các công cụ trên, cần SDK .NET 10.0.x, Node 22.12+ hoặc 24, npm, Google Chrome và các cổng loopback 5178, 55432, 56379, 57443, 57444 trống. Dừng stack demo trước khi chạy. Bài thử tạo database riêng ngẫu nhiên, dùng Redis DB 13, bật fault injection riêng cho mock và tự dừng dịch vụ khi thoát.

```sh
bash infra/check.sh
```

Để chạy riêng từng mốc trong quá trình phát triển, dùng `bash infra/setup.sh`, `dotnet build Gateway.sln` và `python3 tests/check.py 3`. Thay 3 bằng 1–10 để chạy tích lũy. Bộ kiểm thử giao diện cần `npm --prefix ops-console ci`, kiểm thử MCP cần môi trường Python MCP do `infra/check.sh` thiết lập. Dùng `TEST_OLLAMA=1 bash infra/check.sh` để kiểm thử thêm Qwen 2.5 1.5B đã tải vào Ollama local. Sau đó chạy `bash infra/down.sh`.

## Điểm vào mã nguồn

| Thư mục | Trách nhiệm |
|---|---|
| [Gateway.Domain](gateway-api/src/Gateway.Domain) | Decision, điều kiện ABAC, ngưỡng cộng dồn, JCS cho miền số nguyên |
| [Gateway.Application](gateway-api/src/Gateway.Application) | MediatR cho trace và tool, port thực thi và provider |
| [Gateway.Infrastructure](gateway-api/src/Gateway.Infrastructure) | EF Core, PostgreSQL, Redis Lua, xác thực JWT, duyệt, dispatcher, ledger và FinOps |
| [Gateway.Api](gateway-api/src/Gateway.Api) | HTTP, routing và worker nền |
| [MockOrders](mock-downstream-api/Program.cs) | Sổ đơn, khóa hàng, receipt và kiểm chữ ký Gateway |
| [agent-runtime](agent-runtime/src/agent_runtime) | Kiểm input, che PII mẫu, chat, gửi lệnh và polling |
| [ops-console](ops-console/src) | Inbox, policy, quản lý danh tính, Playground, công cụ, Dashboard và giám sát |
| [tests](tests/check.py) | Kiểm thử HTTP trên tiến trình thật và DB tạm |

Gateway công bố trên `127.0.0.1:57443`, health tại `/health`. Mock chỉ nằm trong mạng Compose khi chạy demo. Các file `infra/.env` và `.local` chứa thông tin nhạy cảm và mốc đối chứng. Giữ chúng cùng volume qua các lần chạy. Đổi khóa trong khi giữ nguyên DB sẽ làm thông tin xác thực hoặc MAC cũ không hợp lệ.

## LLM và chi phí

Mặc định MockProvider phân tích câu lệnh theo mẫu, phản hồi có tool_calls. Giá giả lập được mô tả trong [thiết kế kỹ thuật](ARCHITECTURE.md). Không gọi CLI của bên thứ ba và không cần tài khoản trả phí. Dùng `--tier reasoning` để chọn tier thứ hai.

Dùng backend `ollama` hoặc `compatible` theo [hướng dẫn cấu hình](docs/OPERATIONS.md). HttpProvider dành cho adapter HTTPS riêng của tổ chức. Khi cấu hình thủ công `LLM_ENDPOINT` và `LLM_SECRET` cho tiến trình Gateway, adapter phải nhận `messages, model, input_bound, output_limit` và Idempotency-Key, trả `message, input, output, requestId`. Provider phải bảo đảm hạn mức token, ánh xạ model và giá đã chốt trong code. Không trỏ trực tiếp đến API bất kỳ. Adapter này chưa được nghiệm thu với nhà cung cấp bên ngoài.
