import { useEffect, useState } from "react";
import { api, err, Row, Session } from "./client";
import { Send, ShieldCheck, RefreshCw, FileText } from "lucide-react";
const usageLabels: Record<string, string> = {
  input_tokens: "Token vào",
  output_tokens: "Token ra",
  cost_micros: "Chi phí (µUSD)",
  currency: "Tiền tệ",
};
export function Playground({ auth }: { auth: Session }) {
  const [prompt, type] = useState(""),
    [sent, remember] = useState(""),
    [models, set] = useState<Row[]>([]),
    [chat, answer] = useState<Row>(),
    [result, show] = useState<Row>(),
    [busy, wait] = useState(false),
    [error, note] = useState("");
  useEffect(() => {
    api(auth, "play/models")
      .then((v) => set(v.models))
      .catch((x) => note(err(x)));
  }, []);
  async function run(path: string, data?: Row) {
    wait(true);
    note("");
    try {
      const v = await api(auth, "play/" + path, data ? "POST" : "GET", data);
      if (path === "chat") answer(v);
      else show(v);
    } catch (x) {
      note(err(x));
    } finally {
      wait(false);
    }
  }
  const call = chat?.message?.tool_calls?.[0];
  return (
    <main className="workspace play">
      <div className="controls">
        <h1>AI Playground</h1>
        <label htmlFor="model">Mô hình</label>
        <select id="model" form="play" name="tier" disabled={busy}>
          {models.map((x, i) => (
            <option key={i} value={i ? "reasoning" : "cheap_fast"}>
              {i ? "Suy luận" : "Nhanh"} · {x.backend} / {x.model}
            </option>
          ))}
        </select>
      </div>
      {error && <p role="alert">{error}</p>}
      <div className="columns">
        <div>
          <form
            id="play"
            className="pane"
            onSubmit={(e) => {
              e.preventDefault();
              const f = new FormData(e.currentTarget);
              answer(undefined);
              show(undefined);
              remember(prompt);
              void run("chat", { content: prompt, tier: f.get("tier") });
            }}
          >
            <div className="controls">
              <h2>
                <label htmlFor="request">Nội dung yêu cầu</label>
              </h2>
              <button
                className="push"
                type="button"
                disabled={busy}
                onClick={() => type("Read ORD-1001")}
              >
                <FileText size={15} />
                Mẫu tra cứu đơn
              </button>
            </div>
            <textarea
              id="request"
              value={prompt}
              onChange={(e) => type(e.target.value)}
              disabled={busy}
              placeholder="Read ORD-1001"
              maxLength={3000}
              required
            />
            <footer>
              <small>{prompt.length} / 3000 ký tự</small>
              <button
                type="button"
                disabled={busy || !prompt}
                onClick={() => type("")}
              >
                Xóa nội dung
              </button>
              <button
                className="primary"
                disabled={busy || !models.length || !prompt.trim()}
              >
                <Send size={15} />
                {busy && !chat ? "Đang xử lý…" : "Gửi yêu cầu"}
              </button>
            </footer>
          </form>
          <section className="pane response">
            <h2>{call ? "Đề xuất của mô hình" : "Phản hồi của mô hình"}</h2>
            <div className="scroll">
              {!chat ? (
                <div className="empty">
                  {busy
                    ? "Đang xử lý yêu cầu…"
                    : "Gửi yêu cầu để xem phản hồi."}
                </div>
              ) : (
                <>
                  <dl className="meta">
                    <dt>Đã gửi</dt>
                    <dd>{sent}</dd>
                    <dt>Trạng thái</dt>
                    <dd>{chat.status}</dd>
                    {chat.message?.content && (
                      <>
                        <dt>Phản hồi</dt>
                        <dd>{chat.message.content}</dd>
                      </>
                    )}
                    {call && (
                      <>
                        <dt>Công cụ</dt>
                        <dd>
                          <code>{call.tool_name}</code>
                        </dd>
                      </>
                    )}
                  </dl>
                  {call && <pre>{JSON.stringify(call.args, null, 2)}</pre>}
                </>
              )}
            </div>
            {call && !result && (
              <footer>
                <small>Kiểm tra công cụ và tham số trước khi xác nhận.</small>
                <button
                  className="primary"
                  disabled={busy}
                  onClick={() =>
                    run("confirm/" + chat!.trace_id + "/" + chat!.usage_id, {})
                  }
                >
                  <ShieldCheck size={16} /> Xác nhận thao tác
                </button>
              </footer>
            )}
          </section>
        </div>
        <section className="pane">
          <h2>Thông tin phiên thử nghiệm</h2>
          <dl className="meta">
            <dt>Agent</dt>
            <dd>playground</dd>
            <dt>Vai trò</dt>
            <dd>{auth.role}</dd>
            <dt>Mã truy vết</dt>
            <dd>{chat?.trace_id || "—"}</dd>
            <dt>Mô hình</dt>
            <dd>{chat?.model || "—"}</dd>
            {Object.entries(chat?.usage ?? {}).map(([k, v]) => (
              <div key={k}>
                <dt>{usageLabels[k] ?? k}</dt>
                <dd>{String(v)}</dd>
              </div>
            ))}
          </dl>
          <div className="controls">
            <h2>Kết quả thực thi{result && " · " + result.status}</h2>
            {result &&
              ["APPROVED", "EXECUTING", "PENDING_APPROVAL"].includes(
                result.status,
              ) && (
                <button
                  className="push"
                  disabled={busy}
                  onClick={() =>
                    run("result/" + chat!.trace_id + "/" + result.operation_id)
                  }
                >
                  <RefreshCw size={15} />
                  Cập nhật trạng thái
                </button>
              )}
          </div>
          {result ? (
            <pre>{JSON.stringify(result.result ?? result, null, 2)}</pre>
          ) : (
            <p>Chưa thực thi thao tác nào.</p>
          )}
        </section>
      </div>
    </main>
  );
}
export function Registry({ auth }: { auth: Session }) {
  const writable = auth.permissions.includes("policies.write");
  const [saving, save] = useState(false);
  const [items, set] = useState<Row[]>([]),
    [error, note] = useState("");
  const load = () =>
    api(auth, "registry")
      .then((v) => set(v.items))
      .catch((x) => note(err(x)));
  useEffect(() => {
    void load();
  }, []);
  return (
    <main className="workspace">
      <div className="controls">
        <h1>Danh mục công cụ</h1>
        <button
          className="push"
          disabled={saving}
          onClick={() => {
            note("");
            void load();
          }}
        >
          <RefreshCw size={15} />
          Tải lại
        </button>
      </div>
      {error && <p role="alert">{error}</p>}
      <div className="registry">
        <table>
          <thead>
            <tr>
              {[
                "Công cụ",
                "Trạng thái",
                "Phương thức",
                "Đường dẫn",
                "Phiên bản",
                "Epoch",
                "Lý do thay đổi",
              ].map((k) => (
                <th key={k}>{k}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {items.map((t) => (
              <tr key={t.tool_name}>
                <td>{t.tool_name}</td>
                <td>
                  <span className={"tag " + (t.enabled ? "ALLOW" : "DENY")}>
                    {t.enabled ? "Đang bật" : "Đã tắt"}
                  </span>
                </td>
                <td>{t.method}</td>
                <td>
                  <code>{t.route_template}</code>
                </td>
                <td>{t.version}</td>
                <td>{t.policy_epoch}</td>
                <td>
                  <form
                    onSubmit={async (e) => {
                      e.preventDefault();
                      const f = e.currentTarget;
                      save(true);
                      try {
                        await api(
                          auth,
                          "registry/" + t.tool_name,
                          "PUT",
                          {
                            enabled: !t.enabled,
                            reason: new FormData(f).get("reason"),
                          },
                          t.version,
                        );
                        f.reset();
                        note("");
                        await load();
                      } catch (x) {
                        note(err(x));
                      } finally {
                        save(false);
                      }
                    }}
                  >
                    <input
                      aria-label={"Lý do thay đổi " + t.tool_name}
                      placeholder="Nhập lý do"
                      name="reason"
                      required
                      maxLength={200}
                      disabled={!writable || saving}
                    />
                    <button
                      disabled={!writable || saving}
                      className={t.enabled ? "danger" : "primary"}
                    >
                      {t.enabled ? "Tắt công cụ" : "Bật công cụ"}
                    </button>
                  </form>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </main>
  );
}
