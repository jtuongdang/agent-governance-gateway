# Kiến trúc và thiết kế kỹ thuật

Tài liệu mô tả ranh giới dịch vụ, quy tắc nghiệp vụ và đặc tả kỹ thuật của Sentinel. Phạm vi dữ liệu là một tổ chức, nhiều chi nhánh và khoản hoàn bằng VND.

Phần 1 trình bày mô hình thiết kế. Phần 2, 6 và 7 cập nhật tổ chức mã nguồn, giao diện và cách kiểm tra bản hiện hành. Phần 3–5 giữ đặc tả chi tiết ban đầu về lưu trữ, API và xử lý sự cố. Những yêu cầu này không đồng nghĩa với kết quả nghiệm thu. Khi tích hợp, đối chiếu [OpenAPI](contracts/gateway.openapi.yaml), [Console API](contracts/console.openapi.yaml), [sơ đồ dữ liệu](docs/UML/README.md) và mã nguồn.

| Nội dung | Bản hiện hành |
| --- | --- |
| Nền tảng | .NET 10, React và TypeScript, Python từ 3.11, PostgreSQL 16, Redis 7 |
| Đăng nhập | Mật khẩu và TOTP, OIDC hoặc token thử nghiệm |
| Phê duyệt | Một cấp khi tổng hoàn vượt 500.000 ₫, hai cấp khi vượt 1.000.000 ₫ |
| Công cụ | Đọc đơn hàng, thêm ghi chú và hoàn tiền trên dịch vụ giả lập |
| Nhật ký | Chuỗi hash và mốc đối chứng bằng tệp cùng miền quản trị |
| Kiểm chứng | Kiểm thử cục bộ được ghi trong [biên bản nghiệm thu](VERIFICATION.md), CI được theo dõi riêng |

## 1. Thành phần và luồng xử lý

### 1.1. Quyết định nghiệp vụ cần bảo vệ

Một nhân viên đề nghị hoàn 300.000 ₫ cho đơn đã hoàn 250.000 ₫. Từng lần đều dưới ngưỡng, nhưng tổng sau giao dịch là 550.000 ₫. Gateway phải yêu cầu duyệt, cho người duyệt thấy cả ba con số và ngăn một yêu cầu song song làm thay đổi cơ sở đã duyệt. Nếu bên thanh toán đã ghi tiền rồi mất kết nối, nhân viên phải thấy trạng thái đang đối soát và mã giao dịch ban đầu.

| Bất biến | Nơi bắt buộc thực thi | Bằng chứng cần giữ |
|---|---|---|
| Chỉ hành động trong phạm vi người dùng ủy quyền cho agent | Gateway kiểm JWT, agent, quyền hiện hành và thuộc tính đơn | Danh tính kép, phiên bản quyền, mã quyết định, lý do |
| Tổng hoàn thành công không vượt tiền đã thu | Mock khóa dòng đơn, kiểm tra số dư và ghi sổ trong cùng giao dịch | Số dư trước/sau, phiên bản đơn, mã hoàn |
| Hoàn cộng dồn vượt 500.000 ₫ cần người thứ hai | Ngưỡng tối thiểu tại Gateway và kiểm tra lại tại mock | Mã phiếu, người yêu cầu, người duyệt, số tiền, dấu xác thực |
| Mỗi ý định hoàn có tối đa một bút toán | Khóa nghiệp vụ dùng xuyên các lần thử, ràng buộc duy nhất tại mock | Mã vụ việc, khóa thực thi, hash, biên nhận |
| Chỉ thực hiện đúng nội dung đã duyệt | Dữ liệu đã đóng băng, phiên bản tài nguyên, kiểm lại quyền trước khi gửi | Dấu xác thực yêu cầu và quyết định riêng biệt |
| Có thể giải thích được mọi lần gọi mất phí | Giữ trước mức phí tối đa, quyết toán theo kết quả | Trace, bảng giá, token, trạng thái chi phí |
| Có thể phát hiện thay đổi lịch sử trong phạm vi đã chứng thực | Chuỗi hash toàn cục và bản ghi đối chứng độc lập | Số thứ tự, hash cuối, biên nhận đối chứng |

### 1.2. Thành phần và ranh giới tin cậy

```mermaid
flowchart LR
  U[Nhân viên] --> A[agent-runtime Python 3.11+]
  H[Người duyệt và kiểm toán] --> C[ops-console React + TS]
  I[IdP và danh mục quyền] -->|JWT và quyền hiện hành| G
  A -->|Agent key + JWT ủy quyền| G[gateway-api ASP.NET Core 10]
  C -->|Phiên đăng nhập hoặc token vận hành| G
  G --> P[(PostgreSQL 16 governance)]
  G --> R[(Redis 7)]
  G --> L[LLM adapter mock hoặc thật]
  G -->|Tra cứu thuộc tính| D[mock-downstream-api]
  W[Worker trong gateway-api] --> P
  W -->|Lệnh đã kiểm tra| D
  W --> V[Kho đối chứng độc lập]
  D --> B[(PostgreSQL 16 business)]
  K[Kho bí mật] --> G
  K --> W
```

| Thành phần | Trách nhiệm và quyền truy cập |
| --- | --- |
| Runtime Python | Lọc dữ liệu đầu vào, gọi mô hình qua Gateway, kiểm tra đề xuất công cụ và theo dõi kết quả. Không truy cập trực tiếp PostgreSQL, Redis hoặc dịch vụ đơn hàng |
| Gateway | Xác thực hai danh tính, đánh giá chính sách, lưu yêu cầu, quản lý công việc và gọi adapter đã cấu hình |
| Giao diện quản trị | Đăng nhập, xét duyệt, quản lý danh tính và chính sách, xem nhật ký và chi phí |
| Dịch vụ đơn hàng | Sở hữu đơn, ghi chú, sổ hoàn và biên nhận. Kiểm tra chữ ký lệnh, phiên bản đơn và số dư trước khi ghi |
| PostgreSQL | Lưu dữ liệu quản trị và nghiệp vụ trong hai cơ sở dữ liệu có role riêng |
| Redis | Lưu phiên, khóa ngắn hạn và bộ đếm giới hạn |
| Kho đối chứng | Thiết kế yêu cầu tách quyền quản trị. Bản thử nghiệm dùng tệp cục bộ có xác thực HMAC |

Gateway sử dụng MediatR cho tạo trace và thực thi công cụ. Các route quản trị gọi dịch vụ trực tiếp. Công việc nền lưu trong PostgreSQL để có thể nhận lại sau khi tiến trình dừng.

Compose công bố giao diện và API trên loopback trong bản HTTP. Bản HTTPS chỉ công bố Nginx và Prometheus. Dịch vụ nội bộ giao tiếp trong mạng Compose. mTLS, kho khóa ngoài và vận hành nhiều replica chưa được nghiệm thu.

### 1.3. Danh tính, ủy quyền và phân quyền

1. Gateway nhận `X-Agent-Id` và `X-Agent-Key`. Cấp key ngẫu nhiên 32 byte, mã hóa base64url, chỉ hiện một lần. Tra agent theo ID, so sánh HMAC-SHA-256 của key bằng pepper ngoài DB theo thời gian hằng. Vô hiệu hóa agent có hiệu lực khi kiểm tra lại. Không log key, JWT, prompt hay header xác thực.
2. Xác minh access token ký RS256 bằng bộ khóa của issuer đã cấu hình. Kiểm `typ=at+jwt`, `iss`, `aud`, `kid`, `exp`, `nbf`, `iat`, `jti`, độ lệch đồng hồ tối đa 30 giây. Cấm chọn thuật toán hoặc tải khóa từ URL do token cung cấp. Chỉ một issuer trong MVP. `sub=user_id` là UUID bất biến. Token ủy quyền có `aud=gateway-agent` và `agent_id` trùng agent đã xác thực. Token console có `aud=gateway-ops` và luồng đăng nhập riêng. [RFC 8725 về xác thực JWT](https://www.rfc-editor.org/rfc/rfc8725.html).
3. Token người dùng mang `role, department, branch, permissions[], authz_version`. Đối chiếu hàng `principals` hiện hành có trạng thái active và version trùng. Quyền thực thi là giao của quyền trong token, quyền hiện tại, công cụ được cấp cho agent và giới hạn theo tài nguyên. Đối với LLM, kiểm quyền riêng `llm.chat` ở cả hai phía. Gắn trace với đúng agent và user. Cấm chuyển trace cho cặp khác.
4. Lưu bản chụp quyền được ủy quyền và hạn dùng, loại bỏ token gốc. Khi duyệt và khi chuẩn bị thực thi, tra lại requester, agent, approver, chính sách và tài nguyên. Không mở rộng quyền bằng token mới cho lệnh cũ. Khi quyền bị thu hồi, phiên bản đổi hoặc ủy quyền hết hạn, chặn lần gửi mới. Đối soát kết quả cũ dùng danh tính dịch vụ chỉ đọc.
5. Kiểm quyền tĩnh trước khi truy vấn đơn. Gateway gửi chi nhánh đã xác thực tới mock. Mock trả 404 cho đơn ngoài phạm vi. Chỉ lấy metadata cần cho ABAC. Gateway lọc lại branch và department. Không cho model truyền user, role, URL, headers, số tiền đã hoàn, người nhận tiền hay tài khoản đích.

| Vai trò mẫu | Quyền cấp ban đầu | Điều kiện |
|---|---|---|
| Support | `llm.chat`, `orders.read`, `orders.note` | Cùng chi nhánh và bộ phận |
| Manager | Như Support và `orders.refund` | Đề nghị hoàn hoặc tự động hoàn trong ngưỡng |
| FinanceApprover | `approvals.read`, `approvals.decide` | Bộ phận Finance, cùng chi nhánh, khác requester, MFA trong 5 phút khi quyết định |
| PolicyAdmin | `policies.read`, `policies.write` | Chỉ thay quy tắc trong giới hạn bắt buộc, MFA khi ghi |
| Auditor | `audit.read`, `audit.verify`, `finops.read` | Toàn tổ chức, nội dung đã che PII, chỉ đọc |
| Admin | Quyền cấp tường minh như Manager trong fixture | Không được miễn điều kiện tài nguyên hoặc tự duyệt |

Quyền được kiểm độc lập với tên vai trò. Một tài khoản có nhiều quyền vẫn phải qua kiểm tra tách nhiệm vụ. Mỗi tài khoản có một vai trò chính. Với tổng hoàn vượt 1.000.000 ₫, bản hiện hành yêu cầu FinanceApprover duyệt trước và FinanceLead duyệt cuối. Các vai trò bổ sung được định nghĩa trong [cấu hình người dùng](infra/users.json).

### 1.4. Chính sách có thứ tự và giới hạn bất biến

Đầu vào gồm `agent.id`, `user.role/department/branch`, `tool.name`, `args` sau kiểm kiểu và `resource` do mock trả về. Registry quy định method, route template, schema, scope và adapter cố định. Chỉ hỗ trợ ba tool. So sánh chuỗi phân biệt hoa thường, số nguyên theo giá trị. DSL là cây JSON với nút `all` hoặc `any` chứa 1–16 con, lá `{field,op,value}`. Hỗ trợ `eq, in, gt, gte, lt, lte`. Tối đa 8 tầng, 64 nút. Không chạy script, SQL, regex hay biểu thức từ người dùng. Kiểm field theo schema khi ghi. Thiếu field bắt buộc hoặc sai kiểu lúc chạy dẫn tới DENY và audit.

**Thứ tự quyết định**

1. Xác thực, kiểm schema và scope. Thiếu scope hoặc sai ABAC trả `DENY/FORBIDDEN` với `policy_id=null` và `reason_code` của kiểm tra bắt buộc. Sai cú pháp trả 400. Lỗi phụ thuộc trả 503, không thi hành.
2. Đơn phải ở trạng thái cho phép. Chỉ hoàn đơn `PAID` hoặc `PARTIALLY_REFUNDED` về phương thức thanh toán ban đầu. `amount` nguyên dương, VND, tối đa `paid_amount − refunded_amount`. Tính `resource.projected_refund = refunded_amount + args.amount` trên số nguyên có kiểm tràn. Đơn hủy hoặc đã hoàn hết bị từ chối hoàn. Ghi chú chỉ áp dụng cho đơn chưa hủy.
3. Lấy một snapshot policy đang bật cho tool theo `priority DESC, policy_id ASC`. Ưu tiên là duy nhất trong tập đang bật của mỗi tool. Chọn quy tắc khớp đầu tiên. Không khớp trả `DENY/FORBIDDEN, policy_id=null, reason_code=DEFAULT_DENY`. DENY luôn giữ nguyên. Nếu quy tắc cho phép hoàn mà tổng sau hoàn vượt 500.000 ₫, nâng kết quả tối thiểu thành `REQUIRE_APPROVAL/HIGH_RISK`, giữ ID quy tắc và ghi `CUMULATIVE_FLOOR`. Admin không hạ được ngưỡng này qua CRUD.
4. Lưu decision, tier, ID và version policy, phiên bản registry, phiên bản đơn, đầu vào liên quan và lý do. Cập nhật policy làm tăng epoch của tool trong cùng giao dịch. Phiếu cũ có epoch khác phải yêu cầu lại dù kết quả đánh giá mới trùng.

| ID mẫu | Tool | Priority | Điều kiện sau kiểm tra bắt buộc | Kết quả |
|---|---|---:|---|---|
| `p-read` | orders.read | 100 | `resource.branch` thuộc [HCM,HN] của fixture, đã kiểm trùng user | ALLOW · READ_ONLY |
| `p-note` | orders.note | 100 | `resource.status` thuộc PAID, PARTIALLY_REFUNDED, REFUNDED | ALLOW · LOW_MUTATION |
| `p-review` | orders.refund | 300 | `args.amount > 500000` hoặc `resource.projected_refund > 500000` | REQUIRE_APPROVAL · HIGH_RISK |
| `p-small` | orders.refund | 100 | `args.currency == VND` và `user.role in [Manager,Admin]` và `resource.projected_refund <= 500000` | ALLOW · LOW_MUTATION |

Ví dụ kiểm thử với số dư đủ và không có lần hoàn trước. 500.000 được tự động xử lý. 500.001 cần duyệt. Thiếu scope luôn bị chặn kể cả với 1 ₫. Quy tắc bổ sung `args.amount > 1000000` với DENY ưu tiên 400 sẽ chặn trước `p-review`. Đây là ví dụ CRUD, không bật mặc định.

### 1.5. Thực thi tự động

```mermaid
sequenceDiagram
    autonumber
    participant A as Agent
    participant G as Gateway
    participant P as PostgreSQL
    participant R as Redis
    participant D as Orders
    participant W as Gateway worker
    A->>G: Tạo trace với hai danh tính
    G->>P: Gắn trace với agent và user
    A->>G: Chat theo trace nếu cần
    G->>G: Giữ ngân sách, gọi model, quyết toán và audit
    A->>G: Execute với trace và khóa yêu cầu
    G->>G: Xác thực, kiểm schema, scope và hash
    G->>P: Tìm yêu cầu cũ theo khóa
    alt Đã có yêu cầu giống hệt
        G-->>A: Trạng thái hoặc kết quả đã lưu
    else Yêu cầu mới
        G->>D: Đọc metadata đơn trong phạm vi
        D-->>G: Chi nhánh, trạng thái, số dư và version
        G->>P: Khóa trace, kiểm lại khóa và quyền
        G->>R: Kiểm số lần lặp nguyên tử
        G->>P: Commit quyết định ALLOW, job READY và audit
        W->>P: Nhận job và ghi ý định gửi
        W->>D: Gọi adapter cố định với khóa thực thi
        D-->>W: Kết quả hoặc biên nhận bền vững
        W->>P: Commit kết quả và audit
        G-->>A: 200 nếu xong trong 2 giây, còn lại 202
    end
```

Đọc metadata là thao tác phục vụ kiểm quyền, không trả dữ liệu cho agent. Adapter đọc chi tiết dùng GET có điều kiện theo version. Nếu policy từ chối, chỉ ghi quyết định và audit, trả 403. Cả hai nhánh dùng chung pipeline thực thi. Client ngắt kết nối sau commit không hủy công việc.

### 1.6. Chờ duyệt và thực thi

```mermaid
sequenceDiagram
    autonumber
    participant A as Agent
    participant G as Gateway
    participant P as PostgreSQL
    participant H as Người duyệt
    participant R as Redis
    participant W as Gateway worker
    participant D as Orders
    A->>G: Yêu cầu hoàn 600000 VND
    G->>G: Xác thực, tra đơn, kiểm lặp và policy
    G->>P: Commit snapshot, ticket PENDING và audit
    G-->>A: 202 PENDING_APPROVAL và URL poll
    H->>G: Xem phiếu, hash, số dư và version
    H->>G: Approve với If-Match và hash đã xem
    G->>R: SET NX PX với token riêng
    G->>P: Khóa dòng và kiểm version, hạn, SoD, hash
    alt Đã hết hạn
        G->>P: Commit EXPIRED và audit
        G-->>H: 409 TICKET_EXPIRED
    else Đủ điều kiện
        G->>P: Commit APPROVED, chữ ký quyết định, job READY và audit
        G-->>H: 202 APPROVED
    end
    G->>R: Chỉ xóa nếu còn sở hữu khóa
    opt Job đã được duyệt
        W->>P: Claim, APPROVED sang EXECUTING
        W->>W: Kiểm quyền, version, hash và quyết định
        W->>D: POST refund với Idempotency-Key bằng ticket_id
        D->>D: Khóa đơn, kiểm lại, ghi sổ và biên nhận
        D-->>W: Biên nhận hoặc mất phản hồi
        W->>P: Ghi trạng thái cuối hoặc chờ đối soát
    end
    A->>G: Poll bằng hai danh tính ban đầu
    G-->>A: Tiến độ hoặc kết quả đã lọc
```

Người duyệt quyết định trên đúng snapshot đã xem. Gateway tự gọi dịch vụ nội bộ. Agent không có endpoint kích hoạt phiếu đã duyệt. Chọn polling cho MVP, không nhận callback URL tùy ý.

## 2. Tổ chức mã nguồn

Các thư mục chính trong repository hiện hành.

```text
agent-governance-gateway/
├── README.md
├── ARCHITECTURE.md
├── VERIFICATION.md
├── Gateway.sln
├── contracts/                  # Gateway, Console và Orders API
├── gateway-api/
│   ├── src/
│   │   ├── Gateway.Domain/     # Quy tắc, trạng thái, chuẩn hóa JSON
│   │   ├── Gateway.Application/ # Lệnh, truy vấn và giao diện provider
│   │   ├── Gateway.Infrastructure/
│   │   └── Gateway.Api/        # HTTP, phiên và tiến trình nền
│   └── tests/Gateway.UnitTests/
├── mock-downstream-api/        # Dịch vụ đơn hàng giả lập
├── agent-runtime/
│   └── src/agent_runtime/      # CLI, MCP và bộ lọc đầu vào
├── ops-console/
│   ├── public/
│   ├── src/
│   └── tests/                  # Kịch bản Playwright
├── infra/                     # Compose, khởi tạo và script vận hành
├── tests/                     # Kiểm thử tích hợp Python
├── docs/
│   ├── OPERATIONS.md
│   ├── desktop/
│   └── UML/
└── .github/workflows/
```

Domain chứa các quy tắc và kiểu dữ liệu nghiệp vụ. Application định nghĩa lệnh, truy vấn và giao diện kết nối. Infrastructure xử lý lưu trữ, xác thực và giao tiếp ngoài tiến trình. API ghép các thành phần và tiếp nhận HTTP.

Dịch vụ đơn hàng dùng mô hình dữ liệu riêng. Python và React giao tiếp với Gateway qua HTTP. Khóa cục bộ, dependency cache và sản phẩm biên dịch nằm ngoài Git.

| Điểm vào | Nội dung |
| --- | --- |
| [Program.cs](gateway-api/src/Gateway.Api/Program.cs) | Đăng ký dịch vụ và tiến trình nền |
| [Sessions.cs](gateway-api/src/Gateway.Api/Sessions.cs) | Đăng nhập và quản lý phiên |
| [Approvals.cs](gateway-api/src/Gateway.Infrastructure/Approvals.cs) | Xét duyệt và kiểm tra người quyết định |
| [Dispatch.cs](gateway-api/src/Gateway.Infrastructure/Dispatch.cs) | Nhận công việc, gửi lệnh và đối soát |
| [ModelRouter.cs](gateway-api/src/Gateway.Infrastructure/ModelRouter.cs) | Chọn mô hình và adapter |
| [Ledger.cs](gateway-api/src/Gateway.Infrastructure/Ledger.cs) | Ghi nhật ký và kiểm tra mốc đối chứng |
| [Store.cs](gateway-api/src/Gateway.Infrastructure/Store.cs) | Lược đồ và thao tác lưu trữ |

## 3. Thiết kế dữ liệu và khóa Redis

Phần này lưu đặc tả dữ liệu ban đầu. Bản triển khai có một số khác biệt về kiểu lưu hash, cột mảng công cụ và ràng buộc bảng. Tra [ERD quản trị](docs/UML/png/ERD_01_Governance.png), [ERD nghiệp vụ](docs/UML/png/ERD_02_Business.png) và [Store.cs](gateway-api/src/Gateway.Infrastructure/Store.cs) khi làm việc với cơ sở dữ liệu hiện hành.

### 3.1. Quy ước PostgreSQL 16

Đặc tả vật lý dưới đây dùng `!` ngầm định NOT NULL, `?` cho phép NULL, `PK` khóa chính, `U` unique, `I` B-tree, `→` FK với RESTRICT khi xóa. Mỗi PK/U có index riêng. `ts` là `timestamptz(6)` UTC, `h32` là `bytea` đúng 32 byte, `id` là `uuid` do ứng dụng sinh ngẫu nhiên, `v` là `bigint NOT NULL DEFAULT 1 CHECK (>0)`. Mọi `version v` là concurrency token của EF Core, cập nhật có điều kiện theo bản đã đọc và tăng 1. Trường thời gian tạo lấy từ DB. Các trường trạng thái là text có CHECK theo tập được liệt kê. Không cascade lịch sử. [Cơ chế concurrency token của EF Core](https://learn.microsoft.com/en-us/ef/core/saving/concurrency).

**Bảy bảng chính trong database governance**

```text
agents
  agent_id varchar(64) PK, display_name varchar(120), key_hash h32 U,
  pepper_kid varchar(40), active boolean DEFAULT false, can_chat boolean DEFAULT false,
  daily_budget_usd numeric(14,6), max_cost_per_trace numeric(14,6),
  loop_limit smallint DEFAULT 3, created_at ts, updated_at ts, version v
  CHECK 0 <= max_cost_per_trace <= daily_budget_usd, loop_limit BETWEEN 1 AND 20
  I(active, agent_id)

tool_registry
  tool_name varchar(80) PK, required_scope varchar(80) U, method varchar(4),
  route_template varchar(180), adapter varchar(40), args_schema jsonb,
  base_risk text, enabled boolean DEFAULT false, policy_epoch v,
  created_at ts, updated_at ts, version v
  U(method, route_template), I(enabled, tool_name)
  CHECK method IN (GET,POST), args_schema is object, base_risk in risk set

policies
  policy_id varchar(64) PK, tool_name varchar(80) → tool_registry.tool_name,
  name varchar(120), priority integer, predicate jsonb, decision text, risk_tier text,
  enabled boolean DEFAULT false, created_at ts, updated_at ts, deleted_at ts?,
  updated_by id → principals.user_id, version v
  U(tool_name, priority) WHERE enabled AND deleted_at IS NULL
  I(tool_name, priority DESC, policy_id) WHERE enabled AND deleted_at IS NULL
  I(updated_by), CHECK priority BETWEEN 0 AND 100000, predicate is object
  CHECK deleted_at IS NULL OR enabled = false

approval_tickets
  ticket_id id PK, operation_id id U → operations.operation_id,
  trace_id id → traces.trace_id, agent_id varchar(64) → agents.agent_id,
  requested_by_user_id id → principals.user_id, branch varchar(40),
  idempotency_key id U, tool_name varchar(80) → tool_registry.tool_name,
  policy_id varchar(64) → policies.policy_id, policy_version bigint,
  frozen_payload bytea, payload_hash h32, envelope_mac h32, mac_kid varchar(40),
  ai_rationale varchar(1000), status text DEFAULT PENDING,
  created_at ts, expires_at ts, decided_at ts?, approver_id id? → principals.user_id,
  approver_version bigint?, decision_reason varchar(500)?, decision_mac h32?,
  started_at ts?, finished_at ts?, failure_code varchar(64)?, version v
  I(branch, status, expires_at, ticket_id), I(trace_id), I(approver_id, decided_at)
  I(expires_at, ticket_id) WHERE status = PENDING
  CHECK expires_at > created_at, approver_id IS NULL OR approver_id <> requested_by_user_id
  CHECK octet_length(frozen_payload) BETWEEN 2 AND 16384

execution_results
  execution_id id PK, operation_id id U → operations.operation_id,
  ticket_id id? U → approval_tickets.ticket_id, downstream_key id U,
  status text, attempt_count integer DEFAULT 0, next_attempt_at ts,
  lease_owner id?, lease_until ts?, fence bigint DEFAULT 0,
  send_deadline ts, dispatched_at ts?, downstream_status smallint?,
  receipt_id id?, response_body jsonb?, response_hash h32?, error_code varchar(64)?,
  created_at ts, updated_at ts, finished_at ts?, version v
  I(next_attempt_at, execution_id) WHERE status IN (READY,RECONCILING)
  I(lease_until) WHERE status = RUNNING
  CHECK status IN (READY,RUNNING,RECONCILING,SUCCEEDED,FAILED)
  CHECK attempt_count >= 0, fence >= 0, downstream_status BETWEEN 100 AND 599 if present
  CHECK downstream_key = COALESCE(ticket_id, operation_id)

audit_logs
  seq bigint PK, event_id id U, trace_id id → traces.trace_id,
  operation_id id? → operations.operation_id, ticket_id id? → approval_tickets.ticket_id,
  event_type varchar(64), actor_type varchar(16), actor_id varchar(80),
  occurred_at ts, event_data jsonb, canonical_event_json bytea,
  prev_hash h32, entry_hash h32 U
  I(trace_id, seq), I(operation_id, seq), I(ticket_id, seq), I(occurred_at, seq)
  CHECK seq > 0, actor_type IN (USER,AGENT,WORKER,SYSTEM), event_data is object
  Immutable. seq allocated from locked ledger_heads row, never from a sequence.

llm_usage_logs
  usage_id id PK, trace_id id → traces.trace_id, agent_id varchar(64) → agents.agent_id,
  user_id id → principals.user_id, idempotency_key id U, request_hash h32,
  task_tier text, provider varchar(40), model varchar(100), price_version varchar(40),
  input_rate bigint, output_rate bigint, input_bound integer, output_limit integer,
  budget_day date, reserved_micros bigint, actual_micros bigint?,
  input_tokens integer?, output_tokens integer?, status text, provider_request_id varchar(160)?,
  response_ciphertext bytea?, response_kid varchar(40)?, purge_at ts?,
  error_code varchar(64)?, created_at ts, sent_at ts?, settled_at ts?, version v
  U(provider, provider_request_id) WHERE provider_request_id IS NOT NULL
  I(agent_id, budget_day, status), I(trace_id, status), I(status, created_at)
  CHECK task_tier IN (cheap_fast,reasoning)
  CHECK status IN (RESERVED,SENT,SETTLED,RELEASED,UNKNOWN,BLOCKED)
  CHECK rates, token counts and costs >= 0 when present
```

**Bảng hỗ trợ bảo đảm tính nhất quán**

```text
principals
  user_id id PK, role varchar(40), department varchar(40), branch varchar(40),
  permissions text[], active boolean, updated_at ts, version v
  I(branch, department, role)

agent_tools
  agent_id varchar(64) → agents.agent_id, tool_name varchar(80) → tool_registry.tool_name
  PK(agent_id, tool_name), I(tool_name, agent_id)

traces
  trace_id id PK, kind text, agent_id varchar(64)? → agents.agent_id,
  user_id id? → principals.user_id, created_at ts, expires_at ts
  CHECK kind IN (RUN,OPS,SYSTEM), expires_at > created_at
  CHECK kind <> RUN OR both identities present
  U(trace_id, agent_id, user_id), I(agent_id, created_at), I(user_id, created_at)

operations
  operation_id id PK, trace_id id, agent_id varchar(64), requested_by_user_id id,
  FK(trace_id, agent_id, requested_by_user_id) → traces(trace_id, agent_id, user_id)
  idempotency_key id U, request_hash h32, tool_name varchar(80) → tool_registry.tool_name,
  tool_version bigint, policy_epoch bigint, policy_id varchar(64)? → policies.policy_id,
  policy_version bigint?, decision text, risk_tier text, reason_code varchar(64),
  user_version bigint, agent_version bigint, delegation_expires_at ts,
  delegated_permissions text[], branch varchar(40), resource_id varchar(64),
  resource_version bigint?, resource_snapshot jsonb?, case_id id?,
  frozen_payload bytea, payload_hash h32, ai_rationale varchar(1000),
  envelope_mac h32, mac_kid varchar(40), created_at ts, loop_counted boolean
  I(trace_id, tool_name, payload_hash) WHERE loop_counted
  I(agent_id, requested_by_user_id, created_at), I(policy_id), I(resource_id, case_id)
  Immutable after insert. U(operation_id, trace_id, agent_id, requested_by_user_id, idempotency_key)

ledger_heads
  ledger_id smallint PK CHECK = 1, last_seq bigint CHECK >= 0, last_hash h32, updated_at ts
  Initial row (1, 0, 32 zero bytes, creation time)

checkpoints
  seq bigint PK → audit_logs.seq, entry_hash h32, signed_at ts, kid varchar(40),
  signature bytea, witness_receipt text U
  Append-only local copy of an independent receipt.
```

- FK ghép từ ticket sang cùng bộ năm cột unique của operations. FK ghép của usage sang traces như operations. Ràng buộc trigger kiểm tool, snapshot, payload, hash, policy, branch, rationale và dấu MAC của ticket trùng operation, ticket chỉ tạo cho REQUIRE_APPROVAL. Khi có ticket, execution phải tham chiếu đúng cặp ticket và operation. Chỉ ALLOW có execution thiếu ticket. Khóa yêu cầu do client cấp là UUID duy nhất trong từng API tool hoặc chat, tách biệt với downstream_key.
- Tập risk gồm `READ_ONLY, LOW_MUTATION, HIGH_RISK, FORBIDDEN`. Cặp hợp lệ là ALLOW với READ_ONLY hoặc LOW_MUTATION, REQUIRE_APPROVAL với HIGH_RISK, DENY với FORBIDDEN. Registry quy định read chỉ đọc, note/refund là mutation. Không cho cấu hình ALLOW/READ_ONLY cho mutation. Scope tương ứng bằng tool_name. Mọi thay đổi agent_tools tăng version agent. Policy sửa tại chỗ, mỗi lần ghi lưu cả hai phiên bản rule trong audit. Xóa mềm và cấm tái sử dụng ID.
- Trigger kiểm chuyển trạng thái theo phần 5. PENDING và EXPIRED không có người quyết định. REJECTED hoặc nhánh đã duyệt bắt buộc có người, version, thời điểm, lý do và MAC quyết định. `decided_at < expires_at`. EXECUTING và hai kết quả thi hành có started_at. Chỉ trạng thái cuối có finished_at. FAILED có mã lỗi. Cấm cập nhật cột snapshot. Quyền UPDATE giới hạn theo cột, cấm DELETE và TRUNCATE với role ứng dụng.
- Job RUNNING có đủ lease_owner và lease_until. Trạng thái cuối chỉ ghi một lần, job thành công phải có hash kết quả. LLM SETTLED phải có actual, token và settled_at. RELEASED/BLOCKED tính 0. Usage giữ trạng thái UNKNOWN cho khoản chưa rõ. Dữ liệu phản hồi chat mã hóa xác thực có AAD là usage_id và trace_id, xóa ciphertext sau 15 phút, vẫn giữ khóa chống gọi trùng. Không lưu nội dung prompt. MVP dùng dữ liệu giả, lịch lưu trữ nghiệp vụ thật cần chốt riêng.

### 3.2. Sổ nghiệp vụ của mock

```text
orders
  order_id varchar(64) PK, branch varchar(40), department varchar(40),
  status text, currency char(3) CHECK = VND, paid_amount bigint, refunded_amount bigint,
  payment_ref varchar(80), version v, updated_at ts
  CHECK 0 <= refunded_amount <= paid_amount <= 9007199254740991
  CHECK status IN (PAID,PARTIALLY_REFUNDED,REFUNDED,CANCELLED)
  I(branch, department, order_id)

receipts
  downstream_key id PK, order_id varchar(64) → orders.order_id,
  tool_name varchar(80), command_hash h32, http_status smallint,
  result jsonb, recorded_at ts
  I(order_id, recorded_at)

refunds
  refund_id id PK, case_id id U, order_id varchar(64) → orders.order_id,
  downstream_key id U → receipts.downstream_key, amount bigint CHECK > 0,
  balance_before bigint, balance_after bigint, ticket_id id? U, created_at ts
  CHECK balance_before - amount = balance_after AND balance_after >= 0
  I(order_id, created_at)

notes
  note_id id PK, order_id varchar(64) → orders.order_id,
  downstream_key id U → receipts.downstream_key, body varchar(500), created_at ts
  I(order_id, created_at)
```

`case_id` là mã hồ sơ hoàn ổn định do hệ thống nghiệp vụ cấp. Fixture local chứa ánh xạ bất biến `case_id → order_id, amount, reason_code`. Mock kiểm ánh xạ trong giao dịch. Agent chỉ được chọn hồ sơ hợp lệ đã cấp cho đơn. Một hồ sơ chỉ cho một lần hoàn thành công. Tạo hồ sơ, xét khiếu nại, đổi phương thức nhận và hạch toán ngân hàng nằm ngoài ba endpoint. Trong production phải có nguồn hồ sơ tin cậy thay fixture.

### 3.3. Redis 7 và tính nguyên tử

Ký hiệu `<a>` là agent_id, `<t>` là trace UUID, `<d>` là ngày UTC dạng YYYYMMDD, `<h>` là hash hex chữ thường, `<u>` là usage_id. Ngoặc nhọn trong key là ký tự thật để các key cùng agent vào một hash slot. Redis phục vụ quyết định nhanh. PostgreSQL lưu đủ dữ liệu để khôi phục sau mất cache.

| Key chính xác | Giá trị | TTL và thao tác |
|---|---|---|
| `agg:lock:ticket:{<ticket_id>}` | Token ngẫu nhiên 128 bit riêng cho lần giữ khóa | `SET NX PX 10000`. Lua so token rồi DEL. Không gia hạn, transaction timeout 3 giây |
| `agg:{<a>}:usd:day:<d>` | Số micro-USD đã dùng và đang giữ | `PEXPIREAT` tại 00:00 UTC ngày kế tiếp cộng 48 giờ |
| `agg:{<a>}:usd:trace:<t>` | Tổng micro-USD của trace qua cả nửa đêm | Hết hạn trace cộng 48 giờ |
| `agg:{<a>}:hold:<u>` | Số giữ, ngày, trace, trạng thái | Hết hạn lúc 00:00 UTC ngày kế tiếp cộng 48 giờ. Khôi phục từ DB khi cần |
| `agg:{<a>}:loop:<t>:<tool_name>:<h>` | Số yêu cầu phân biệt đã nhận | Hết hạn trace cộng 5 phút, không trượt khi tăng |
| `agg:{<a>}:runs:<d>` | Số trace RUN được tạo trong ngày | 00:00 UTC ngày kế tiếp cộng 1 giờ. Giới hạn mẫu 100 trace/agent/ngày |

**Thứ tự khóa**

 Transaction ngắn READ COMMITTED. Luôn lấy các khóa cần thiết theo thứ tự agent → principals (UUID tăng dần) → tool_registry → trace → ticket → execution hoặc usage → ledger_heads. Quyền đọc cấu hình dùng FOR SHARE. Cập nhật policy khóa độc quyền dòng tool trước khi sửa rule. Quyết định ngân sách và tạo trace khóa FOR UPDATE dòng agent ngay từ đầu. Nhận tool khóa dòng trace. Worker lấy danh sách ID ứng viên rồi khóa theo thứ tự trên, bỏ qua dòng đã khóa khi tranh job. Tách quét và cập nhật để tránh đảo thứ tự. Không giữ transaction trong lúc gọi HTTP. Redis là I/O ngắn có timeout 100 ms trong bước tính hạn mức. [Khóa dòng PostgreSQL](https://www.postgresql.org/docs/16/explicit-locking.html) và [SKIP LOCKED](https://www.postgresql.org/docs/16/sql-select.html).

**Chống lặp**

 Sau kiểm danh tính và schema, tìm khóa cũ trước cả ABAC trên snapshot mới. Khi có tranh chấp, kiểm lại khóa trong transaction. Lua đồng bộ counter theo số operation `loop_counted=true` đã commit cho bộ ba, rồi tăng nếu còn suất. Mặc định nhận lần 1–3, lần 4 trả 429. Tính cả quyết định từ chối do policy sau khi đã đếm. Request HTTP retry cùng khóa không đếm. Đổi trace không bỏ được ngân sách ngày, giới hạn số trace hoặc kiểm cộng dồn theo đơn. Runtime dừng sau tối đa 8 lượt model/trace. Gateway cũng kiểm giới hạn 8 qua usage đã giữ hoặc đã gửi trong cùng khóa agent. [Tính nguyên tử của Redis Lua](https://redis.io/docs/latest/develop/programmability/eval-intro/).

**Giữ và quyết toán chi phí**

 1 USD = 1.000.000 micro-USD. Đổi cấu hình numeric sang số nguyên chính xác. Mỗi rate là micro-USD trên 1.000 token. Mỗi chiều làm tròn lên độc lập. Giới hạn tổng dưới 2^53 để Lua so sánh chính xác, dùng số nguyên có kiểm tràn ở Gateway.

| Tier | Adapter mặc định | Input/output rate mẫu | Giới hạn input/output tính cả overhead |
|---|---|---|---|
| cheap_fast | mock-fast-v1 | 100 / 400 | 4.096 / 512 token |
| reasoning | mock-reason-v1 | 1.000 / 4.000 | 8.192 / 2.048 token |

1. Chọn model theo bảng server, không nhận giá hoặc model tùy ý. Đóng băng phiên bản giá. `reserve = ceil(input_bound × input_rate / 1000) + ceil(output_limit × output_rate / 1000)`. Phải bao gồm phí cố định và token nội bộ nếu có. Chỉ bật adapter thật khi biết cận trên được nhà cung cấp bảo đảm. Giá mẫu là giả lập.
2. Dưới khóa agent, kiểm idempotency, tổng DB ngày và trace. Cộng actual của SETTLED và reserved của RESERVED/SENT/UNKNOWN. Lấy ngày bằng đồng hồ DB lúc giữ chỗ, giữ cố định cả khi qua nửa đêm. Một Lua script kiểm kiểu, giới hạn, TTL trước khi ghi, khớp hai counter với tổng DB, kiểm cộng reserve không vượt cả hai trần, tạo hold và tăng cả hai hoặc từ chối toàn bộ. Đúng trần được nhận. Nếu Redis lỗi, rollback và trả 503. Khi bị chặn ghi BLOCKED và audit, trả 429.
3. Commit RESERVED và audit trước khi gọi. Chuyển có điều kiện RESERVED → SENT và commit ngay trước network. Chỉ chủ sở hữu chuyển thành công mới gửi. Tắt retry ngầm. Một request_id nhà cung cấp gắn một usage_id. Crash khi còn RESERVED quá 60 giây cho phép chuyển RELEASED bằng CAS. Sau SENT, mặc định giữ toàn bộ phí cho tới khi có bằng chứng.
4. Khóa agent và usage để quyết toán một lần. Ghi SETTLED theo phí thực hoặc RELEASED nếu xác nhận không tính phí. Lua cập nhật cả hai tổng theo trạng thái DB dự kiến sau commit, đảm bảo gọi lại cùng usage không trừ hai lần. Timeout sau gửi chuyển UNKNOWN, tra nhà cung cấp sau 30 giây, 2 phút, 10 phút, sau đó cảnh báo và giữ tiền cho đến khi đối soát. Cấm tự gửi lại chat. Nếu thực phí vượt dự phòng, ghi đúng phí, tắt adapter và cảnh báo.
5. PostgreSQL và Redis không có commit chung. Mọi lần nhận yêu cầu đều tính lại tổng có index dưới cùng khóa trước Lua. DB rollback sau Lua, Redis restart hoặc mất key chỉ tạo sai lệch tạm thời. Bộ đếm và hold được khôi phục từ dữ liệu bền vững trước lần cấp phép kế tiếp. Nếu hold không có usage đã commit, script loại bỏ hold mồ côi dưới khóa agent. Khi chốt sau TTL, chỉ cập nhật DB cho bucket đã qua hạn lưu Redis. Redis lỗi khi chốt chi phí vẫn ghi DB và đánh dấu cần đồng bộ qua audit. Với cùng agent, chấp nhận tuần tự hóa bước nhận và chốt, không tuần tự hóa lúc chờ model.

**Ví dụ**

 Agent có 5 USD/ngày và 0,10 USD/trace. Khi trace còn 600 micro-USD, hai lời gọi cùng cần giữ 400, chỉ một lời gọi được gửi. Nếu thực phí là 250, trace còn 350. Nếu không có phản hồi, chỉ còn 200 khả dụng.

## 4. Hợp đồng REST API

### 4.1. Quy ước giao tiếp

Bản HTTPS dùng `https://localhost:8443`. Ví dụ dưới đây thuộc đặc tả ban đầu. Khi tích hợp, dùng schema trong các tệp OpenAPI hiện hành. Body UTF-8 `application/json`. Lỗi `application/problem+json`. Mọi phản hồi mang `X-Trace-Id` và `Cache-Control: no-store`. ID viết UUID dạng chuẩn trừ `agent_id, tool_name, policy_id, order_id`. Thời gian RFC 3339 UTC. Cấm field lạ, header danh tính trùng, JSON có tên thuộc tính trùng, body vượt 16 KiB cho tool hoặc 64 KiB cho chat. MIME sai trả 415, quá lớn trả 413. GET và DELETE không nhận body.

| Ký hiệu | Header bắt buộc | Áp dụng |
|---|---|---|
| A | `Authorization: Bearer <delegated_user_jwt>`, `X-Agent-Id: billing-agent`, `X-Agent-Key: <secret>` | Tạo trace và API của agent |
| T | `X-Trace-Id: 491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4` | Trace do server cấp, phải trùng chủ sở hữu |
| K | `Idempotency-Key: 075fced9-efed-441d-b064-1af67290d121` | UUID mới mỗi ý định tool hoặc chat, giữ nguyên khi retry |
| O | `Authorization: Bearer <ops_access_jwt>` | Mọi API console, kiểm quyền theo tác vụ |
| V | `If-Match: "1"` | Version mạnh lấy từ ETag của GET chi tiết, thiếu trả 428, sai trả 412 |

Mọi POST/PUT có body cần Content-Type. Console dùng trace gốc từ ticket khi quyết định, còn thao tác quản trị được cấp trace OPS. Thất bại trước xác thực tạo trace SYSTEM không tin ID client. Danh sách hỗ trợ `limit` mặc định 50, từ 1 đến 100, `cursor` opaque có MAC ràng buộc bộ lọc, quyền và vị trí cuối, hết hạn sau 10 phút. Mẫu chung `{"items":[],"next_cursor":null}`. Không lộ sự tồn tại tài nguyên ngoài phạm vi qua lỗi 404.

```json
{
  "type": "urn:agg:error:ticket-expired",
  "title": "Phiếu đã hết hạn",
  "status": 409,
  "code": "TICKET_EXPIRED",
  "trace_id": "491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4",
  "retryable": false
}
```

| HTTP | Nghĩa và quy tắc retry |
|---|---|
| 200 / 201 / 204 | Đã trả kết quả hoặc tài nguyên / đã tạo / đã xóa mềm |
| 202 | Đã lưu bền vững, poll URL trong Location sau Retry-After 2 giây |
| 400 / 401 | Sai schema hoặc claim trong body / thông tin xác thực thiếu, sai hoặc hết hạn |
| 403 | `SCOPE_DENIED, DELEGATION_MISMATCH, ABAC_DENIED, DEFAULT_DENY, POLICY_DENY, SELF_APPROVAL, MFA_REQUIRED`. Tool bị chặn trả thêm decision, policy_id, risk_tier |
| 404 | Không thấy hoặc ngoài phạm vi |
| 409 | `KEY_REUSE, TICKET_BUSY, TICKET_EXPIRED, ALREADY_DECIDED, RESOURCE_CHANGED, POLICY_CHANGED, CASE_ALREADY_REFUNDED, PAYLOAD_INTEGRITY, RESULT_PURGED`. Chỉ BUSY tự thử lại sau khi đọc trạng thái |
| 412 / 428 | Version cũ / thiếu điều kiện. Đọc lại chi tiết, yêu cầu con người xác nhận lại |
| 429 | `LOOP_LIMIT, RUN_LIMIT, TURN_LIMIT, DAILY_BUDGET, TRACE_BUDGET`. Trả thêm `reset_at` hoặc null. Chỉ gửi Retry-After nếu có thời điểm mở lại xác định |
| 502 / 503 | Phụ thuộc xác nhận thất bại / chưa thể tiếp nhận an toàn. Nếu chưa rõ đã gửi, xem trạng thái tài nguyên trước mọi lần gửi lại |

`If-Match` tuân theo [HTTP conditional requests, RFC 9110](https://www.rfc-editor.org/rfc/rfc9110.html#name-if-match). Khi phiếu đã hết hạn hoặc đã quyết định, ưu tiên lỗi trạng thái 409. Sai version của bản còn có thể thao tác trả 412.

### 4.2. Trace, thực thi công cụ và truy vấn kết quả

**POST /v1/traces** · A · body `{}`. Server tạo UUID, kiểm giới hạn ngày, cấp thời gian nhận lệnh mới 30 phút. Hết hạn trace không ngăn chủ sở hữu có token còn hiệu lực đọc kết quả. Nếu mất phản hồi tạo trace, trace mồ côi hết hạn tự nhiên và vẫn tính vào hạn mức.

```json
{"trace_id":"491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4","expires_at":"2026-12-28T16:30:00Z"}
```

Trả 201. **POST /v1/gateway/tools/execute** · A + T + K. Tool có đúng một object args. `ai_rationale` là tóm tắt lý do nghiệp vụ 1–1.000 ký tự đã lọc dữ liệu nhạy cảm, không yêu cầu suy luận nội bộ của model.

```json
{
  "tool_name":"orders.refund",
  "args":{
    "order_id":"ORD-1001",
    "case_id":"cd710278-72e8-4241-a502-4ef5a261b801",
    "amount":600000,
    "currency":"VND",
    "reason_code":"RETURN"
  },
  "ai_rationale":"Hồ sơ trả hàng đã được tiếp nhận."
}
```

| Tool | Args bắt buộc, ngoài các trường này đều bị từ chối | `result` khi thành công |
|---|---|---|
| orders.read | `{"order_id":"ORD-1001"}` | `{"order_id":"ORD-1001","status":"PAID","paid_amount":1200000,"refunded_amount":0,"currency":"VND","version":7}` |
| orders.note | `{"order_id":"ORD-1001","text":"Đã nhận hàng trả"}` | `{"order_id":"ORD-1001","note_id":"17409cc0-12e1-483e-9007-747503b250cd","version":8}` |
| orders.refund | Như mẫu, reason_code thuộc RETURN, DUPLICATE, SERVICE_FAILURE | `{"order_id":"ORD-1001","refund_id":"85d22966-f51c-48a1-b6aa-6c36d4ee127c","amount":600000,"currency":"VND","remaining":600000,"version":8}` |

`order_id` khớp `^ORD-[0-9]{1,20}$`. Note cần 1–500 ký tự sau kiểm tra không toàn khoảng trắng. Không tự đổi nội dung đã nhận. Tiền chỉ chấp nhận token JSON nguyên dương dạng thập phân không dấu, trong miền an toàn JCS. Trường bắt buộc không được null.

**200** khi tự động thực hiện xong. Ví dụ đọc đơn.

```json
{"operation_id":"0eab1068-e495-4d66-a188-a366bc40d1e3","trace_id":"491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4","decision":"ALLOW","policy_id":"p-read","risk_tier":"READ_ONLY","status":"EXECUTED","ticket_id":null,"result":{"order_id":"ORD-1001","status":"PAID","paid_amount":1200000,"refunded_amount":0,"currency":"VND","version":7}}
```

**202** khi chờ duyệt. `Location` trùng poll_url. Khi ALLOW mất hơn 2 giây, trả cùng dạng với `decision=ALLOW, status=EXECUTING, ticket_id=null, expires_at=null` và policy/risk tương ứng.

```json
{
  "operation_id":"d23f091e-6e59-488b-99dc-6050e006356b",
  "trace_id":"491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4",
  "ticket_id":"93c39a4d-17c9-4d85-93d1-77f38e48971a",
  "status":"PENDING_APPROVAL",
  "decision":"REQUIRE_APPROVAL",
  "policy_id":"p-review",
  "risk_tier":"HIGH_RISK",
  "expires_at":"2026-12-28T16:15:00Z",
  "poll_url":"/v1/operations/d23f091e-6e59-488b-99dc-6050e006356b",
  "poll_after_seconds":2
}
```

**GET /v1/operations/{operation_id}** · A + T · 200. Đọc theo agent + requester + trace, kiểm lại quyền đọc kết quả theo tool và chi nhánh. Trả cùng wrapper 200, thêm `error_code` và `reconciliation_required`. `result=null` đến khi EXECUTED. PENDING hiển thị PENDING_APPROVAL, sau đó APPROVED, EXECUTING, EXECUTED, FAILED, REJECTED hoặc EXPIRED. Khi RECONCILING trả EXECUTING và `reconciliation_required=true`. Chỉ poll, backoff 2, 4, 8 rồi 15 giây có jitter, dừng khi trạng thái cuối. Phản hồi POST cho khóa cũ thuộc cùng chủ và fingerprint khớp trả trạng thái hiện tại, 202 nếu còn chạy, 200 nếu đã kết thúc, 403 nếu là quyết định DENY. Khác fingerprint hoặc chủ trả 409 chung.

**403** khi thiếu quyền hoàn.

```json
{"type":"urn:agg:error:scope-denied","title":"Không có quyền hoàn tiền","status":403,"code":"SCOPE_DENIED","trace_id":"491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4","retryable":false,"decision":"DENY","risk_tier":"FORBIDDEN","policy_id":null}
```

### 4.3. Hàng đợi phê duyệt

**GET /v1/approvals?status=PENDING&branch=HCM&tool_name=orders.refund&limit=50** · O, approvals.read. `status` mặc định PENDING. Có thể thêm `trace_id, agent_id, cursor`. Ép branch theo quyền server. Sắp `expires_at, ticket_id` tăng dần. Trả 200. Mỗi item là phần tóm tắt của chi tiết sau, bỏ `frozen_payload, ai_rationale, resource, decision_reason, payload_hash, execution`.

**GET /v1/approvals/{ticket_id}** · O, approvals.read. Trả 200, `ETag: "1"`. Giá trị allowed_actions do server tính, có thể rỗng. Việc xem payload được audit.

```json
{
  "ticket_id":"93c39a4d-17c9-4d85-93d1-77f38e48971a",
  "operation_id":"d23f091e-6e59-488b-99dc-6050e006356b",
  "trace_id":"491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4",
  "status":"PENDING","version":1,"branch":"HCM","agent_id":"billing-agent",
  "requested_by_user_id":"d8e87b2e-8097-464e-a480-e48b57cd5385",
  "tool_name":"orders.refund","order_id":"ORD-1001","amount":600000,"currency":"VND",
  "risk_tier":"HIGH_RISK","policy_id":"p-review","policy_version":1,
  "created_at":"2026-12-28T16:00:00Z","expires_at":"2026-12-28T16:15:00Z",
  "resource":{"version":7,"paid_amount":1200000,"refunded_amount":0,"projected_refund":600000,"remaining_after":600000},
  "frozen_payload":{"amount":600000,"case_id":"cd710278-72e8-4241-a502-4ef5a261b801","currency":"VND","order_id":"ORD-1001","reason_code":"RETURN"},
  "payload_hash":"3aacdb02b57aade31bfbec9ebe0273c1a25e75dff3ab7992c043fa8284a2a279",
  "ai_rationale":"Hồ sơ trả hàng đã được tiếp nhận.",
  "approver_id":null,"decision_reason":null,"execution":null,"reconciliation_required":false,
  "allowed_actions":["APPROVE","REJECT"]
}
```

Sau khi duyệt, `allowed_actions=[]`. Trường `execution` dưới đây minh họa lúc đã gửi nhưng chưa có bằng chứng bên nhận ghi tiền. Khi đó `reconciliation_required=true` ở cấp phiếu. Khi có biên nhận thành công, trả `receipt_id`, `finished_at` và `status=SUCCEEDED` trong execution, đồng thời chuyển phiếu sang EXECUTED. Mã lỗi chỉ chứa lý do kỹ thuật đã lọc.

```json
{"status":"RECONCILING","downstream_key":"93c39a4d-17c9-4d85-93d1-77f38e48971a","attempt_count":1,"dispatched_at":"2026-12-28T16:03:00Z","next_attempt_at":"2026-12-28T16:03:06Z","receipt_id":null,"finished_at":null,"error_code":"RESPONSE_TIMEOUT"}
```

**POST /v1/approvals/{ticket_id}/approve** và **POST /v1/approvals/{ticket_id}/reject** · O + V, approvals.decide. Cả hai chỉ nhận hash đã xem và reason từ 1–500 ký tự. Không nhận args thay thế. Người quyết định lấy từ JWT. Phê duyệt trả 202, Location trỏ tới GET chi tiết phiếu. Từ chối trả 200 với `status=REJECTED`, version tăng 1, không có job. Mọi xung đột cần refresh. Retry sau mất kết nối đọc lại phiếu trước.

```json
{"expected_payload_hash":"3aacdb02b57aade31bfbec9ebe0273c1a25e75dff3ab7992c043fa8284a2a279","reason":"Đã đối chiếu hàng nhận và số tiền trên chứng từ."}
```

```json
{"ticket_id":"93c39a4d-17c9-4d85-93d1-77f38e48971a","status":"APPROVED","version":2,"poll_url":"/v1/approvals/93c39a4d-17c9-4d85-93d1-77f38e48971a","poll_after_seconds":2}
```

### 4.4. Quản lý chính sách

O cho mọi route. `policies.read` để xem, `policies.write` và MFA để thay đổi. Mẫu dưới là body tạo rule ví dụ trong môi trường kiểm thử. PUT thay toàn bộ trường ngoại trừ policy_id và tool_name bất biến, hai trường này vẫn phải khớp. `change_reason` bắt buộc và ghi vào audit.

```json
{
  "policy_id":"p-hard-limit","name":"Chặn hoàn trên một triệu",
  "tool_name":"orders.refund","priority":400,"enabled":true,
  "predicate":{"all":[{"field":"args.amount","op":"gt","value":1000000},{"field":"args.currency","op":"eq","value":"VND"}]},
  "decision":"DENY","risk_tier":"FORBIDDEN","change_reason":"Thử hạn mức tại chi nhánh mẫu"
}
```

| Route | Dữ liệu và kết quả |
|---|---|
| GET /v1/policies?tool_name=orders.refund&enabled=true | 200 danh sách rule theo ưu tiên giảm dần, có limit/cursor |
| GET /v1/policies/{policy_id} | 200 chi tiết và ETag. ID bị xóa trả 404 |
| POST /v1/policies | 201 chi tiết, ETag và Location. Trùng ID hoặc priority đang hoạt động trả 409 |
| PUT /v1/policies/{policy_id} | O + V, 200 chi tiết mới và ETag mới. Sai DSL trả 400, version cũ 412 |
| DELETE /v1/policies/{policy_id} | O + V, bắt buộc `X-Change-Reason` gồm 1–200 ký tự ASCII in được, 204. Xóa rule cuối khiến tool rơi vào default deny |

Chi tiết trả về đúng các trường tạo trừ change_reason, cộng `version, policy_epoch, updated_at, updated_by`. Ví dụ sau tạo.

```json
{"policy_id":"p-hard-limit","name":"Chặn hoàn trên một triệu","tool_name":"orders.refund","priority":400,"enabled":true,"predicate":{"all":[{"field":"args.amount","op":"gt","value":1000000},{"field":"args.currency","op":"eq","value":"VND"}]},"decision":"DENY","risk_tier":"FORBIDDEN","version":1,"policy_epoch":2,"updated_at":"2026-12-28T16:20:00Z","updated_by":"116336d5-0531-41af-b25c-99543957c658"}
```

### 4.5. Định tuyến mô hình, kiểm toán và chi phí

**POST /v1/gateway/llm/chat** · A + T + K, quyền llm.chat. Tối đa 32 messages, role user hoặc assistant. System prompt, schema tool và tham số mạng chỉ do server cấu hình. Gateway rà PII lần nữa trước khi chuyển provider. `max_output_tokens` từ 1 tới trần tier. Đầu ra tool_calls chỉ là đề nghị, phải qua execute với khóa mới.

```json
{"task_tier":"cheap_fast","messages":[{"role":"user","content":"Tra cứu đơn ORD-1001"}],"max_output_tokens":256}
```

```json
{"usage_id":"24ef7174-0940-48a0-af9c-45a0f4f1f3b7","trace_id":"491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4","status":"SETTLED","model":"mock-fast-v1","message":{"role":"assistant","content":"","tool_calls":[{"tool_name":"orders.read","args":{"order_id":"ORD-1001"}}]},"usage":{"input_tokens":100,"output_tokens":25,"cost_micros":20,"currency":"USD"}}
```

200 khi có kết quả. 202 nếu chưa rõ phí hoặc đang chạy, ví dụ `{"usage_id":"24ef7174-0940-48a0-af9c-45a0f4f1f3b7","status":"UNKNOWN","poll_url":"/v1/gateway/llm/usage/24ef7174-0940-48a0-af9c-45a0f4f1f3b7","poll_after_seconds":2}`. **GET /v1/gateway/llm/usage/{usage_id}** · A + T. Trả 200 theo object 200 phía trên với `message=null` khi chưa có hoặc đã xóa và `usage=null` nếu chưa quyết toán. POST lại cùng khóa sau xóa phản hồi trả 409 RESULT_PURGED. 429 không gửi provider.

```json
{"type":"urn:agg:error:daily-budget","title":"Đã chạm hạn mức ngày","status":429,"code":"DAILY_BUDGET","trace_id":"491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4","retryable":false,"reset_at":"2026-12-29T00:00:00Z"}
```

**GET /v1/audit/traces/{trace_id}?limit=50** · O, audit.read. Sắp seq tăng dần. Từ trace lọc ra từng sự kiện đã che dữ liệu. Không dùng các hàng riêng của một trace để xác minh chuỗi toàn cục. `seq` và các số thứ tự ledger trả dưới dạng chuỗi thập phân để tránh làm tròn trên JS.

```json
{"items":[{"seq":"108","occurred_at":"2026-12-28T16:00:00Z","trace_id":"491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4","event_type":"TICKET_CREATED","actor_type":"AGENT","actor_id":"billing-agent","operation_id":"d23f091e-6e59-488b-99dc-6050e006356b","ticket_id":"93c39a4d-17c9-4d85-93d1-77f38e48971a","event_data":{"tool_name":"orders.refund","policy_id":"p-review","risk_tier":"HIGH_RISK","decision":"REQUIRE_APPROVAL","amount":600000,"currency":"VND"}}],"next_cursor":null}
```

**GET /v1/audit/verify** · O, audit.verify. Không body. 200 khi hoàn thành kiểm tra kể cả phát hiện hỏng. Một lượt xác minh toàn bộ tại một thời điểm, lượt cạnh tranh trả 429. Không đọc được kho đối chứng cấu hình bắt buộc trả 503 `WITNESS_UNAVAILABLE`. Ở lab chưa cấu hình kho độc lập thì trả UNANCHORED. Không dùng màu xanh toàn vẹn cho phần chưa chứng thực.

```json
{"status":"PARTIAL","verified_through":"110","anchored_through":"108","snapshot_head":"110","unchecked_tail_count":2,"first_bad_seq":null,"reason_code":"UNANCHORED_TAIL","checked_at":"2026-12-28T16:00:30Z"}
```

```json
{"status":"BROKEN","verified_through":"106","anchored_through":"108","snapshot_head":"110","unchecked_tail_count":null,"first_bad_seq":"107","reason_code":"SEQ_GAP","checked_at":"2026-12-28T16:00:30Z"}
```

`unchecked_tail_count` đếm hàng đã kiểm liên kết nội bộ nhưng chưa có đối chứng ngoài. Với `VERIFIED`, head bằng anchored_through, count bằng 0 và reason_code null. Với `UNANCHORED`, anchored_through bằng "0" và reason_code là NO_WITNESS.

**GET /v1/finops/usage?day=2026-12-28&agent_id=billing-agent** · O, finops.read. Có thể lọc thêm trace_id, status và cursor. Trả tổng agent/ngày không bị thu nhỏ khi lọc trace, danh sách theo created_at giảm dần rồi usage_id. Mọi số tiền trong phản hồi tính bằng micro-USD.

```json
{"day":"2026-12-28","agent_id":"billing-agent","daily_budget_micros":5000000,"settled_micros":20,"held_micros":0,"remaining_micros":4999980,"items":[{"usage_id":"24ef7174-0940-48a0-af9c-45a0f4f1f3b7","created_at":"2026-12-28T15:59:58Z","trace_id":"491aa37c-5ab2-4562-9bd0-4d0e6cec0ab4","task_tier":"cheap_fast","model":"mock-fast-v1","input_tokens":100,"output_tokens":25,"reserved_micros":113,"actual_micros":20,"status":"SETTLED","error_code":null}],"next_cursor":null}
```

### 4.6. Ba route nội bộ

Chỉ service identity Gateway. Dùng `Authorization: Bearer <gateway_service_jwt>` ký riêng với `aud=mock-orders`, hạn tối đa 30 giây, `X-Trace-Id`, `X-Branch` và `X-Department` khớp claims. Gateway tự tạo toàn bộ header. Tắt redirect và proxy tùy biến. JWT lệnh ràng buộc method, path, branch, department, version, command_hash, downstream_key, ticket_id nếu có, requester, approver, quyết định, thời hạn gửi. Mock xác thực bằng public key. Token đọc không có quyền mutation.

| Route | Request | Response |
|---|---|---|
| GET /internal/orders/{id} | Không body. `view=metadata` để kiểm ABAC. `view=receipt&key={downstream_key}` để đối soát. Mặc định đọc chi tiết có If-Match | 200 chi tiết như orders.read hoặc metadata thêm branch, department và version. Receipt trả `{"found":true,"http_status":200,"result":{"order_id":"ORD-1001","note_id":"17409cc0-12e1-483e-9007-747503b250cd","version":8}}` hoặc `{"found":false}` sau khi đồng bộ với khóa đơn. 404 nếu sai phạm vi |
| POST /internal/orders/{id}/notes | `{"text":"Đã nhận hàng trả"}` | 200 result của orders.note |
| POST /internal/orders/{id}/refund | `{"case_id":"cd710278-72e8-4241-a502-4ef5a261b801","amount":600000,"currency":"VND","reason_code":"RETURN"}` | 200 result của orders.refund |

POST cần `Content-Type: application/json`, `If-Match: "7"` và `Idempotency-Key: <ticket_id hoặc operation_id>`. Path tạo từ order_id đã kiểm. Body là phần còn lại của args đã đóng băng, chuẩn hóa JCS. Hash lệnh tính trên JCS của method, path, version, toàn bộ args, branch và khóa. Với note hoặc refund thành công, mock trả thêm header `X-Receipt-Id` bằng downstream_key. GET tra cứu cũng trả header này nếu tìm thấy biên nhận. Trả 401 nếu signature sai, 403 nếu thiếu phê duyệt cần thiết, 409 nếu khóa trùng khác hash, hồ sơ đã hoàn hoặc số dư không đủ, 412 nếu version đổi. Gateway ánh xạ 412 từ mock thành RESOURCE_CHANGED. Không trả số tài khoản, payment_ref hay token ra ngoài.

## 5. Bảo mật, cạnh tranh và phục hồi

Các cơ chế dưới đây là yêu cầu của thiết kế. Kiểm thử đã chạy và các trường hợp chưa được kiểm chứng được liệt kê riêng trong [biên bản nghiệm thu](VERIFICATION.md).

### 5.1. Trạng thái, quyền chuyển và điểm quyết định

| Trước | Sau | Ai được chuyển | Điều kiện và thay đổi cùng commit |
|---|---|---|---|
| Chưa có | PENDING | ExecuteTool | REQUIRE_APPROVAL, snapshot, dấu MAC và TICKET_CREATED, chưa tạo job |
| PENDING | APPROVED | DecideTicket | Đủ quyền, SoD, hash, version và thời hạn hợp lệ, ghi quyết định, tạo đúng 1 job READY |
| PENDING | REJECTED | DecideTicket | Người có quyền từ chối, khác requester, đúng hash/version, còn hạn, lý do bắt buộc |
| PENDING | EXPIRED | ExpiryWorker hoặc DecideTicket | Giờ DB tại lần cập nhật ≥ expires_at |
| APPROVED | EXECUTING | DispatchWorker | Claim lần đầu, tăng fence, job RUNNING, lưu started_at |
| EXECUTING | EXECUTED | DispatchWorker hoặc Reconcile | Có biên nhận thành công đã xác minh, job SUCCEEDED, trả result |
| EXECUTING | FAILED | DispatchWorker hoặc Reconcile | Có bằng chứng không có hiệu ứng, job FAILED, mã lý do và audit |

Mọi chuyển khác bị từ chối ở domain và trigger DB. REJECTED, EXPIRED, EXECUTED và FAILED là trạng thái cuối. Chỉ ticket có state machine này. ALLOW trực tiếp đi qua job. `RECONCILING` là trạng thái của job con, ticket vẫn EXECUTING. Không mở lại phiếu sau từ chối hoặc hết hạn.

**Quyết định trong lúc cạnh tranh**

1. Xác thực người vận hành, kiểm branch, MFA, quyền và SoD ở server. Tra lại version người yêu cầu, trạng thái agent, order metadata và policy cho approve. Tra cứu mạng xảy ra trước transaction. Nếu snapshot cũ, trả 409, chặn approve, cho phép reject có lý do hoặc để phiếu hết hạn. Không tự thay payload mới trên phiếu cũ.
2. Lấy khóa Redis cho cả phê duyệt và từ chối. Nếu không lấy được trả 409 TICKET_BUSY. Redis lỗi trả 503. Dùng token riêng để giải phóng khóa trong finally. Redis chỉ giảm tranh chấp. Kể cả khi khóa mất do failover, DB vẫn phân xử. [Quyền sở hữu và thời hạn khóa Redis](https://redis.io/docs/latest/develop/clients/patterns/distributed-locks/).
3. Mở transaction, khóa theo phần 3, đọc lại các quyền, đối chiếu snapshot, chữ ký, SoD và version. Dùng cùng một giá trị thời gian DB lấy bằng `clock_timestamp()` tại câu cập nhật cuối sau khi đã chờ khóa. Cập nhật đúng một hàng với điều kiện ID, PENDING, version khớp, requester khác approver và thời điểm quyết định nhỏ hơn expires_at. Nếu đã hết hạn, commit EXPIRED và audit rồi mới trả 409. Không ném lỗi làm rollback việc đánh dấu hết hạn. [Thời gian thực trong PostgreSQL](https://www.postgresql.org/docs/16/functions-datetime.html).
4. `expires_at = min(created_at + 15 phút, delegation_expires_at, trace.expires_at)`. Tại đúng mốc, hết quyền duyệt. Hiệu lực duyệt lấy tại cập nhật thành công nếu transaction commit. Hết hạn sau quyết định không đảo ngược APPROVED. Worker quét PENDING quá hạn mỗi giây, lô 100, bỏ qua dòng bận. GET luôn tính lại allowed_actions theo giờ DB.
5. Tạo job và audit ngay trong giao dịch quyết định. Unique operation_id và ticket_id ngăn enqueue hai lần. Nếu ghi ledger hoặc insert job thất bại, rollback toàn bộ. Mất HTTP response sau commit thì đọc GET. Không lưu lại kết quả duyệt của người thắng như thể người thua đã duyệt thành công.

### 5.2. Chuẩn hóa, chống thay dữ liệu và giả mạo danh tính

- Dùng [JSON Canonicalization Scheme, RFC 8785](https://www.rfc-editor.org/rfc/rfc8785.html#section-3.2). Kiểm raw UTF-8 nghiêm ngặt trước deserialization, cấm BOM, duplicate key kể cả dạng escape tương đương, surrogate lẻ, NaN, Infinity, số ngoài miền an toàn và cấu trúc sâu trên 16. Đệ quy sắp tên thuộc tính theo code unit UTF-16 không phụ thuộc locale, giữ nguyên thứ tự mảng. Không normalize Unicode. Hai chuỗi nhìn giống nhau dạng NFC/NFD có thể khác hash. Tiền VND loại cả `600000.0` và `6e5` trước JCS. Dùng fixture chung giữa .NET và Python.
- `frozen_payload = UTF8(JCS(args))`. `payload_hash = SHA256(frozen_payload)`. Lưu byte gốc đã canonicalize, không tạo lại từ jsonb, text hiển thị hay thứ tự thuộc tính DTO. Khi duyệt và gửi, parse nghiêm ngặt, kiểm schema đúng version, so lại byte JCS, tính hash và so thời gian hằng với operation, ticket và hash người duyệt đã xem. Mẫu 600.000 ₫ ở phần 4 phải sinh hash đã cho.
- `request_hash` là SHA-256 của JCS gồm loại endpoint, agent_id, requester, trace và toàn bộ body hợp lệ. LLM dùng HMAC cho fingerprint có nội dung prompt nhằm hạn chế đoán ngược từ DB. Khóa cũ với nội dung khác luôn 409. Kiểm lại quyền đọc hiện tại trước khi trả kết quả cache, kể cả khi client POST lại bằng khóa cũ. Khi hai transaction insert cùng khóa, bên thua rollback, đọc hàng đã commit và so fingerprint. Không sinh job hoặc tăng lượt lần hai.
- Chỉ hash payload không phát hiện được việc sửa cả payload và hash. Dùng HMAC-SHA-256 với khóa ngoài DB theo `mac_kid` và tiền tố phiên bản. MAC yêu cầu bao gồm toàn bộ cột bất biến của operation trừ chính MAC, biểu diễn byte bằng hex, thời gian UTC 6 chữ số thập phân, số bigint có thể vượt miền JS bằng chuỗi, cộng ticket_id và expires_at đã cấp trước nếu có. MAC quyết định tách khóa, ràng buộc MAC yêu cầu, ticket_id, APPROVE/REJECT, version phiếu khi quyết định, approver, phiên bản quyền, thời điểm và lý do. Giữ khóa cũ ở chế độ verify cho tới khi kết thúc công việc. Chỉ component xác thực có quyền ký quyết định.
- Khi sai hash/MAC, dừng gửi, ghi INTEGRITY_MISMATCH và cảnh báo. PENDING bị chặn duyệt, để hết hạn. Job chưa gửi chuyển FAILED sau khi đã vào EXECUTING. Job có bằng chứng từng gửi chuyển đối soát chỉ đọc. Cấm tự sửa hash theo dữ liệu nghi ngờ.
- Tool output, note, rationale và model output đều là dữ liệu không tin cậy. Không ghép vào system prompt. Python che email, số điện thoại, token và dấu hiệu định danh trước lúc gọi chat, chặn mẫu yêu cầu bỏ qua chính sách, giới hạn lượt. Gateway kiểm lại độc lập. Không dùng nội dung model để cấp quyền. Console render text thuần, cấm HTML trong payload. Không tự mở URL trong note. Token console ở memory, CORS cho origin cụ thể, CSP giới hạn script, log chỉ chứa metadata đã chọn.

### 5.3. Giao dịch phân tán, trùng lệnh và sự cố khi gửi

**Ba điểm commit**

 T1 lưu yêu cầu, policy, ticket hoặc job và sự kiện. T2 nhận job, cập nhật ticket nếu cần, commit ý định gửi trước HTTP. T3 lưu biên nhận, kết quả cuối và audit. Với HITL còn có giao dịch quyết định giữa T1 và T2. Không khóa DB xuyên HTTP. Khoảng trống giữa các commit được xử lý bằng job bền vững và biên nhận phía dịch vụ.

- Quét mỗi 250 ms, lô tối đa 20. Claim bằng cập nhật có điều kiện trên version và trạng thái, gán lease 20 giây, owner UUID, tăng fence. Worker chỉ ghi kết quả nếu fence và owner còn khớp. Khi lease hết, worker khác nhận lại với fence cao hơn. Nếu đã có dispatched_at phải tra receipt trước. Worker cũ mất quyền ghi DB, nên mock vẫn phải chống trùng độc lập.
- Trước lần gửi đầu, kiểm snapshot, MAC, phê duyệt, membership, epoch, version đơn và hạn ủy quyền. Ngay trước network, commit `DISPATCH_INTENT`, dispatched_at và tăng attempt_count. `send_deadline` là min(hạn ủy quyền, thời điểm ALLOW hoặc APPROVED + 120 giây). Token dịch vụ không được vượt deadline. Tại thời điểm cấp lệnh phải còn quyền. Mỗi lần cấp lại token dùng cùng send_deadline. Nếu chưa từng gửi mà quá hạn thì đóng FAILED với SEND_WINDOW_EXPIRED. Thu hồi sau khi đã cấp có cửa sổ tối đa 30 giây trước khi mock chặn qua token. Muốn thu hồi tức thì cần kiểm quyền trực tuyến tại nơi thực hiện.
- Mock kiểm danh tính dịch vụ, khóa dòng order. Tra receipt theo khóa **trước khi kiểm version mới**. Cùng hash trả lại kết quả cũ, khác hash trả 409. Nếu chưa có, kiểm lại deadline theo giờ DB ngay dưới khóa, branch, department, trạng thái, hồ sơ, quyền phê duyệt nếu vượt ngưỡng, version và số dư. Ghi receipt, refund/note và cập nhật order.version cùng transaction. Unique vi phạm thì rollback toàn bộ rồi đọc receipt hoặc case đã có. Không đánh dấu lỗi giao dịch trước thành công của cùng khóa.
- Timeout HTTP 5 giây. GET đọc có thể lặp với version cũ nếu quyền còn hiệu lực. POST bị mất phản hồi, 5xx hoặc connection reset chuyển RECONCILING. Sau 1, 5, 20 giây có jitter, tra receipt theo khóa. Nếu tìm thấy hợp lệ thì kết thúc theo biên nhận. Nếu chưa có, chỉ gửi lại cùng khóa, cùng hash, cùng snapshot sau khi kiểm quyền và còn hạn. Tổng tối đa 3 lần gửi. Không tạo khóa mới khi retry.
- Receipt chưa có trong lúc lệnh có thể đang bay chưa chứng minh thất bại. Sau deadline, GET receipt phải lấy cùng khóa dòng đơn trên primary và kiểm giờ DB đã qua hạn. Lệnh đến trễ bắt buộc kiểm hạn sau khi lấy khóa. Chỉ lúc ấy kết quả absent mới đủ đóng FAILED. Trước đó, nếu có lệnh từng gửi và quyền đổi, chỉ tra cứu. Khi mock không liên lạc được, giữ EXECUTING, tra mỗi 60 giây, cảnh báo sau 2 phút, chuyển hàng đợi vận hành sau 15 phút. Không cho nút ép thành công hoặc chạy lại bằng mã mới.
- Crash sau khi ghi tiền trước T3 được khôi phục từ biên nhận. Crash ngay sau duyệt trước khi worker chạy vẫn có READY. Crash trước commit duyệt thì cả phiếu lẫn job chưa thay đổi. Nếu ledger lỗi sau khi downstream đã thành công, không phát sinh lệnh mới để bù. Khôi phục T3 bằng biên nhận cũ.

**Ví dụ cạnh tranh**

 Hai hồ sơ 300.000 ₫ cho cùng đơn version 7 cùng được ALLOW. Lệnh đầu ghi 300.000 và version 8. Lệnh sau bị 412 dù số dư còn đủ. Gateway đóng yêu cầu thứ hai với RESOURCE_CHANGED. Khi gửi ý định mới theo cùng case_id chưa hoàn và khóa client mới, Gateway đọc version 8, tổng đạt 600.000 và yêu cầu duyệt. Hai phiếu PENDING chưa giữ tiền. Quyết định có thể mất hiệu lực do thay đổi đơn, được thể hiện rõ trên console.

### 5.4. Ledger và phát hiện xóa dữ liệu

1. Trong cùng transaction với thay đổi nghiệp vụ, khóa hàng duy nhất ledger_heads sau cùng. `seq = last_seq + 1`, genesis là 32 byte 0. Từng sự kiện có event_id duy nhất. Canonical envelope gồm `schema_version, seq, event_id, trace_id, operation_id, ticket_id, event_type, actor_type, actor_id, occurred_at, event_data`. Giữ null tường minh, seq là chuỗi, thời gian UTC 6 chữ số thập phân. `entry_hash = SHA256(prev_hash_raw_32_bytes || canonical_event_json_UTF8)`. Không nối hai chuỗi hex. Append nhiều sự kiện theo thứ tự trong cùng lần khóa, cập nhật head rồi commit. Rollback không tạo lỗ seq.
2. Chỉ routine append có quyền INSERT và cập nhật head. Role API không sở hữu bảng, không UPDATE/DELETE/TRUNCATE ledger. Tách role đọc kiểm toán, migration và đối chứng. Mỗi bước ghi actor, lý do, phiên bản, hash, độ trễ và outcome cần thiết. Nhật ký ghi đủ lần thử và thay đổi, không sao chép JWT, prompt, nội dung note hoặc chi tiết tài khoản.
3. Chuỗi mẫu `TRACE_OPENED → LLM_RESERVED → LLM_SENT → LLM_SETTLED → TOOL_RECEIVED → POLICY_EVALUATED → TICKET_CREATED → TICKET_VIEWED → APPROVED → EXECUTION_CLAIMED → DISPATCH_INTENT → DOWNSTREAM_RESPONSE → EXECUTED`. Có nhánh AUTH_DENIED, LOOP_BLOCKED, DENIED, EXPIRED, REJECTED, RECONCILING, FAILED và POLICY_CHANGED. Mọi retry có attempt và downstream_key. Mất response ghi sự kiện mất phản hồi. Khi DB mất kết nối, Gateway trả 503 trước hiệu ứng mới và ghi sự cố qua log hạ tầng tách biệt.
4. Mỗi 60 giây hoặc 100 sự kiện, worker gửi `ledger_id, seq, entry_hash, signed_at, kid` tới kho đối chứng ngoài quyền ghi của DB. Dịch vụ độc lập kiểm checkpoint trước và phần nối tiếp, chỉ ký khi số thứ tự tăng hợp lệ, lưu biên nhận bất biến. Bản sao checkpoints local chỉ để tra nhanh. Lab mô phỏng bằng file append riêng quyền và khóa riêng. Đây chỉ là kiểm thử cơ chế khi cùng quản trị viên có thể sửa cả hai.
5. GET verify lấy checkpoint ngoài gần nhất trước khi mở snapshot REPEATABLE READ trên primary. Kiểm chữ ký, thời điểm, ID sổ và thứ tự checkpoint. Quét theo seq từ 1 bằng stream. Kiểm tra tính liên tục của số thứ tự, đối chiếu byte chuẩn hóa với dữ liệu dựng từ cột, prev_hash, entry_hash, head và mọi checkpoint tới mốc đã lấy. Nếu head DB thấp hơn mốc ngoài, báo TRUNCATED. Nếu sửa hoặc xóa giữa chuỗi, báo vị trí sai đầu tiên. Nếu hash bị tính lại đến head mà không khớp đối chứng, báo CHECKPOINT_MISMATCH tại mốc phát hiện. Không khẳng định đó là dòng gốc bị sửa.
6. Verify trả VERIFIED, PARTIAL, UNANCHORED hoặc BROKEN như phần 4. Quá 120 giây còn sự kiện chưa đối chứng thì cảnh báo. Worker kiểm độc lập mỗi phút và lúc khởi động. Trạng thái chặn được lưu ngoài DB nghiệp vụ trong kho đối chứng, worker kiểm trước khi cấp lệnh ghi. Khi bật chế độ bắt buộc, không đọc được trạng thái chặn thì ngừng cấp lệnh ghi. Chỉ người vận hành độc lập mới mở lại sau khi khôi phục và verify thành công. BROKEN dừng mutation, giữ tra cứu và đối soát chỉ đọc, bảo toàn bằng chứng và điều tra bằng bản sao. Hash chain đơn lẻ không chứng minh được phần đuôi bị xóa kèm sửa head, sự kiện chưa từng ghi hoặc việc chiếm cả Gateway và kho đối chứng. Muốn bảo đảm từng giao dịch cần đối chứng đồng bộ và quy trình xử lý khi kho ngoài gián đoạn.

### 5.5. Các rủi ro cần theo dõi khi vận hành

| Tín hiệu | Hành động tự động | Việc người vận hành cần làm |
|---|---|---|
| Sai MAC, checkpoint sai hoặc có gap | Chặn đối tượng lỗi, BROKEN chặn mutation toàn hệ thống | Đối chiếu biên nhận ngoài, kho khóa, lịch cấp quyền và snapshot phục hồi |
| Receipt chưa xác định sau 2 phút | Tiếp tục GET và gắn cảnh báo | Tra theo case, ticket và downstream_key, tránh tạo hồ sơ mới |
| Khoản LLM UNKNOWN quá 10 phút | Giữ toàn bộ dự phòng | Đối chiếu usage_id và hóa đơn provider |
| Redis lỗi hoặc DB không khả dụng | 503 cho tiếp nhận cần phụ thuộc đó, chặn gửi mới khi không ghi được ý định | Khôi phục, kiểm tính nhất quán DB, dựng counter dưới khóa |
| P95 chờ ledger head vượt 50 ms trong 5 phút | Cảnh báo contention, giới hạn số request đang chờ | Đo throughput, thời gian transaction và kích thước event trước khi chia sổ |
| Quyền không đồng bộ với IdP | Chặn chứng thực khi nguồn quyền mất độ tin cậy | Đối chiếu version và trạng thái nhân sự. Production cần SLA đồng bộ quyền |

## 6. Giao diện vận hành

Giao diện React và TypeScript phục vụ thao tác trên desktop, với bố cục thu gọn cho màn hình nhỏ. Mỗi phân hệ mở trong một tab. Chuyển tab giữ trạng thái biểu mẫu trong phiên, đóng tab hoặc tải lại trang sẽ xóa bản nháp chưa lưu.

Thanh công cụ hiển thị phân hệ theo quyền. Thanh trạng thái hiển thị vai trò, chi nhánh, đồng hồ và lối vào thông báo. Các quy tắc phân quyền được kiểm lại tại API.

### 6.1. Hộp duyệt

Danh sách hiển thị phiếu theo trạng thái, công cụ, agent và trace. Khung chi tiết đặt cạnh nhau số đã thu, đã hoàn, đề nghị, cộng dồn và còn lại sau giao dịch. Người duyệt có thể xem dữ liệu gốc, mã hash và thông tin quyết định.

Phím A hoặc R mở hộp xác nhận. Người duyệt nhập lý do rồi gửi quyết định bằng nút hoặc Ctrl/⌘ + Enter. Hệ thống không gửi quyết định ngay khi nhấn A. Khi phiên bản phiếu thay đổi, người dùng phải tải lại trước khi quyết định.

### 6.2. Chính sách

Bảng chính sách hiển thị độ ưu tiên, công cụ, điều kiện, quyết định và phiên bản. Khung sửa cho phép chỉnh trường, xem JSON và nhập lý do thay đổi.

Chức năng mô phỏng đánh giá bản nháp trên dữ liệu mẫu trước khi lưu. API kiểm tra phiên bản khi ghi để chặn việc lưu đè bản đã thay đổi.

### 6.3. Truy vết và chi phí

Trace & FinOps cho phép lọc theo ngày, agent, trace và trạng thái lượt gọi. Chọn một trace để xem chuỗi sự kiện và nội dung JSON. Chức năng xác minh sổ dùng quyền riêng.

Khoản đã quyết toán và khoản đang giữ được hiển thị riêng. Trạng thái `UNKNOWN` giữ ý nghĩa chưa xác định chi phí, không được hiểu là 0 USD.

### 6.4. Quản trị và thử nghiệm

| Phân hệ | Thao tác |
| --- | --- |
| Danh tính | Tạo tài khoản, gán vai trò, quản lý agent, công cụ, hạn mức và khóa |
| Playground | Chọn mô hình, gửi yêu cầu, xem đề xuất rồi xác nhận thực thi |
| Công cụ | Xem endpoint đã tích hợp, phiên bản, epoch và bật hoặc tắt công cụ |
| Tổng quan | Xem quyết định theo ngày, chi phí, thông báo và tải CSV |

Ảnh chụp được lưu trong [README](README.vi.md#giao-diện-sentinel). Hướng dẫn thao tác và phím tắt nằm trong [tài liệu vận hành](docs/OPERATIONS.md#làm-việc-với-các-tab).

## 7. Kiểm thử và điều kiện nghiệm thu

### 7.1. Chạy bộ kiểm thử hiện hành

Chuẩn bị môi trường theo [README](README.vi.md#kiểm-thử), dừng bản demo HTTP rồi chạy bộ kiểm thử tích lũy.

```sh
bash infra/check.sh
```

Script chạy unit test .NET, biên dịch giao diện, kiểm tra phụ thuộc và thực hiện các bài thử tích hợp trong [tests/check.py](tests/check.py). Mỗi lượt có cơ sở dữ liệu tạm và dữ liệu khởi tạo riêng. Các trường hợp làm hỏng dữ liệu chỉ thực hiện trên cơ sở dữ liệu tạm.

Để kiểm tra Ollama, chạy thêm với `TEST_OLLAMA=1` sau khi mô hình đã được tải. HTTPS Compose được kiểm tra riêng bằng `python3 tests/https_gate.py` sau khi chạy `bash infra/https.sh`.

### 7.2. Tiêu chí theo nhóm chức năng

| Nhóm | Tiêu chí kiểm tra |
| --- | --- |
| Danh tính | Token sai hoặc hết hạn bị từ chối. Cặp người dùng và agent phải khớp. Thu hồi quyền chặn yêu cầu mới |
| Chính sách | Kiểm ngưỡng tiền, thứ tự ưu tiên, quyền theo tài nguyên, điều kiện sai kiểu và phiên bản cũ |
| Chống ghi trùng | Nhiều lần gửi cùng ý định chỉ tạo một ghi chú hoặc khoản hoàn. Khóa cũ với nội dung khác trả lỗi |
| Phê duyệt | Người yêu cầu không tự duyệt. Phiếu hết hạn, sai hash hoặc thay đổi tài nguyên không tạo lệnh mới |
| Hai cấp | Cấp đầu chưa thực thi. Cấp cuối cần người có quyền và khác người duyệt cấp đầu |
| Phục hồi | Sau khi mất phản hồi hoặc khởi động lại, worker tìm công việc và biên nhận đã lưu trước khi gửi tiếp |
| Chi phí | Tổng đã chi và đang giữ tuân thủ hạn mức. Khoản chưa rõ kết quả tiếp tục giữ dự phòng |
| Nhật ký | Xác định vị trí sai khi sự kiện bị sửa hoặc bị xóa. Phân biệt phần đã có đối chứng với phần đuôi chưa có |
| Giao diện | Phím tắt không gửi nhầm quyết định, bản nháp được giữ khi chuyển tab, dữ liệu hiển thị theo quyền |
| Báo cáo | Tổng tiền và số lượt gọi đối chiếu được với PostgreSQL. CSV và bộ lọc dùng cùng kỳ báo cáo |

### 7.3. Dữ liệu nghiệm thu

Dữ liệu mẫu nằm trong [dịch vụ đơn hàng](mock-downstream-api/Program.cs), [cấu hình tài khoản](infra/users.json) và mã khởi tạo [Store.cs](gateway-api/src/Gateway.Infrastructure/Store.cs).

Sau mỗi bài thử hoàn tiền, đối chiếu số dư với biên nhận và bản ghi hoàn tiền. Dùng `case_id` cùng `downstream_key` để xác định giao dịch. HTTP 200 riêng lẻ không đủ chứng minh số tiền đã được ghi đúng.

Luồng đầu cuối cần đi qua agent, mô hình, Gateway, người duyệt, worker và dịch vụ đơn hàng, sau đó truy vấn kết quả bằng cùng trace. Kết quả thực tế được ghi trong [VERIFICATION.md](VERIFICATION.md).

### 7.4. Giới hạn kiến trúc

| Lựa chọn | Hệ quả |
| --- | --- |
| Công việc trong PostgreSQL | Ý định thực thi lưu cùng quyết định. Truy vấn định kỳ tạo độ trễ và tải cơ sở dữ liệu |
| Phiên bản đơn và nội dung duyệt cố định | Thay đổi đơn có thể làm yêu cầu cũ không còn hợp lệ, kể cả khi số dư vẫn đủ |
| PostgreSQL kết hợp Redis | Có thể dựng lại bộ đếm từ dữ liệu bền vững. Không có giao dịch nguyên tử bao trùm hai kho và HTTP |
| Chuỗi nhật ký với mốc đối chứng cục bộ | Kiểm tra được sai lệch so với mốc còn tin cậy. Chưa tách biệt khi cùng người quản trị nắm dữ liệu và khóa |
| Truy vấn trạng thái từ client | Dễ khôi phục kết nối nhưng tăng số lượt đọc và chưa có thông báo đẩy |

### 7.5. Phạm vi cần kiểm chứng trước khi mở rộng

Nhiều replica, tải dài hạn, chia vùng mạng, mất toàn bộ máy chủ và nhà cung cấp bên ngoài cần kiểm thử riêng. Tích hợp thanh toán thật còn phụ thuộc nguồn hồ sơ hoàn tiền, biên nhận và cơ chế chống ghi trùng của hệ thống nhận lệnh.

Khi thay đổi phạm vi triển khai, cập nhật hợp đồng API, cách quản lý khóa, chính sách lưu dữ liệu và tiêu chí nghiệm thu tương ứng.
