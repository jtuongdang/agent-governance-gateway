[English](README.md) | Tiếng Việt

[Video demo](docs/demo/sentinel-web.mp4?raw=true) · [Hướng dẫn vận hành](docs/OPERATIONS.md) · [Kiến trúc](ARCHITECTURE.md) · [UML và ERD](docs/UML/README.md) · [Kết quả kiểm thử](VERIFICATION.md)

# Sentinel

> **AI đề xuất, con người phê duyệt.** Cổng kiểm soát danh tính, chính sách và phê duyệt trước khi thao tác của AI agent được chạy, kèm nhật ký phát hiện được chỉnh sửa.

[![License: PolyForm Noncommercial](https://img.shields.io/badge/License-PolyForm%20NC%201.0.0-yellow.svg)](LICENSE)
![.NET 10](https://img.shields.io/badge/.NET-10-512bd4)
![React](https://img.shields.io/badge/React-TypeScript-3178c6)
![PostgreSQL 16](https://img.shields.io/badge/PostgreSQL-16-336791)
![MCP](https://img.shields.io/badge/MCP-stdio-d97757)
![Status: demo](https://img.shields.io/badge/Status-demo-lightgrey)

![Hộp duyệt với phiếu hoàn tiền của đơn ORD-1002](docs/desktop/inbox.png)

---

## Tổng quan

Sentinel đứng giữa AI agent và các công cụ mà agent muốn dùng. Kịch bản mẫu là bộ phận xử lý đơn hàng: agent được đọc đơn, thêm ghi chú và đề nghị hoàn tiền. Khoản nhỏ tự chạy, khoản lớn phải chờ người duyệt.

```
Agent: "Refund ORD-1002 300000"
  → Gateway kiểm tra khóa agent, người dùng và chi nhánh
  → Chính sách: đã hoàn 250.000 ₫ + 300.000 ₫ = 550.000 ₫, vượt ngưỡng
  → Phiếu vào hộp duyệt
  → Người duyệt tài chính đồng ý, khoản hoàn chạy đúng một lần, agent nhận biên nhận
```

Đơn hàng, hoàn tiền và thanh toán đều là giả lập.

---

## Video demo

[![Khoản hoàn 300.000 ₫ bị chính sách giữ lại, được người duyệt đồng ý rồi mới thực thi](docs/demo/preview.gif)](docs/demo/sentinel-web.mp4?raw=true)

**[⬇ Tải video đầy đủ](docs/demo/sentinel-web.mp4?raw=true)** (MP4, 9 MB, 45 giây, có lời đọc tiếng Việt và [phụ đề](docs/demo/sentinel.vi.srt)) hoặc **[bản dọc](docs/demo/sentinel-vertical.mp4?raw=true)** (6 MB). Kết quả trên terminal đã được rút gọn.

---

## Giao diện Sentinel

| Chính sách | Quyền của agent |
| :---: | :---: |
| ![Ma trận chính sách và trình sửa điều kiện](docs/desktop/policies.png) | ![Quyền dùng công cụ và ngân sách của agent](docs/desktop/directory.png) |
| **AI Playground** | **Danh mục công cụ** |
| ![Đề xuất đọc đơn hàng và kết quả](docs/desktop/play.png) | ![Trạng thái và phiên bản công cụ](docs/desktop/registry.png) |
| **Trace và chi phí** | **Tổng quan vận hành** |
| ![Lượt gọi mô hình và nhật ký sự kiện](docs/desktop/monitor.png) | ![Quyết định theo ngày, chi phí và thông báo](docs/dashboard.png) |

---

## Tính năng

- **Duyệt theo số tiền**: tính trên tổng đã hoàn của đơn, nên chia nhỏ một khoản lớn không lách được quy định
- **Tách nhiệm vụ**: không được tự duyệt yêu cầu của mình, người duyệt cấp một không duyệt tiếp cấp hai
- **Không hoàn hai lần**: nếu mất phản hồi, lần thử lại tìm thấy biên nhận cũ thay vì trả thêm
- **Nhật ký chuỗi hash**: phát hiện được khi sửa một sự kiện hoặc xóa một dòng ở giữa
- **Mô phỏng chính sách** trước khi áp dụng
- **Hạn mức chi phí** gọi mô hình theo ngày và theo trace
- **Đăng nhập** bằng mật khẩu kèm TOTP, hoặc OIDC, có vai trò và chi nhánh
- **Kết nối agent** qua Python CLI hoặc MCP stdio
- **Chọn mô hình**: mặc định là mô hình giả lập, có thể dùng Ollama cục bộ hoặc API Chat Completions tương thích

### Quy tắc hoàn tiền

| Tổng đã hoàn trên đơn | Xử lý |
| --- | --- |
| Đến 500.000 ₫ | Chạy ngay, không cần duyệt |
| Trên 500.000 ₫ | Một người duyệt |
| Trên 1.000.000 ₫ | Hai người duyệt khác nhau |

---

## Cài đặt

Cần Docker có Compose từ 2.24.4, Python từ 3.11 và OpenSSL. Lần đầu chạy sẽ tải image và thư viện.

```sh
git clone https://github.com/jtuongdang/agent-governance-gateway.git
cd agent-governance-gateway
bash infra/https.sh
```

Mở <https://localhost:8443>. Chứng chỉ là loại tự ký nên trình duyệt sẽ hỏi xác nhận.

Tài khoản nằm trong `.local/enrollment.json`. Thêm `seed` của tài khoản vào ứng dụng xác thực, rồi đăng nhập bằng tên, mật khẩu và mã sáu số. Không chia sẻ tệp này.

Dừng dịch vụ và giữ dữ liệu:

```sh
bash infra/https.sh down
```

---

## Sử dụng

Khi phát triển, chạy bản HTTP. Bản này dùng dữ liệu riêng, tách với bản HTTPS.

```sh
bash infra/up.sh
```

Sau đó đóng vai agent:

```sh
bash infra/agent.sh 'Read ORD-1001'
bash infra/agent.sh 'ORD-1001 note: Đã nhận hàng trả'
bash infra/agent.sh 'Refund ORD-1002 300000 cd710278-72e8-4241-a502-4ef5a261b802' --wait 180
```

Lệnh hoàn tiền chờ quyết định tối đa 180 giây. Mở <http://127.0.0.1:5178>, đăng nhập bằng `financeapprover`, chọn phiếu ORD-1002 rồi nhấn **Phê duyệt**. Agent sẽ nhận kết quả.

Dừng bằng `bash infra/down.sh`.

---

## Kiểm thử

```sh
bash infra/check.sh
```

Script biên dịch toàn bộ, chạy unit test, kiểm thử HTTP, trình duyệt và MCP trên cơ sở dữ liệu tạm. Cần Docker, .NET SDK 10, Node.js từ 22.12 hoặc 24, Chrome và các cổng trống 5178, 55432, 56379, 57443, 57444. Dừng bản HTTP trước khi chạy.

Lần chạy gần nhất trên máy phát triển đạt 23/23 unit test và 13/13 kịch bản trình duyệt. Workflow CI trên GitHub [đã qua tại `2efbc54`](https://github.com/jtuongdang/agent-governance-gateway/actions/runs/52791350508). Xem [kết quả kiểm thử](VERIFICATION.md) để biết phần đã và chưa kiểm tra.

---

## Cấu trúc thư mục

```
agent-governance-gateway/
├── gateway-api/            # Gateway .NET: chính sách, phê duyệt, thực thi, nhật ký
├── mock-downstream-api/    # Đơn hàng, hoàn tiền và biên nhận giả lập
├── agent-runtime/          # Python CLI và máy chủ MCP
├── ops-console/            # Giao diện quản trị React
├── contracts/              # Tệp OpenAPI của ba API
├── infra/                  # Compose và script khởi động, dừng, kiểm tra
├── tests/                  # Kiểm thử tích hợp
└── docs/                   # Hướng dẫn vận hành, UML, ảnh
```

---

## Xử lý sự cố

| Hiện tượng | Nguyên nhân | Cách xử lý |
|---------|-------|-----|
| Trình duyệt cảnh báo chứng chỉ | Chứng chỉ tự ký cho localhost | Xác nhận cho địa chỉ này |
| `check.sh` dừng vì cổng đang dùng | Bản HTTP còn chạy | Chạy `bash infra/down.sh` trước |
| Tài khoản hoặc dữ liệu đã ký mất hiệu lực | Khóa trong `infra/.env` hoặc `.local/` bị thay khi vẫn giữ cơ sở dữ liệu | Luôn giữ khóa và cơ sở dữ liệu đi cùng nhau |

## Giới hạn

Sentinel phục vụ phát triển và trình diễn: một tổ chức, ba công cụ nghiệp vụ, vai trò cố định. Thanh toán thật, chạy nhiều bản sao và khôi phục sau khi mất máy chủ chưa được nghiệm thu.

## Giấy phép

[PolyForm Noncommercial 1.0.0](LICENSE) © 2026 J Tuong. Thành phần bên thứ ba giữ giấy phép riêng, liệt kê trong [THIRD_PARTY_NOTICES.txt](THIRD_PARTY_NOTICES.txt).
