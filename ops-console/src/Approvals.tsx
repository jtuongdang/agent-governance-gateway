import { Split } from "./Split";
import { useState, useEffect, useLayoutEffect, useRef } from "react";
import {
  RefreshCw,
  Check,
  X,
  Copy,
  Clock3,
  Search,
  Inbox,
  ChevronRight,
  Braces,
  ClipboardCheck,
} from "lucide-react";
import { api, money, time, short, err, type Session, type Row } from "./client";
const labels: Record<string, string> = {
  PENDING: "Chờ duyệt",
  APPROVED: "Đã duyệt",
  REJECTED: "Từ chối",
  EXPIRED: "Hết hạn",
  EXECUTING: "Đang chạy",
  EXECUTED: "Hoàn tất",
  FAILED: "Thất bại",
  ALL: "Tất cả",
};
const settled = (r: Row) =>
  ["EXECUTED", "REJECTED", "EXPIRED", "FAILED"].includes(r.status) &&
  !r.reconciliation_required;
function remaining(r: Row, now: number) {
  let n = Math.max(0, Math.ceil((Date.parse(r.expires_at) - now) / 1000));
  return r.status === "PENDING" ? (
    <span className={n < 60 ? "urgent mono" : "mono"}>
      {String(Math.floor(n / 60)).padStart(2, "0")}:
      {String(n % 60).padStart(2, "0")}
    </span>
  ) : (
    "—"
  );
}
export function CopyId({ value }: { value: string }) {
  const [ok, set] = useState(false);
  return (
    <button
      title={value}
      className="link mono"
      onClick={async () => {
        await navigator.clipboard.writeText(value);
        set(true);
        setTimeout(() => set(false), 1200);
      }}
    >
      {short(value)} {ok ? <Check size={12} /> : <Copy size={12} />}
    </button>
  );
}
export function Approvals({
  auth,
  active,
}: {
  auth: Session;
  active: boolean;
}) {
  const [rows, setRows] = useState<Row[]>([]),
    [status, setStatus] = useState("PENDING"),
    [filter, setFilter] = useState(""),
    [tool, setTool] = useState(""),
    [agent, setAgent] = useState("");
  const [closed, close] = useState(false);
  const [selected, select] = useState(""),
    [data, setData] = useState<Row | null>(null),
    [tab, setTab] = useState(0);
  const [error, fail] = useState(""),
    [notice, inform] = useState(""),
    [now, tick] = useState(Date.now()),
    [sync, setSync] = useState("");
  const [rev, reload] = useState(0),
    [decision, ask] = useState(""),
    [busy, lock] = useState(false),
    [reason, explain] = useState("");
  const [cursors, pages] = useState<string[]>([""]),
    [next, more] = useState("");
  const dialog = useRef<HTMLDialogElement>(null);
  const current = data?.ticket_id === selected ? data : null;
  const allowed =
    !!current?.allowed_actions.length &&
    Date.parse(current.expires_at) > now &&
    !error &&
    !busy;
  useEffect(() => {
    if (!active) return;
    tick(Date.now());
    const t = setInterval(() => tick(Date.now()), 1000);
    return () => clearInterval(t);
  }, [active]);
  useEffect(() => {
    if (!active) return;
    let live = true;
    async function refresh() {
      const q = new URLSearchParams({ status, limit: "50" });
      if (filter) q.set("trace_id", filter);
      if (tool) q.set("tool_name", tool);
      if (agent) q.set("agent_id", agent);
      if (cursors.at(-1)) q.set("cursor", cursors.at(-1)!);
      try {
        const result = await api(auth, "approvals?" + q);
        if (!live) return;
        const list: Row[] = result.items;
        setRows(list);
        more(result.next_cursor);
        setSync(new Date().toLocaleTimeString("vi-VN"));
        const row = list.find((x) => x.ticket_id === selected);
        if (decision && (!row || row.version !== current?.version)) {
          fail("Phiếu đã thay đổi. Đóng hộp thoại và tải lại.");
          return;
        }
        if (
          !decision &&
          !row &&
          !selected &&
          !closed &&
          window.innerWidth >= 1024
        )
          select(list[0]?.ticket_id || "");
        if (!decision && selected && (row || !current || !settled(current))) {
          // Mỗi lần đọc chi tiết ghi một TICKET_VIEWED, nên phiếu ngoài danh
          // sách được theo dõi qua API danh sách.
          let latest = row;
          if (!latest && current) {
            const found = await api(
              auth,
              "approvals?" +
                new URLSearchParams({
                  status: "ALL",
                  limit: "100",
                  trace_id: current.trace_id,
                }),
            );
            if (!live) return;
            latest = found.items.find((x: Row) => x.ticket_id === selected);
          }
          if (
            !latest ||
            latest.version !== current?.version ||
            latest.reconciliation_required !== current?.reconciliation_required
          ) {
            const d = await api(auth, "approvals/" + selected);
            if (live) setData(d);
          }
        }
        if (live && !decision) fail("");
      } catch (e) {
        if (live) fail(err(e));
      }
    }
    refresh();
    const t = setInterval(refresh, 5000);
    return () => {
      live = false;
      clearInterval(t);
    };
  }, [
    active,
    status,
    filter,
    agent,
    tool,
    selected,
    rev,
    decision,
    cursors,
    current?.version,
    current?.reconciliation_required,
    closed,
  ]);
  useEffect(() => {
    if (decision) {
      dialog.current?.showModal();
    } else dialog.current?.close();
  }, [decision]);
  function pick(id: string) {
    close(false);
    select(id);
    setTab(0);
    inform("");
    fail("");
  }
  function reset() {
    pick("");
    setData(null);
    pages([""]);
  }
  function open(action: string) {
    if (allowed) {
      ask(action);
      explain("");
    }
  }
  async function submit() {
    if (!current || !decision || !allowed || !reason.trim()) return;
    lock(true);
    try {
      const outcome = await api(
        auth,
        "approvals/" + selected + "/" + decision,
        "POST",
        { reason, expected_payload_hash: current.payload_hash },
        current.version,
      );
      inform(
        outcome.stage === 2
          ? "Đã duyệt cấp 1, chờ trưởng bộ phận"
          : decision === "approve"
            ? "Đã duyệt, chờ thi hành"
            : "Đã từ chối phiếu",
      );
    } catch (e) {
      inform(err(e) + " · Đã yêu cầu tải lại");
    } finally {
      ask("");
      lock(false);
      setData(null);
      reload((n) => n + 1);
    }
  }
  // Gắn trong cùng lần vẽ, để phím bấm ngay khi phiếu hiện ra không rơi vào
  // trình nghe của lần vẽ trước.
  useLayoutEffect(() => {
    function key(e: KeyboardEvent) {
      if (
        !active ||
        e.isComposing ||
        (!decision && document.querySelector("dialog[open]"))
      )
        return;
      if (decision) {
        if ((e.ctrlKey || e.metaKey) && e.key === "Enter") {
          e.preventDefault();
          submit();
        }
        return;
      }
      if (
        e.target instanceof HTMLInputElement ||
        e.target instanceof HTMLTextAreaElement ||
        e.target instanceof HTMLSelectElement ||
        e.ctrlKey ||
        e.metaKey ||
        e.altKey
      )
        return;
      const i = rows.findIndex((r) => r.ticket_id === selected);
      if (["ArrowDown", "ArrowUp", "j", "k"].includes(e.key)) {
        e.preventDefault();
        const n = rows[i + (["ArrowDown", "j"].includes(e.key) ? 1 : -1)];
        if (n) {
          pick(n.ticket_id);
          document
            .getElementById(n.ticket_id)
            ?.scrollIntoView({ block: "nearest" });
        }
      }
      if (e.key === "a") open("approve");
      if (e.key === "r") open("reject");
    }
    window.addEventListener("keydown", key);
    return () => window.removeEventListener("keydown", key);
  });
  return (
    <>
      <section className="toolbar">
        <h1>Hộp duyệt</h1>
        <select
          aria-label="Trạng thái"
          value={status}
          onChange={(e) => {
            reset();
            setStatus(e.target.value);
          }}
        >
          {Object.entries(labels).map(([k, v]) => (
            <option value={k} key={k}>
              {v}
            </option>
          ))}
        </select>
        <select
          aria-label="Công cụ"
          value={tool}
          onChange={(e) => {
            reset();
            setTool(e.target.value);
          }}
        >
          <option value="">Mọi công cụ</option>
          {["orders.read", "orders.note", "orders.refund"].map((x) => (
            <option key={x}>{x}</option>
          ))}
        </select>
        <form
          onSubmit={(e) => {
            e.preventDefault();
            reset();
            const f = new FormData(e.currentTarget);
            setFilter(String(f.get("trace")).trim());
            setAgent(String(f.get("agent")).trim());
          }}
        >
          <input name="agent" placeholder="Agent ID" />
          <input name="trace" placeholder="Trace ID" />
          <button aria-label="Tìm">
            <Search size={15} />
          </button>
        </form>
        <small className="push">{sync}</small>
        <button
          title="Tải lại"
          onClick={() => {
            setData(null);
            reload((n) => n + 1);
          }}
        >
          <RefreshCw size={15} />
        </button>
      </section>
      {(error || notice) && (
        <div className={error ? "error" : "notice"} role="status">
          {error || notice}
        </div>
      )}
      <Split>
        <section className="queue">
          <div className="scroll">
            <table>
              <thead>
                <tr>
                  {[
                    "Còn lại",
                    "Trạng thái",
                    "Rủi ro",
                    "Đơn hàng",
                    "Số tiền",
                    "Công cụ",
                    "Phiếu",
                    "Yêu cầu bởi",
                    "Agent",
                    "Chi nhánh",
                    "Tạo lúc",
                    "Chính sách",
                    "Trace",
                  ].map((s) => (
                    <th key={s}>{s}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {rows.map((r) => (
                  <tr
                    key={r.ticket_id}
                    id={r.ticket_id}
                    tabIndex={0}
                    aria-selected={selected === r.ticket_id}
                    onClick={() => pick(r.ticket_id)}
                    onKeyDown={(e) => {
                      if (e.key === "Enter") pick(r.ticket_id);
                    }}
                  >
                    <td>{remaining(r, now)}</td>
                    <td>
                      <span className={"tag " + r.status}>
                        {r.reconciliation_required
                          ? "Đối soát"
                          : labels[r.status]}
                      </span>
                    </td>
                    <td className="risk">Cao</td>
                    <td className="mono">{r.order_id}</td>
                    <td className="num">{r.amount ? money(r.amount) : "—"}</td>
                    <td>{r.tool_name}</td>
                    <td>{short(r.ticket_id)}</td>
                    <td>{short(r.requested_by_user_id)}</td>
                    <td>{r.agent_id}</td>
                    <td>{r.branch}</td>
                    <td>{time(r.created_at)}</td>
                    <td>
                      {r.policy_id} v{r.policy_version}
                    </td>
                    <td>{short(r.trace_id)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!rows.length && (
              <div className="empty">
                <Inbox />
                Không có phiếu trong bộ lọc
              </div>
            )}
          </div>
          <footer>
            {rows.length} phiếu · Trang {cursors.length}
            <span className="push">J / K &nbsp; Di chuyển</span>
            <button
              disabled={cursors.length === 1}
              onClick={() => {
                pick("");
                pages(cursors.slice(0, -1));
              }}
            >
              Trước
            </button>
            <button
              disabled={!next}
              onClick={() => {
                pick("");
                pages([...cursors, next]);
              }}
            >
              Sau <ChevronRight size={13} />
            </button>
          </footer>
        </section>
        {current ? (
          <aside>
            <section className="sub">
              <ClipboardCheck size={16} />
              <strong>{current.order_id}</strong>
              {current.levels === 2 && <b>Cấp {current.stage}/2</b>}
              <span className={"tag " + current.status}>
                {labels[current.status]}
              </span>
              <span className="push">
                <Clock3 size={13} /> {remaining(current, now)}
              </span>
              <button
                className="link"
                aria-label="Đóng"
                onClick={() => {
                  pick("");
                  setData(null);
                  close(true);
                }}
              >
                <X size={16} />
              </button>
            </section>
            <div className="scroll pad">
              {current.amount > 0 && (
                <dl className="money">
                  {[
                    ["Đã thu", current.resource.paid_amount],
                    ["Đã hoàn", current.resource.refunded_amount],
                    ["Đề nghị", current.amount],
                    ["Cộng dồn", current.resource.projected_refund],
                    ["Còn lại", current.resource.remaining_after],
                  ].map(([label, v]) => (
                    <div key={label}>
                      <dt>{label}</dt>
                      <dd>{money(v)}</dd>
                    </div>
                  ))}
                </dl>
              )}
              <dl className="meta">
                <dt>Phiếu</dt>
                <dd>
                  <CopyId value={selected} /> · v{current.version}
                </dd>
                <dt>Trace</dt>
                <dd>
                  <CopyId value={current.trace_id} />
                </dd>
                <dt>Yêu cầu bởi</dt>
                <dd>
                  <CopyId value={current.requested_by_user_id} /> ·{" "}
                  {auth.branch}
                </dd>
                <dt>Agent</dt>
                <dd>{current.agent_id}</dd>
                <dt>Chính sách</dt>
                <dd>
                  {current.policy_id} v{current.policy_version} ·{" "}
                  {current.risk_tier}
                </dd>
              </dl>
              <div className="rationale">
                <small>Nội dung do AI cung cấp</small>
                <p>{current.ai_rationale}</p>
              </div>
              <section className="tabs">
                {["Dữ liệu gốc", "Quyết định", "Lịch sử"].map((l, i) => (
                  <button
                    key={i}
                    className={tab === i ? "chosen" : ""}
                    onClick={() => setTab(i)}
                  >
                    {!i && <Braces size={14} />}
                    {l}
                  </button>
                ))}
              </section>
              {tab === 0 ? (
                <>
                  <pre>{JSON.stringify(current.frozen_payload, null, 2)}</pre>
                  <small>SHA-256 · Đơn v{current.resource.version}</small>
                  <div className="hash">
                    {current.payload_hash}
                    <button
                      className="link"
                      aria-label="Sao chép hash"
                      onClick={() =>
                        navigator.clipboard.writeText(current.payload_hash)
                      }
                    >
                      <Copy size={14} />
                    </button>
                  </div>
                </>
              ) : tab === 1 ? (
                <pre>
                  {JSON.stringify(
                    {
                      reviewer: current.reviewer_id,
                      review_reason: current.review_reason,
                      approver: current.approver_id,
                      reason: current.decision_reason,
                      execution: current.execution,
                    },
                    null,
                    2,
                  )}
                </pre>
              ) : (
                <p>
                  Tạo {time(current.created_at)} · Hết hạn{" "}
                  {time(current.expires_at)} · Quyết định{" "}
                  {time(current.decided_at)} · {labels[current.status]}
                </p>
              )}
              {current.reconciliation_required && (
                <p className="urgent">
                  Đang đối soát biên nhận. Không tạo giao dịch mới.
                </p>
              )}
            </div>
            <footer>
              <button
                className="danger"
                disabled={!allowed}
                onClick={() => open("reject")}
              >
                <X size={15} />
                Từ chối <kbd>R</kbd>
              </button>
              <button
                className="primary"
                disabled={!allowed}
                onClick={() => open("approve")}
              >
                <Check size={15} />
                Phê duyệt <kbd>A</kbd>
              </button>
            </footer>
          </aside>
        ) : (
          <aside className="empty">Chọn phiếu để xem nội dung</aside>
        )}
      </Split>
      <dialog ref={dialog} onCancel={() => ask("")}>
        <h2>
          {decision === "approve" ? "Xác nhận phê duyệt" : "Từ chối yêu cầu"}
        </h2>
        <p>
          {current?.order_id} · {current?.tool_name} ·{" "}
          {current?.amount ? money(current.amount) : ""}
        </p>
        <p>
          {decision === "approve"
            ? "Gateway sẽ tự thực thi lệnh đã duyệt."
            : "Phiếu này sẽ đóng vĩnh viễn."}
        </p>
        <textarea
          autoFocus
          maxLength={500}
          value={reason}
          placeholder="Lý do quyết định"
          onChange={(e) => explain(e.target.value)}
        />
        {error && <p className="urgent">{error}</p>}
        <footer>
          <button disabled={busy} onClick={() => ask("")}>
            Hủy
          </button>
          <button
            className="primary"
            disabled={!allowed || !reason.trim()}
            onClick={submit}
          >
            Xác nhận (Ctrl / ⌘ + Enter)
          </button>
        </footer>
      </dialog>
    </>
  );
}
