# Sentinel · Sơ đồ hệ thống

[Mở 25 trang trong draw.io](Agent-Governance-Gateway.drawio) · [Xem PDF khổ A3](output/pdf/Agent-Governance-Gateway.pdf) · [Tải 25 tệp draw.io riêng](Drawio-tung-so-do.zip)

Bộ tài liệu gồm 25 sơ đồ use case, activity, sequence, ERD và class cho luồng quản trị đơn hàng. Số trang trong bảng trùng với tab draw.io và trang PDF. Chọn tên sơ đồ để xem ảnh PNG, hoặc tải tệp draw.io để chỉnh sửa. Bản PDF dùng khổ A3.

Sơ đồ mô tả cơ chế kiểm soát và thực thi công cụ của Gateway. Các màn hình quản trị tài khoản, OIDC và bước duyệt cấp hai được mô tả trong [hướng dẫn vận hành](../OPERATIONS.md) và mã nguồn, chưa có sơ đồ riêng trong bộ này.

## Luồng hoàn tiền

1. Xem [ai có thể đề nghị hoàn tiền](png/UC_02_DonHang.png) và [ai có thể duyệt](png/UC_03_PheDuyet.png).
2. Theo dõi [cách Gateway quyết định có cần duyệt](png/AD_03_CongCu.png). Nhánh `REQUIRE_APPROVAL` tạo phiếu và trả mã 202.
3. Xem [cách xử lý hai người cùng thao tác trên một phiếu](png/SD_04_XetDuyet.png) và [cách tìm lại biên nhận khi mất phản hồi](png/SD_05_HoanTien.png).
4. Đối chiếu `operation_id`, `ticket_id` và `downstream_key` trong [dữ liệu quản trị](png/ERD_01_Governance.png) và [dữ liệu đơn hàng](png/ERD_02_Business.png).

## Danh mục sơ đồ

| Trang | Mã | Loại sơ đồ | Xem ảnh |
| ---: | --- | --- | --- |
| 1 | UC 00 | Use Case | [Tổng quát hệ thống](png/UC_00_TongQuat.png) |
| 2 | UC 01 | Use Case | [Xử lý yêu cầu bằng AI](png/UC_01_YeuCauAI.png) |
| 3 | UC 02 | Use Case | [Đơn hàng và hoàn tiền](png/UC_02_DonHang.png) |
| 4 | UC 03 | Use Case | [Xét duyệt yêu cầu](png/UC_03_PheDuyet.png) |
| 5 | UC 04 | Use Case | [Quản lý chính sách](png/UC_04_ChinhSach.png) |
| 6 | UC 05 | Use Case | [Kiểm toán và giám sát chi phí](png/UC_05_KiemToan.png) |
| 7 | AD 01 | Activity | [Xác thực và tạo phiên truy vết](png/AD_01_XacThuc.png) |
| 8 | AD 02 | Activity | [Gọi mô hình và kiểm soát chi phí](png/AD_02_DinhTuyen.png) |
| 9 | AD 03 | Activity | [Kiểm soát yêu cầu thực thi công cụ](png/AD_03_CongCu.png) |
| 10 | AD 04 | Activity | [Phê duyệt hoặc từ chối phiếu](png/AD_04_XetDuyet.png) |
| 11 | AD 05 | Activity | [Thực thi lệnh ghi và đối soát biên nhận](png/AD_05_ThucThi.png) |
| 12 | AD 06 | Activity | [Quản lý chính sách công cụ](png/AD_06_ChinhSach.png) |
| 13 | AD 07 | Activity | [Xác minh chuỗi nhật ký](png/AD_07_KiemToan.png) |
| 14 | SD 00 | Sequence | [Xác thực kép và tạo trace](png/SD_00_XacThuc.png) |
| 15 | SD 01 | Sequence | [Định tuyến LLM và quyết toán chi phí](png/SD_01_GoiMoHinh.png) |
| 16 | SD 02 | Sequence | [Đánh giá quyền và chính sách công cụ](png/SD_02_DanhGia.png) |
| 17 | SD 03 | Sequence | [Tra cứu và thêm ghi chú tự động](png/SD_03_TuDong.png) |
| 18 | SD 04 | Sequence | [Xét duyệt phiếu hoàn tiền](png/SD_04_XetDuyet.png) |
| 19 | SD 05 | Sequence | [Thực thi hoàn tiền và đối soát](png/SD_05_HoanTien.png) |
| 20 | SD 06 | Sequence | [Cập nhật chính sách](png/SD_06_ChinhSach.png) |
| 21 | SD 07 | Sequence | [Truy vết và xác minh nhật ký](png/SD_07_XacMinhSo.png) |
| 22 | SD 08 | Sequence | [Tra cứu chi phí theo agent](png/SD_08_FinOps.png) |
| 23 | ERD 01 | ERD | [Dữ liệu quản trị • governance](png/ERD_01_Governance.png) |
| 24 | ERD 02 | ERD | [Dữ liệu đơn hàng • business](png/ERD_02_Business.png) |
| 25 | CD 01 | Class | [Biểu đồ lớp toàn hệ thống](png/CD_01_ToanHeThong.png) |

## Quy ước ký hiệu

- **Use Case** dùng sơ đồ tổng quát và năm sơ đồ phân hệ. Mũi tên `«include»` trỏ đến hành vi bắt buộc. Mũi tên `«extend»` trỏ về ca sử dụng được mở rộng.
- **Activity** dùng chấm đen cho điểm bắt đầu, vòng tròn có chấm đen cho điểm kết thúc, hình thoi cho quyết định và dấu ngoặc vuông cho điều kiện rẽ nhánh.
- **Sequence** mô tả thông điệp giữa các bên. Tên thông điệp có thể tóm tắt nhiều lệnh nội bộ. Khung `par` trong SD 03 cho thấy API chờ kết quả trong lúc worker thực thi. SD 05 mô tả hoàn tiền và tra lại biên nhận khi mất phản hồi.
- **ERD** dùng kiểu bảng của sơ đồ lớp và ký hiệu chân quạ. `PK` là khóa chính, `FK` là khóa ngoại, `UQ` là ràng buộc duy nhất và `?` là cột có thể nhận NULL. Các đường nối biểu diễn khóa ngoại trong từng cơ sở dữ liệu. Hai dịch vụ trao đổi mã phiếu qua HTTP.
- **Class** trình bày các lớp chính của Gateway .NET. Các ô `«enumeration»` liệt kê giá trị nghiệp vụ của những trường được lưu dưới dạng chuỗi. Thuộc tính `version` kế thừa từ `Versioned` được ghi trực tiếp trong từng lớp có sử dụng.

Trong ERD quản trị, `execution_results.ticket_id` là khóa ngoại cho phép NULL và có thể lặp. Trong luồng nghiệp vụ, mỗi phiếu gắn với một thao tác và mỗi thao tác có tối đa một công việc nhờ ràng buộc duy nhất trên `operation_id`. Sơ đồ lớp biểu diễn quan hệ nghiệp vụ này bằng tối đa một công việc cho mỗi phiếu.

## Mã nguồn liên quan

[Kiến trúc hệ thống](../../ARCHITECTURE.md) · [Hợp đồng API](../../contracts/gateway.openapi.yaml) · [Mô hình miền](../../gateway-api/src/Gateway.Domain/) · [Xử lý và lưu trữ](../../gateway-api/src/Gateway.Infrastructure/) · [Dịch vụ đơn hàng](../../mock-downstream-api/Program.cs)
