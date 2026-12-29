import { Split } from "./Split";
import { useState, useEffect } from "react";
import { Plus, Copy, Trash2, ShieldCheck, Search } from "lucide-react";
import { api, time, err, short, type Row, type Session } from "./client";
import { CopyId } from "./Approvals";
const fieldNames: Record<string, string> = {
  policy_id: "Mã chính sách",
  name: "Tên chính sách",
  priority: "Độ ưu tiên",
  tool_name: "Công cụ",
  decision: "Quyết định",
  risk_tier: "Mức rủi ro",
};
const blank = {
  policy_id: "",
  tool_name: "orders.refund",
  name: "",
  enabled: false,
  priority: 400,
  decision: "DENY",
  risk_tier: "FORBIDDEN",
  predicate: { field: "args.amount", op: "gt", value: 1000000 },
};
function PredicateEditor({
  text,
  write,
  tool,
}: {
  text: string;
  write: (s: string) => void;
  tool: string;
}) {
  let model: Row;
  try {
    model = JSON.parse(text);
  } catch {
    return <div role="alert">JSON chưa hợp lệ</div>;
  }
  const choices = [
    "user.role",
    "user.branch",
    "user.department",
    "agent.id",
    "tool.name",
    "resource.branch",
    "resource.status",
    ...(tool === "orders.refund"
      ? ["args.amount", "args.currency", "resource.projected_refund"]
      : []),
  ];
  function node(p: Row): React.ReactNode {
    if (!p || typeof p !== "object") return null;
    const group = Array.isArray(p.all)
      ? "all"
      : Array.isArray(p.any)
        ? "any"
        : "";
    const update = () => write(JSON.stringify(model, null, 2));
    if (group)
      return (
        <fieldset>
          <legend>{group === "all" ? "Tất cả" : "Ít nhất một"}</legend>
          {p[group].map((child: Row, i: number) => (
            <div key={i}>{node(child)}</div>
          ))}
        </fieldset>
      );
    const numeric = ["resource.projected_refund", "args.amount"].includes(
      p.field,
    );
    return (
      <div className="pred">
        <select
          aria-label="Thuộc tính"
          value={p.field}
          onChange={(e) => {
            p.field = e.target.value;
            p.op = "eq";
            p.value = ["resource.projected_refund", "args.amount"].includes(
              p.field,
            )
              ? 0
              : "";
            update();
          }}
        >
          {choices.map((k) => (
            <option key={k}>{k}</option>
          ))}
        </select>
        <select
          aria-label="So sánh"
          value={p.op}
          onChange={(e) => {
            p.op = e.target.value;
            if (p.op === "in") p.value = [p.value];
            else if (Array.isArray(p.value)) p.value = p.value[0];
            update();
          }}
        >
          {(numeric
            ? ["eq", "gt", "gte", "lt", "lte", "in"]
            : ["eq", "in"]
          ).map((k) => (
            <option key={k}>{k}</option>
          ))}
        </select>
        <input
          aria-label="Giá trị"
          value={
            Array.isArray(p.value) ? p.value.join(",") : String(p.value ?? "")
          }
          onChange={(e) => {
            const cast = (s: string) => (numeric ? Number(s) : s);
            p.value =
              p.op === "in"
                ? e.target.value.split(",").map(cast)
                : cast(e.target.value);
            update();
          }}
        />
      </div>
    );
  }
  return <>{node(model)}</>;
}
export function Policies({ auth }: { auth: Session }) {
  const [rows, list] = useState<Row[]>([]),
    [base, choose] = useState<Row | null>(null),
    [draft, set] = useState<Row>({ ...blank });
  const [reason, why] = useState(""),
    [error, fail] = useState(""),
    [tool, filter] = useState(""),
    [state, toggle] = useState(""),
    [match, rule] = useState(""),
    [text, write] = useState(""),
    [busy, lock] = useState(false);
  const [sample, example] = useState("600000"),
    [simulation, preview] = useState("");
  async function simulate() {
    try {
      const policy = {
        ...Object.fromEntries(Object.keys(blank).map((k) => [k, draft[k]])),
        predicate: JSON.parse(text),
        change_reason: "preview",
      };
      const args: Row = { order_id: "ORD-1001" };
      if (draft.tool_name === "orders.note") args.text = "Ghi chú";
      if (draft.tool_name === "orders.refund")
        Object.assign(args, {
          amount: Number(sample),
          case_id: "cd710278-72e8-4241-a502-4ef5a261b801",
          currency: "VND",
          reason_code: "RETURN",
        });
      const result = await api(auth, "simulation", "POST", {
        policy,
        user_role: "Manager",
        branch: "HCM",
        agent_id: "billing-agent",
        args,
        order: {
          branch: "HCM",
          department: "Sales",
          status: "PAID",
          paid_amount: 2000000,
          refunded_amount: 0,
        },
      });
      preview(
        [
          result.decision,
          result.reason,
          result.policy,
          result.levels ? result.levels + " cấp duyệt" : "",
        ]
          .filter(Boolean)
          .join(" · "),
      );
    } catch (x) {
      preview(err(x));
    }
  }
  function edit(p: Row, copy = false) {
    preview("");
    choose(p.version && !copy ? p : null);
    set({
      ...p,
      ...(copy ? { policy_id: p.policy_id + "-copy", enabled: false } : {}),
    });
    write(JSON.stringify(p.predicate, null, 2));
    why("");
    fail("");
  }
  async function refresh(id?: string) {
    try {
      const result = await api(auth, "policies");
      list(result.items);
      edit(
        result.items.find((p: Row) => p.policy_id === id) ||
          result.items[0] ||
          blank,
      );
    } catch (e) {
      fail(err(e));
    }
  }
  useEffect(() => {
    refresh();
  }, []);
  async function save(remove = false) {
    lock(true);
    try {
      const data = {
        ...Object.fromEntries(Object.keys(blank).map((k) => [k, draft[k]])),
        predicate: JSON.parse(text),
        change_reason: reason,
      };
      const changes = Object.keys(blank).filter(
        (k) => JSON.stringify(base?.[k]) !== JSON.stringify((data as Row)[k]),
      );
      if (
        !confirm(
          (remove
            ? "Xóa " + draft.policy_id
            : "Lưu thay đổi " + changes.join(", ")) +
            "? Các phiếu cũ của công cụ sẽ cần xét lại. Nếu không còn quy tắc phù hợp, mọi yêu cầu sẽ bị chặn.",
        )
      )
        return;
      await api(
        auth,
        base ? "policies/" + base.policy_id : "policies",
        remove ? "DELETE" : base ? "PUT" : "POST",
        remove ? undefined : data,
        base?.version,
      );
      await refresh(draft.policy_id);
    } catch (e) {
      fail(err(e));
    } finally {
      lock(false);
    }
  }
  return (
    <>
      <section className="toolbar">
        <h1>Ma trận chính sách</h1>
        <select onChange={(e) => filter(e.target.value)}>
          <option value="">Mọi công cụ</option>
          {["orders.read", "orders.note", "orders.refund"].map((x) => (
            <option key={x}>{x}</option>
          ))}
        </select>
        <select onChange={(e) => toggle(e.target.value)}>
          <option value="">Mọi trạng thái</option>
          <option value="true">Đang bật</option>
          <option value="false">Đang tắt</option>
        </select>
        <input
          placeholder="Quyết định / rủi ro"
          onChange={(e) => rule(e.target.value.toUpperCase())}
        />
        <button className="primary push" onClick={() => edit(blank)}>
          <Plus size={16} />
          Thêm quy tắc
        </button>
      </section>
      <Split matrix>
        <section className="queue">
          <div className="scroll">
            <table>
              <thead>
                <tr>
                  {[
                    "Ưu tiên ↓",
                    "Bật",
                    "Công cụ",
                    "Mã chính sách",
                    "Tên",
                    "Quyết định",
                    "Rủi ro",
                    "Điều kiện",
                    "Phiên bản",
                    "Epoch",
                    "Cập nhật",
                    "Người sửa",
                  ].map((s) => (
                    <th key={s}>{s}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {rows
                  .filter(
                    (x) =>
                      (!tool || x.tool_name === tool) &&
                      (!state || String(x.enabled) === state) &&
                      (x.decision + " " + x.risk_tier).includes(match),
                  )
                  .map((r) => (
                    <tr
                      key={r.policy_id}
                      aria-selected={r.policy_id === base?.policy_id}
                      onClick={() => edit(r)}
                    >
                      <td>{r.priority}</td>
                      <td>
                        <span
                          className={r.enabled ? "ALLOW" : "DENY"}
                          aria-label={r.enabled ? "Bật" : "Tắt"}
                        >
                          {r.enabled ? "●" : "○"}
                        </span>
                      </td>
                      <td>{r.tool_name}</td>
                      <td>{r.policy_id}</td>
                      <td>{r.name}</td>
                      <td>
                        <span className={"tag " + r.decision}>
                          {r.decision}
                        </span>
                      </td>
                      <td>{r.risk_tier}</td>
                      <td title={JSON.stringify(r.predicate)}>
                        {JSON.stringify(r.predicate)}
                      </td>
                      <td>{r.version}</td>
                      <td>{r.policy_epoch}</td>
                      <td>{time(r.updated_at)}</td>
                      <td>{short(r.updated_by)}</td>
                    </tr>
                  ))}
              </tbody>
            </table>
            <div className="notice">
              Mặc định từ chối · Tổng hoàn vượt 500.000 ₫ luôn phải duyệt.
            </div>
          </div>
        </section>
        <aside>
          <section className="sub">
            <strong>{base?.policy_id || "Quy tắc mới"}</strong>
            <button className="push" onClick={() => edit(draft, true)}>
              <Copy size={14} />
              Sao chép
            </button>
          </section>
          <fieldset
            disabled={!auth.permissions.includes("policies.write") || busy}
            className="scroll pad editor"
          >
            {["policy_id", "name", "priority"].map((k) => (
              <label key={k}>
                {fieldNames[k]}
                <input
                  value={draft[k]}
                  disabled={k === "policy_id" && !!base}
                  type={k === "priority" ? "number" : "text"}
                  onChange={(e) =>
                    set({
                      ...draft,
                      [k]:
                        k === "priority"
                          ? Number(e.target.value)
                          : e.target.value,
                    })
                  }
                />
              </label>
            ))}
            {Object.entries({
              tool_name: ["orders.read", "orders.note", "orders.refund"],
              decision: ["ALLOW", "REQUIRE_APPROVAL", "DENY"],
              risk_tier: [
                "READ_ONLY",
                "LOW_MUTATION",
                "HIGH_RISK",
                "FORBIDDEN",
              ],
            }).map(([field, values]) => (
              <label key={field}>
                {fieldNames[field]}
                <select
                  disabled={field === "tool_name" && !!base}
                  value={draft[field]}
                  onChange={(e) => set({ ...draft, [field]: e.target.value })}
                >
                  {values.map((x) => (
                    <option key={x}>{x}</option>
                  ))}
                </select>
              </label>
            ))}
            <label>
              <input
                type="checkbox"
                checked={draft.enabled}
                onChange={(e) => set({ ...draft, enabled: e.target.checked })}
              />{" "}
              Bật chính sách
            </label>
            {base && (
              <details>
                <summary>Điều kiện đang lưu</summary>
                <pre>{JSON.stringify(base.predicate, null, 2)}</pre>
              </details>
            )}
            <PredicateEditor text={text} write={write} tool={draft.tool_name} />
            <label>
              Điều kiện JSON
              <textarea
                className="mono"
                rows={8}
                value={text}
                onChange={(e) => write(e.target.value)}
              />
            </label>
            <details>
              <summary>Mô phỏng trước khi lưu</summary>
              <p>Manager · HCM · billing-agent · đơn 2.000.000 ₫ chưa hoàn</p>
              {draft.tool_name === "orders.refund" && (
                <input
                  aria-label="Khoản hoàn mẫu"
                  type="number"
                  value={sample}
                  onChange={(e) => example(e.target.value)}
                />
              )}
              <button onClick={simulate}>Đánh giá bản nháp</button>
              <p>{simulation}</p>
            </details>
            <label>
              Lý do thay đổi
              <input
                maxLength={200}
                value={reason}
                onChange={(e) => why(e.target.value)}
              />
            </label>
            {error && (
              <div role="alert">
                {error}{" "}
                <button onClick={() => refresh(base?.policy_id)}>
                  Tải bản mới
                </button>
              </div>
            )}
            <footer>
              <button
                className="danger"
                disabled={!base || !reason.trim()}
                onClick={() => save(true)}
              >
                <Trash2 size={14} />
                Xóa
              </button>
              <button
                className="primary"
                disabled={!reason.trim()}
                onClick={() => save()}
              >
                Lưu chính sách
              </button>
            </footer>
          </fieldset>
        </aside>
      </Split>
    </>
  );
}

export function Monitor({ auth }: { auth: Session }) {
  const [trace, select] = useState(""),
    [spend, set] = useState<Row>({ items: [] }),
    [events, show] = useState<Row[]>([]),
    [event, view] = useState<Row>();
  const [agent, who] = useState("billing-agent"),
    [day, date] = useState(new Date().toISOString().slice(0, 10)),
    [status, filter] = useState(""),
    [verification, report] = useState<Row>(),
    [error, fail] = useState(""),
    [busy, lock] = useState(false);
  async function verify() {
    lock(true);
    try {
      report(await api(auth, "audit/verify"));
    } catch (e) {
      fail(err(e));
    } finally {
      lock(false);
    }
  }
  async function refresh(id = trace) {
    try {
      const q = new URLSearchParams({ day, agent_id: agent });
      if (status) q.set("status", status);
      const data = await api(auth, "finops/usage?" + q);
      set(data);
      if (id) {
        let cursor = "",
          rows: Row[] = [];
        do {
          const page = await api(
            auth,
            "audit/traces/" +
              encodeURIComponent(id) +
              "?limit=100" +
              (cursor ? "&cursor=" + cursor : ""),
          );
          rows = rows.concat(page.items);
          cursor = page.next_cursor;
        } while (cursor);
        show(rows);
        view(rows.at(-1));
      } else {
        show([]);
        view(undefined);
      }
      fail("");
    } catch (e) {
      fail(err(e));
    }
  }
  useEffect(() => {
    refresh();
  }, []);
  return (
    <>
      <form
        className="toolbar"
        onSubmit={(e) => {
          e.preventDefault();
          refresh();
        }}
      >
        <h1>Trace & FinOps</h1>
        <input type="date" value={day} onChange={(e) => date(e.target.value)} />
        <input
          value={agent}
          placeholder="Agent ID"
          onChange={(e) => who(e.target.value)}
        />
        <select onChange={(e) => filter(e.target.value)}>
          <option value="">Mọi trạng thái</option>
          {[
            "SETTLED",
            "BLOCKED",
            "SENT",
            "RESERVED",
            "UNKNOWN",
            "RELEASED",
          ].map((x) => (
            <option key={x}>{x}</option>
          ))}
        </select>
        <input
          value={trace}
          placeholder="Trace ID"
          onChange={(e) => select(e.target.value.trim())}
        />
        <button>
          <Search size={15} />
          Tra cứu
        </button>
        <button
          type="button"
          className="primary push"
          disabled={busy || !auth.permissions.includes("audit.verify")}
          onClick={verify}
        >
          <ShieldCheck size={16} />
          Xác minh sổ
        </button>
      </form>
      {error && <div role="alert">{error}</div>}
      {verification && (
        <div className={verification.status === "BROKEN" ? "error" : "notice"}>
          {verification.status} · {verification.checked_at} · Head{" "}
          {verification.snapshot_head} · Đã kiểm {verification.verified_through}{" "}
          · Đối chứng {verification.anchored_through} · Chờ{" "}
          {verification.unchecked_tail_count} · Dòng lỗi{" "}
          {verification.first_bad_seq ?? "—"} · {verification.reason_code}
        </div>
      )}
      <section className="sub">
        {[
          "daily_budget_micros",
          "settled_micros",
          "held_micros",
          "remaining_micros",
        ].map((k, i) => (
          <span key={k}>
            {["Ngân sách", "Đã chi", "Giữ chỗ", "Còn lại"][i]}{" "}
            <strong>
              {spend[k] != null ? "$" + (spend[k] / 1e6).toFixed(6) : "—"}
            </strong>
          </span>
        ))}
        <span>
          Chặn trên trang{" "}
          {spend.items.filter((r: Row) => r.status === "BLOCKED").length}
        </span>
      </section>
      <div className="usage scroll">
        <table>
          <thead>
            <tr>
              {[
                "Giờ",
                "Agent",
                "Trace",
                "Mã lượt gọi",
                "Chế độ",
                "Mô hình",
                "Token vào",
                "Token ra",
                "Giữ (µUSD)",
                "Phí (µUSD)",
                "Trạng thái",
                "Lỗi",
              ].map((s) => (
                <th key={s}>{s}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {spend.items.map((x: Row) => (
              <tr
                key={x.usage_id}
                aria-selected={x.trace_id === trace}
                onClick={() => {
                  select(x.trace_id);
                  refresh(x.trace_id);
                }}
              >
                {[
                  time(x.created_at),
                  spend.agent_id,
                  short(x.trace_id),
                  short(x.usage_id),
                  x.task_tier,
                  x.model,
                  x.input_tokens,
                  x.output_tokens,
                  x.reserved_micros,
                  x.actual_micros,
                  x.status,
                  x.error_code,
                ].map((v, i) => (
                  <td key={i}>{v ?? "—"}</td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <Split>
        <div className="scroll">
          <section className="sub">
            <strong>Nhật ký sự kiện</strong>
            {trace && <CopyId value={trace} />}
          </section>
          <table>
            <thead>
              <tr>
                {[
                  "STT",
                  "Giờ",
                  "Sự kiện",
                  "Tác nhân",
                  "Mã tác nhân",
                  "Công cụ",
                  "Chính sách",
                  "Kết quả",
                  "HTTP",
                  "Lần gửi",
                ].map((k) => (
                  <th key={k}>{k}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {events.map((x) => (
                <tr
                  key={x.seq}
                  aria-selected={event?.seq === x.seq}
                  onClick={() => view(x)}
                >
                  {[
                    x.seq,
                    time(x.occurred_at),
                    x.event_type,
                    x.actor_type,
                    x.actor_id,
                    x.event_data.tool_name,
                    x.event_data.policy_id,
                    x.event_data.decision,
                    x.event_data.http,
                    x.event_data.attempt_count,
                  ].map((v, i) => (
                    <td key={i}>{v ?? "—"}</td>
                  ))}
                </tr>
              ))}
            </tbody>
          </table>
          {!events.length && (
            <div className="empty">Chọn một lượt gọi hoặc nhập Trace ID</div>
          )}
        </div>
        <aside className="scroll">
          <section className="sub">
            <strong>Chi tiết sự kiện</strong>
          </section>
          {event && <pre>{JSON.stringify(event, null, 2)}</pre>}
        </aside>
      </Split>
    </>
  );
}
