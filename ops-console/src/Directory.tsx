import { useEffect, useState } from "react";
import { api, err, Row, Session } from "./client";
export function Directory({ auth }: { auth: Session }) {
  const [d, set] = useState<Row>(),
    [mode, tab] = useState("users"),
    [row, edit] = useState<Row>({}),
    [msg, note] = useState(""),
    [secret, reveal] = useState<Row>();
  const [alerts, setAlerts] = useState<Row[]>([]);
  useEffect(() => {
    api(auth, "directory/alerts")
      .then((v) => setAlerts(v.items))
      .catch((x) => note(err(x)));
  }, [auth, d]);
  const load = () =>
    api(auth, "directory")
      .then(set)
      .catch((x) => note(err(x)));
  useEffect(() => {
    void load();
  }, []);
  const user = mode === "users",
    id = user ? "login" : "agent_id";
  if (!d) return <p>{msg || "Đang tải…"}</p>;
  const select = (r: Row) => {
    edit(r);
    note("");
    reveal(undefined);
  };
  return (
    <main className="workspace">
      <div className="controls">
        <h1>Danh tính và phân quyền</h1>
        {[
          ["users", "Người dùng"],
          ["agents", "AI Agent"],
        ].map(([k, v]) => (
          <button
            key={k}
            className={mode === k ? "primary" : ""}
            onClick={() => {
              tab(k);
              select({});
            }}
          >
            {v}
          </button>
        ))}
        <button className="primary push" onClick={() => select({})}>
          + Tạo mới
        </button>
      </div>
      {msg && <p className="notice">{msg}</p>}
      {secret && (
        <div className="pane">
          <strong>Thông tin chỉ hiển thị một lần. Lưu vào kho bí mật.</strong>
          <pre>{JSON.stringify(secret, null, 2)}</pre>
          <button onClick={() => reveal(undefined)}>Đã lưu</button>
        </div>
      )}
      <div className="columns">
        <div>
          <section className="pane">
            <table>
              <thead>
                <tr>
                  <th>Tên</th>
                  <th>{user ? "Vai trò" : "Công cụ"}</th>
                  <th>{user ? "Chi nhánh" : "USD / ngày"}</th>
                  <th>Trạng thái</th>
                </tr>
              </thead>
              <tbody>
                {d[mode].map((r: Row) => (
                  <tr
                    key={r[id]}
                    aria-selected={row[id] === r[id]}
                    onClick={() => select(r)}
                  >
                    <td>
                      <button className="link">{r[id]}</button>
                    </td>
                    <td>{user ? r.role : r.tools.join(", ")}</td>
                    <td>{user ? r.branch : r.daily_budget_usd}</td>
                    <td>{r.active ? "Hoạt động" : "Đã khóa"}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </section>
          {!user && (
            <section className="pane">
              <h2>Sự kiện an toàn</h2>
              {alerts.length === 0 && <p>Chưa có cảnh báo.</p>}
              {alerts.map((x, i) => (
                <p key={i}>
                  <b>{x.event_type}</b> ·{" "}
                  {new Date(x.occurred_at).toLocaleString("vi-VN")} ·{" "}
                  {JSON.parse(x.event_data).agent_id || x.trace_id}
                </p>
              ))}
            </section>
          )}
          {user && (
            <section className="pane">
              <h2>Quyền theo vai trò</h2>
              <table className="permissions">
                <thead>
                  <tr>
                    <th>Vai trò</th>
                    <th>Quyền truy cập</th>
                  </tr>
                </thead>
                <tbody>
                  {d.roles.map((r: Row) => (
                    <tr key={r.role}>
                      <td>{r.role}</td>
                      <td>{r.permissions.join(", ")}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </section>
          )}
        </div>
        <div className="pane record">
          <h2>{row[id] || "Tạo mới"}</h2>
          {!user && row.active && (
            <button
              className="danger"
              onClick={async () => {
                const reason = prompt(
                  "Dừng ngay agent " + row[id] + ". Nhập lý do",
                );
                if (reason?.trim())
                  try {
                    await api(
                      auth,
                      "directory/stop/" + row[id],
                      "POST",
                      { reason },
                      row.version,
                    );
                    select({});
                    await load();
                    note("Đã dừng agent");
                  } catch (x) {
                    note(err(x));
                  }
              }}
            >
              Dừng khẩn cấp
            </button>
          )}
          <form
            key={mode + (row[id] || "new") + row.version}
            onSubmit={async (e) => {
              e.preventDefault();
              const f = new FormData(e.currentTarget);
              const input: Row = { active: f.has("active") };
              if (!row[id]) input.id = f.get("id");
              if (user) {
                input.branch = f.get("branch");
                input.role = f.get("role");
                if (f.get("subject")) input.subject = f.get("subject");
              } else
                Object.assign(input, {
                  tools: f.getAll("tools"),
                  rotate: f.has("rotate"),
                  can_chat: f.has("chat"),
                  daily_cents: Number(f.get("daily")),
                  trace_cents: Number(f.get("trace")),
                  loop_limit: Number(f.get("loop")),
                });
              try {
                const result = await api(
                  auth,
                  "directory/" + mode + (row[id] ? "/" + row[id] : ""),
                  row[id] ? "PUT" : "POST",
                  input,
                  row.version,
                );
                select({});
                reveal(result.credentials);
                note("Đã lưu " + result.id);
                await load();
              } catch (x) {
                note(err(x));
              }
            }}
          >
            {!row[id] && (
              <label>
                Tên đăng nhập hoặc mã agent
                <input name="id" pattern="[a-z][a-z0-9._\-]{2,63}" required />
              </label>
            )}
            {user ? (
              <>
                <label>
                  Vai trò
                  <select name="role" defaultValue={row.role || "Support"}>
                    {d.roles.map((x: Row) => (
                      <option key={x.role}>{x.role}</option>
                    ))}
                  </select>
                </label>
                <label>
                  Chi nhánh
                  <select name="branch" defaultValue={row.branch}>
                    <option>HCM</option>
                    <option>HN</option>
                  </select>
                </label>
                {d.sso && !row[id] && (
                  <label>
                    Subject SSO
                    <input name="subject" />
                  </label>
                )}
              </>
            ) : (
              <>
                {d.tools.map((k: string) => (
                  <label className="inline" key={k}>
                    <input
                      type="checkbox"
                      name="tools"
                      value={k}
                      defaultChecked={row.tools?.includes(k)}
                    />
                    {k}
                  </label>
                ))}
                <label className="inline">
                  <input
                    name="chat"
                    type="checkbox"
                    defaultChecked={row.can_chat ?? true}
                  />
                  Gọi mô hình
                </label>
                <label>
                  Ngân sách ngày (cent USD)
                  <input
                    type="number"
                    name="daily"
                    min="1"
                    required
                    defaultValue={Math.round((row.daily_budget_usd ?? 5) * 100)}
                  />
                </label>
                <label>
                  Trần mỗi trace (cent USD)
                  <input
                    type="number"
                    name="trace"
                    min="1"
                    required
                    defaultValue={Math.round(
                      (row.max_cost_per_trace ?? 0.1) * 100,
                    )}
                  />
                </label>
                <label>
                  Giới hạn lặp
                  <input
                    type="number"
                    name="loop"
                    min="1"
                    max="100"
                    defaultValue={row.loop_limit ?? 3}
                    required
                  />
                </label>
                {row[id] && row[id] !== "playground" && (
                  <label className="inline">
                    <input type="checkbox" name="rotate" />
                    Thay khóa và hủy khóa cũ
                  </label>
                )}
              </>
            )}
            <label className="inline">
              <input
                name="active"
                type="checkbox"
                defaultChecked={row.active ?? true}
              />
              Hoạt động
            </label>
            <button className="primary">Lưu thay đổi</button>
          </form>
        </div>
      </div>
    </main>
  );
}
