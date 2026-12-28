# Nghiệm thu MVP local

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

## Khác biệt so với thiết kế đích và giới hạn nghiệm thu

- MVP dùng một issuer thử nghiệm, một tổ chức và một worker trên mỗi tiến trình API. MFA mô phỏng bằng claim khi phát token lab. HTTP chỉ dùng trong lab và trên loopback. Chưa tích hợp IdP, mTLS, HSM, kho khóa ngoài hoặc thanh toán thật.
- MediatR xử lý tạo trace và lệnh thực thi. Các route quản trị gọi service trực tiếp. EF Core tạo schema ban đầu và cài trigger PostgreSQL qua bước init. Chưa có bộ migration nâng cấp giữa các phiên bản. Agent giữ danh sách tool trên cột mảng. Dữ liệu JSON đã đóng băng lưu dạng text canonical rồi băm UTF-8, hash lưu dạng hex. Tên và phân bổ file có khác cây dự kiến.
- Sổ dùng khóa giao dịch PostgreSQL và trigger kiểm predecessor. Mốc gần nhất được xác thực bằng HMAC trong file cục bộ khi khởi động và sau mỗi 60 giây. File cùng miền quản trị với Gateway. Đây là mô phỏng kho đối chứng. Không phát hiện chắc chắn khi người quản trị thay được cả DB, mốc và khóa. Khi phát hiện hỏng, chặn ghi và worker, cần điều tra trước khi khôi phục. Chưa thử chia vùng mạng, nhiều replica, đồng bộ thời gian hoặc tải dài hạn.
- Redis dùng Lua cho khóa, bộ đếm lặp và ngân sách. Tổng bền vững được tính lại từ PostgreSQL. Không có cam kết giao dịch nguyên tử xuyên PostgreSQL, Redis và HTTP. Biên nhận và khóa nghiệp vụ tại dịch vụ đích là điều kiện để tránh ghi trùng. Số đã hoàn trước khi seed là số dư mở đầu của mock.
- MockProvider dùng quy tắc xác định để tạo tool call. Không gửi prompt ra ngoài. HTTP adapter có hợp đồng riêng, chưa xác minh phí với nhà cung cấp thực. UNKNOWN giữ khoản dự phòng. Đối soát hóa đơn ngoài, tự động xử lý ngoại lệ kéo dài và gửi cảnh báo qua hệ thống vận hành chưa được tích hợp.
- UI phục vụ vận hành lab, dùng token nhập thủ công, editor điều kiện có JSON và lựa chọn trường. Một số chức năng nâng cao như diff đầy đủ, phân trang mọi bảng và xử lý xung đột nhiều người sửa đồng thời trên UI còn giới hạn. API vẫn kiểm version khi ghi.
- Không dùng bản demo cho dữ liệu thật. Trước production cần nâng .NET lên phiên bản được hỗ trợ, rà soát quyền và vòng đời khóa, kiểm tải, kiểm thử phục hồi ngoài lab, chính sách giữ dữ liệu và nhà cung cấp thực.
