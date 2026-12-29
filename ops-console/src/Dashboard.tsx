import { useState, useEffect, useRef } from "react";
import {
  Activity,
  Bell,
  CheckCheck,
  Clock3,
  Download,
  RefreshCw,
  ShieldBan,
  Wallet,
} from "lucide-react";
import { api, Row, Session, err } from "./client";

const usd = (v: number) =>
  "$" +
  (v / 1e6).toLocaleString("en-US", {
    minimumFractionDigits: 2,
    maximumFractionDigits: 6,
  });
const events: Record<string, string> = {
  AGENT_STOPPED: "Đã dừng agent",
  AGENT_SUSPENDED: "Tự động khóa agent",
  RECONCILING: "Cần đối soát",
  FAILED: "Thực thi thất bại",
  LOOP_BLOCKED: "Đã chặn vòng lặp",
  LLM_UNKNOWN: "Chưa xác định phí",
  LLM_BLOCKED: "Đã chặn lượt gọi",
  TICKET_CREATED: "Có phiếu mới",
  EXPIRED: "Phiếu hết hạn",
};
function download(d: Row) {
  const cells = (s: unknown) => {
    const t = String(s);
    return (
      '"' + (/^[\s=+@-]/.test(t) ? "'" : "") + t.replaceAll('"', '""') + '"'
    );
  };
  const records = [
    [
      "from_utc",
      "through_utc",
      "agent_id",
      "provider",
      "model",
      "requests",
      "blocked",
      "spent_micro_usd",
      "held_micro_usd",
    ],
    ...d.costs.map((c: Row) => [
      d.start,
      d.now,
      c.agent_id,
      c.provider,
      c.model,
      c.calls,
      c.blocked,
      c.spent,
      c.held,
    ]),
  ];
  const blob = new Blob(
    ["\uFEFF" + records.map((r) => r.map(cells).join(",")).join("\r\n")],
    { type: "text/csv;charset=utf-8" },
  );
  const a = document.createElement("a");
  a.href = URL.createObjectURL(blob);
  a.download = "sentinel-" + d.now.slice(0, 10) + "-" + d.days + "d.csv";
  a.click();
  setTimeout(() => URL.revokeObjectURL(a.href), 1000);
}
const parts = ["allowed", "review", "denied"];
export function Dashboard({
  auth,
  active,
  onAlertsShown,
}: {
  auth: Session;
  active: boolean;
  onAlertsShown?: () => void;
}) {
  const [period, range] = useState(7),
    [d, report] = useState<Row>(),
    [n, notices] = useState<Row>(),
    [error, note] = useState(""),
    [tick, refresh] = useState(0);
  const alerts = useRef<HTMLElement>(null);
  useEffect(() => {
    if (!active || !onAlertsShown || !alerts.current) return;
    alerts.current.focus();
    alerts.current.scrollIntoView({ block: "nearest" });
    onAlertsShown();
  }, [active, onAlertsShown, n]);
  useEffect(() => {
    if (!active) return;
    let live = true;
    async function update() {
      try {
        const [v, r] = await Promise.all([
          api(auth, "overview?days=" + period),
          api(auth, "notifications"),
        ]);
        if (live) {
          report(v);
          notices(r);
          note("");
        }
      } catch (x) {
        if (live) note(err(x));
      }
    }
    void update();
    const timer = setInterval(update, 30000);
    return () => {
      live = false;
      clearInterval(timer);
    };
  }, [period, tick, auth, active]);
  const reload = () => refresh((t) => t + 1);
  if (!d || !n)
    return (
      <p className="notice">
        {error || "Đang tải báo cáo…"} <button onClick={reload}>Tải lại</button>
      </p>
    );
  const series: Row[] = Array.from({ length: d.days }, (_, i) => {
    const date = new Date(Date.parse(d.start) + i * 86400000)
      .toISOString()
      .slice(0, 10);
    const r = d.daily.find((x: Row) => x.date.startsWith(date));
    return {
      date,
      allowed: r?.allowed ?? 0,
      review: r?.review ?? 0,
      denied: r?.denied ?? 0,
      total: r ? r.allowed + r.review + r.denied : 0,
    };
  });
  const max = Math.max(1, ...series.map((r) => r.total));
  const sum = (rows: Row[], k: string) =>
    rows.reduce((acc, x) => acc + x[k], 0);
  const total = sum(series, "total");
  const stats = [
    {
      name: "Yêu cầu công cụ",
      val: total,
      desc: sum(series, "review") + " yêu cầu cần duyệt",
      Icon: Activity,
    },
    {
      name: "Đã từ chối",
      val: sum(series, "denied"),
      desc: total
        ? ((sum(series, "denied") * 100) / total).toFixed(1) + "% tổng yêu cầu"
        : "Chưa có yêu cầu",
      Icon: ShieldBan,
    },
    {
      name: "Đang chờ duyệt",
      val: d.pending,
      desc: d.reconciling + " giao dịch đang đối soát",
      Icon: Clock3,
    },
    {
      name: "Chi phí mô hình",
      val: usd(sum(d.costs, "spent")),
      desc: usd(sum(d.costs, "held")) + " đang giữ",
      Icon: Wallet,
    },
  ];
  return (
    <main className="workspace overview">
      <div className="controls">
        <div>
          <h1>Tổng quan vận hành</h1>
          <small>
            Cập nhật {new Date(d.now).toLocaleString("vi-VN")} · Kỳ báo cáo theo
            UTC
          </small>
        </div>
        <select
          aria-label="Kỳ báo cáo"
          className="push"
          value={period}
          onChange={(e) => range(Number(e.target.value))}
        >
          <option value="1">Hôm nay</option>
          <option value="7">7 ngày qua</option>
          <option value="30">30 ngày qua</option>
        </select>
        <button aria-label="Làm mới" onClick={reload}>
          <RefreshCw size={16} />
        </button>
        <button
          className="primary"
          onClick={() => download(d)}
          disabled={period !== d.days}
        >
          <Download size={16} />
          Xuất CSV chi phí
        </button>
      </div>
      {error && <p role="alert">{error}</p>}
      <div className="stats">
        {stats.map(({ name, val, desc, Icon }) => (
          <div className="stat" key={name}>
            <Icon size={20} />
            <span>{name}</span>
            <strong>{val}</strong>
            <small>{desc}</small>
          </div>
        ))}
      </div>
      <div className="columns">
        <div>
          <section className="pane">
            <div className="controls">
              <h2>Quyết định theo ngày</h2>
              {["Cho phép", "Chờ duyệt", "Từ chối"].map((s, i) => (
                <small key={s}>
                  <i className={parts[i]} />
                  {s}
                </small>
              ))}
            </div>
            <div className="series">
              {series.map((x, i) => (
                <div
                  key={x.date}
                  className="day"
                  title={
                    x.date +
                    " · Cho phép " +
                    x.allowed +
                    ", duyệt " +
                    x.review +
                    ", từ chối " +
                    x.denied
                  }
                >
                  {x.total > 0 && <b>{x.total}</b>}
                  {parts.map((k) => (
                    <span
                      className={k}
                      key={k}
                      style={{ height: (x[k] * 145) / max }}
                    />
                  ))}
                  <small>
                    {d.days < 10 || i % 5 === 0 || i === 29
                      ? x.date.slice(8) + "/" + x.date.slice(5, 7)
                      : ""}
                  </small>
                </div>
              ))}
            </div>
          </section>
          <section className="pane">
            <h2>Chi phí theo agent và mô hình</h2>
            <table>
              <thead>
                <tr>
                  {[
                    "Agent",
                    "Mô hình",
                    "Lượt gọi",
                    "Bị chặn",
                    "Đã chi",
                    "Đang giữ",
                  ].map((k) => (
                    <th key={k}>{k}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {d.costs.map((c: Row, i: number) => (
                  <tr key={i}>
                    <td>{c.agent_id}</td>
                    <td>
                      {c.model}
                      <br />
                      <small>{c.provider}</small>
                    </td>
                    <td>{c.calls}</td>
                    <td>{c.blocked}</td>
                    <td>{usd(c.spent)}</td>
                    <td>{usd(c.held)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
            {!d.costs.length && <p>Chưa có lượt gọi mô hình.</p>}
          </section>
        </div>
        <section className="pane notices" ref={alerts} tabIndex={-1}>
          <div className="controls">
            <Bell size={17} />
            <h2>Thông báo ({n.unread})</h2>
            <button
              className="push"
              disabled={!n.unread}
              onClick={async () => {
                try {
                  await api(auth, "notifications", "POST", {
                    through: n.items[0].seq,
                  });
                  reload();
                } catch (x) {
                  note(err(x));
                }
              }}
            >
              <CheckCheck size={14} />
              Đã đọc
            </button>
          </div>
          <small>50 sự kiện gần nhất · tự cập nhật sau 30 giây</small>
          {n.items.map((x: Row) => (
            <div
              key={x.seq}
              className={x.seq > n.seen ? "event fresh" : "event"}
            >
              <strong>{events[x.event_type] || x.event_type}</strong>
              <small>{new Date(x.occurred_at).toLocaleString("vi-VN")}</small>
              <code>{x.trace_id}</code>
            </div>
          ))}
          {!n.items.length && <p>Chưa có thông báo.</p>}
        </section>
      </div>
    </main>
  );
}
