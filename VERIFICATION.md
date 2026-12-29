# Kiểm thử và nghiệm thu

Bộ kiểm thử chạy trên macOS ARM64, SDK .NET 10.0.302, Node 24, Python 3.14, Docker Desktop, PostgreSQL 16, Redis 7 và Chrome. Các nhóm chức năng được kiểm tra tích lũy trước khi mở rộng. Lệnh kiểm tra tích lũy là `TEST_OLLAMA=1 bash infra/check.sh` với Qwen 2.5 1.5B đã có trên Ollama. Bỏ biến TEST_OLLAMA trong CI để chạy không phụ thuộc mô hình trên máy.

| Nhóm chức năng | Đã kiểm tra | Kết quả |
| --- | --- | --- |
| Danh tính và phân quyền | Đăng nhập, mật khẩu sai, dùng lại TOTP, phiên sau khi thay quyền, chặn tự sửa quyền, kiểm phiên bản, thay khóa agent và dừng agent | Đạt trên API và Chrome. OIDC được kiểm tra trong nhóm xác thực và tích hợp AI |
| Mô hình và công cụ | Đề xuất trong Playground, xác nhận lặp, chặn người khác dùng đề xuất, bật tắt công cụ, MCP stdio | Đạt. Qwen thực chạy cục bộ, đề xuất đúng orders.read. Luồng HTTPS qua Docker cũng trả EXECUTED |
| Chính sách và phê duyệt | Mô phỏng không lưu, cấp 1 chưa tạo job, người cũ không thể tự duyệt cấp 2, 10 quyết định cấp cuối cạnh tranh, khóa tự động và dừng thủ công | Đạt. ORD-1009 ghi đúng một khoản hoàn giả lập 1.100.000 ₫, còn 900.000 ₫ |
| Báo cáo vận hành | Đối chiếu tổng tiền và lượt gọi với PostgreSQL, lọc kỳ báo cáo, tải CSV, trạng thái đã đọc, kiểm khung nhìn 1440 và 390 px | Đạt. [Dashboard](docs/dashboard.png) và [màn hình nhỏ](docs/dashboard-mobile.png) |
| Xác thực và tích hợp AI | OpenID Connect qua máy chủ định danh tạm dùng HTTPS, PKCE, chặn đăng nhập thiếu MFA, chặn token lab, Chat Completions qua HTTPS giả lập, kiểm tra che email và đề xuất sai mã đơn | Đạt với fixture cục bộ. Chưa nghiệm thu IdP hoặc nhà cung cấp bên ngoài |
| Triển khai và giám sát | HTTPS Docker Compose, cookie Secure/HttpOnly, đăng xuất, kiểm tra Prometheus scrape | Đạt bằng `bash infra/https.sh` và `python3 tests/https_gate.py` |
| Sao lưu và phục hồi | Sao lưu và khôi phục PostgreSQL bằng pg_dump và pg_restore vào DB mới, đối chiếu đầu sổ, số dòng nhật ký và số dư | Đạt với hai DB thử nghiệm |

**Kết quả hồi quy** gồm 13/13 unit test, 7/7 kịch bản Chrome, bộ kiểm thử HTTP, luồng Python, khởi động lại worker, chống thực thi trùng, kiểm tra sổ và giới hạn chi phí. Cả ba hợp đồng OpenAPI được kiểm tra cú pháp bằng openapi-spec-validator. Build .NET không phát sinh cảnh báo hay lỗi. npm audit và dotnet list package --vulnerable --include-transitive không báo gói bị ảnh hưởng ở lần tra cứu này.

**Giao diện desktop** được kiểm tra bằng `bash infra/check.sh` với mô hình giả lập. Chrome kiểm tra đăng nhập và ghi nhớ tên tài khoản, quyền mở phân hệ, kích thước khung khi kéo chuột hoặc dùng phím, giữ bản nháp khi chuyển tab, đóng tab, trợ giúp và thông báo trên màn hình nhỏ. [Xem các màn hình và phím tắt](docs/OPERATIONS.md#làm-việc-với-các-tab).

**Tải ngắn trên máy local** gồm 150 lượt đọc có xác thực, 15 luồng, xen kẽ overview và notifications. Một lần đo đủ 150/150 phản hồi thành công, p50 13,1 ms, p95 21,4 ms và khoảng 1.032 yêu cầu mỗi giây. Phép đo dùng dữ liệu nhỏ và API local trực tiếp. Chưa đo tải ghi kéo dài, thông lượng hoàn tiền hoặc thời gian đáp ứng của AI ở quy mô production.

**Giới hạn** gồm một tổ chức, tài khoản và đơn hàng thử nghiệm, vai trò cố định, ba công cụ nghiệp vụ, phát hiện bất thường theo ngưỡng, cảnh báo trong giao diện, giao tiếp nội bộ chưa có mTLS và mốc đối chứng vẫn cùng miền quản trị. Chưa triển khai lên máy chủ bên ngoài, chưa nghiệm thu thành công workflow trên GitHub Actions hoặc thử nghiệm thanh toán thật. Xem [hướng dẫn vận hành](docs/OPERATIONS.md).

---

## Kết quả kiểm thử bản MVP

Các ghi nhận dưới đây mô tả phiên bản cũ. Đối với đăng nhập, runtime, công cụ, mô hình và kiểm thử hiện hành, xem bảng nghiệm thu hiện hành ở trên.

Chạy trên macOS ARM64, Docker Desktop, PostgreSQL 16, Redis 7, .NET SDK 8.0.416, Node 24 và Python 3.14. Lệnh kiểm tra đầy đủ là `bash infra/check.sh`. Tất cả bài thử sử dụng dữ liệu và giá giả lập.

| Kiểm tra đã chạy | Quan sát |
|---|---|
| Build Gateway và mock | 0 warning, 0 error |
| xUnit | 13/13 qua. Kiểm ranh giới số tiền, ưu tiên DENY, mặc định chặn, JCS subset, làm tròn chi phí |
| Danh tính và quota | Sai audience, token hết hạn, thiếu key và sai liên kết agent bị chặn. 101 yêu cầu với tối đa 15 luồng client cho 100 lần thành công và một 429 |
| Quyền và trạng thái đơn | Chặn thiếu scope, chặn khác branch, không nhận user_id trong args. Chặn duyệt khi đơn đã bị sửa |
| Idempotency | 50 lần gửi cùng khóa ghi đúng một note. Thay nội dung giữ khóa trả 409 |
| HITL | 50 yêu cầu duyệt cạnh tranh, tối đa 15 luồng. Một 202 và 49 xung đột. Các bài riêng cho self-approval, sai hash, thiếu MFA, reject, hết hạn và cạnh tranh trên một đơn |
| Hoàn tiền sau mất kết nối | Mock ngắt HTTP sau commit của ORD-1008. Worker đọc biên nhận, không ghi trùng refund |
| Gateway bị dừng sau commit | Dừng tiến trình Gateway khi mock đã ghi note ORD-1004 nhưng đang trì hoãn phản hồi. Đẩy thời hạn lease về hiện tại trong DB thử nghiệm, khởi động lại. Fence tăng lên 2, vẫn chỉ một note |
| FinOps | 12 lần dùng một khóa chỉ xuất hiện một LLM_SENT. Kiểm chi phí sau nhiều yêu cầu ở sát trần trace, giới hạn ngày và thay đổi body giữ nguyên khóa |
| Ledger | Sau restart, kiểm checkpoint. Chỉnh event_type tại seq 2, sau đó phục hồi và xóa seq 5 trong DB tạm. Xác định đúng vị trí cả hai lỗi |
| Trình duyệt | 1 kịch bản Playwright trên Chrome qua cả ba màn hình. Phím A chỉ mở hộp xác nhận. Ctrl+Enter gửi một lần. Kiểm quyền và tra lại trace từ phiên Auditor |
| Đầu cuối | Python đọc đơn, che email trong ghi chú, từ chối prompt giả danh và đề nghị hoàn 300.000 ₫ trên ORD-1002. Sau khi duyệt còn 650.000 ₫, trace chứa LLM_SETTLED tới EXECUTED |
| Compose | Build cả 4 image, khởi động stack, gọi agent từ container, restart Gateway. Kết quả cũ còn EXECUTED, verify trả VERIFIED với 10/10 sự kiện tại mốc kiểm tra |
| Hợp đồng | Hai file OpenAPI 3.0.3 qua openapi-spec-validator. Schema request và header dùng để tra cứu. Ví dụ phản hồi chi tiết ở TDD |

Ảnh chụp từ bài thử Chrome với dữ liệu lab, ID và đồng hồ thay đổi theo lần chạy.

- [Hộp duyệt và payload](docs/inbox.png)
- [Ma trận chính sách](docs/policies.png)
- [Trace và chi phí](docs/monitor.png)

### Phạm vi và giới hạn của bản MVP

- MVP dùng một issuer thử nghiệm, một tổ chức và một worker trên mỗi tiến trình API. MFA mô phỏng bằng claim khi phát token lab. HTTP chỉ dùng trong lab và trên loopback. Chưa tích hợp IdP, mTLS, HSM, kho khóa ngoài hoặc thanh toán thật.
- MediatR xử lý tạo trace và lệnh thực thi. Các route quản trị gọi service trực tiếp. EF Core tạo schema ban đầu và cài trigger PostgreSQL qua bước init. Chưa có bộ migration nâng cấp giữa các phiên bản. Agent giữ danh sách tool trên cột mảng. Dữ liệu JSON đã đóng băng lưu dạng text canonical rồi băm UTF-8, hash lưu dạng hex. Tên và phân bổ file có khác cây dự kiến.
- Sổ dùng khóa giao dịch PostgreSQL và trigger kiểm predecessor. Mốc gần nhất được xác thực bằng HMAC trong file cục bộ khi khởi động và sau mỗi 60 giây. File cùng miền quản trị với Gateway. Đây là mô phỏng kho đối chứng. Không phát hiện chắc chắn khi người quản trị thay được cả DB, mốc và khóa. Khi phát hiện hỏng, chặn ghi và worker, cần điều tra trước khi khôi phục. Chưa thử chia vùng mạng, nhiều replica, đồng bộ thời gian hoặc tải dài hạn.
- Redis dùng Lua cho khóa, bộ đếm lặp và ngân sách. Tổng bền vững được tính lại từ PostgreSQL. Không có cam kết giao dịch nguyên tử xuyên PostgreSQL, Redis và HTTP. Biên nhận và khóa nghiệp vụ tại dịch vụ đích là điều kiện để tránh ghi trùng. Số đã hoàn trước khi seed là số dư mở đầu của mock.
- MockProvider dùng quy tắc xác định để tạo tool call. Không gửi prompt ra ngoài. HTTP adapter có hợp đồng riêng, chưa xác minh phí với nhà cung cấp thực. UNKNOWN giữ khoản dự phòng. Đối soát hóa đơn ngoài, tự động xử lý ngoại lệ kéo dài và gửi cảnh báo qua hệ thống vận hành chưa được tích hợp.
- UI phục vụ vận hành lab, dùng token nhập thủ công, editor điều kiện có JSON và lựa chọn trường. Một số chức năng nâng cao như diff đầy đủ, phân trang mọi bảng và xử lý xung đột nhiều người sửa đồng thời trên UI còn giới hạn. API vẫn kiểm version khi ghi.
- Không dùng bản demo cho dữ liệu thật. Trước production cần nâng .NET lên phiên bản được hỗ trợ, rà soát quyền và vòng đời khóa, kiểm tải, kiểm thử phục hồi ngoài lab, chính sách giữ dữ liệu và nhà cung cấp thực.
