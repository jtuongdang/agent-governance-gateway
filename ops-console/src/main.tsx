import { useState, useEffect } from "react";
import { createRoot } from "react-dom/client";
import {
  UserRound,
  LockKeyhole,
  KeyRound,
  ShieldCheck,
  Eye,
  EyeOff,
  LogIn,
} from "lucide-react";
import { session, err, type Session } from "./client";
import { Desktop } from "./Desktop";
import "./styles.css";

const headers = { "X-Sentinel": "console", "Content-Type": "application/json" };
type Options = { local: boolean; sso: boolean; session: Session | null };
async function current(): Promise<Options> {
  const res = await fetch("/v1/auth/session", { headers, cache: "no-store" });
  if (!res.ok) throw Error("Không thể kết nối Gateway");
  return res.json();
}
function Login({
  enter,
  options,
  problem,
}: {
  enter: (s: Session) => void;
  options: Options;
  problem: string;
}) {
  const [token, mode] = useState(false),
    [visible, reveal] = useState(false),
    [error, show] = useState(problem),
    [pending, wait] = useState(false);
  const saved = localStorage.getItem("sentinel.username") ?? "";
  return (
    <main className="login">
      <section className="signin">
        <div className="identity">
          <img src="/sentinel.svg" alt="" width="25" height="25" />
          Sentinel
        </div>
        <h1>{token ? "Token thử nghiệm" : "Đăng nhập"}</h1>
        <p>
          {token
            ? "Sử dụng token vận hành của môi trường lab."
            : "Hệ thống quản trị và giám sát AI Agent"}
        </p>
        {options.local && (
          <form
            key={String(token)}
            onSubmit={async (e) => {
              e.preventDefault();
              if (pending) return;
              const f = new FormData(e.currentTarget);
              show("");
              wait(true);
              try {
                if (token) {
                  enter(session(String(f.get("jwt")).trim()));
                  return;
                }
                const login = String(f.get("login")).trim();
                const r = await fetch("/v1/auth/login", {
                  method: "POST",
                  headers,
                  body: JSON.stringify({
                    login,
                    password: f.get("password"),
                    otp: f.get("otp"),
                  }),
                });
                if (!r.ok)
                  throw Error(
                    r.status === 429
                      ? "Thử lại sau ít phút"
                      : "Kiểm tra tài khoản, mật khẩu và mã xác thực",
                  );
                const { session: s } = await current();
                if (!s) throw Error("Không thể mở phiên");
                if (f.has("remember"))
                  localStorage.setItem("sentinel.username", login);
                else localStorage.removeItem("sentinel.username");
                enter(s);
              } catch (x) {
                show(
                  token
                    ? "Token vận hành không hợp lệ hoặc đã hết hạn"
                    : err(x),
                );
              } finally {
                wait(false);
              }
            }}
          >
            {token ? (
              <div className="entry">
                <KeyRound />
                <input
                  type="password"
                  autoComplete="off"
                  name="jwt"
                  aria-label="Token thử nghiệm"
                  placeholder="Dán token tại đây"
                  required
                  autoFocus
                />
              </div>
            ) : (
              <>
                <div className="entry">
                  <UserRound />
                  <input
                    name="login"
                    aria-label="Tài khoản"
                    placeholder="Tài khoản"
                    autoComplete="username"
                    required
                    defaultValue={saved}
                    autoFocus
                  />
                </div>
                <div className="entry">
                  <LockKeyhole />
                  <input
                    name="password"
                    aria-label="Mật khẩu"
                    type={visible ? "text" : "password"}
                    placeholder="Mật khẩu"
                    autoComplete="current-password"
                    required
                  />
                  <button
                    type="button"
                    aria-label={visible ? "Ẩn ký tự" : "Hiện ký tự"}
                    onClick={() => reveal(!visible)}
                  >
                    {visible ? <EyeOff /> : <Eye />}
                  </button>
                </div>
                <div className="entry">
                  <ShieldCheck />
                  <input
                    aria-label="Mã xác thực 6 số"
                    placeholder="Mã xác thực 6 số"
                    name="otp"
                    inputMode="numeric"
                    autoComplete="one-time-code"
                    pattern="[0-9]{6}"
                    maxLength={6}
                    required
                  />
                </div>
                <label className="remember">
                  <input
                    type="checkbox"
                    name="remember"
                    defaultChecked={!!saved}
                    onChange={(e) => {
                      if (!e.target.checked)
                        localStorage.removeItem("sentinel.username");
                    }}
                  />
                  Ghi nhớ tài khoản
                </label>
              </>
            )}
            <button className="primary" disabled={pending}>
              <LogIn size={17} />
              {pending ? "Đang xác thực…" : token ? "Mở console" : "Đăng nhập"}
            </button>
          </form>
        )}
        {options.sso && (
          <button
            className="sso"
            onClick={() => location.assign("/v1/auth/sso")}
          >
            Đăng nhập SSO
          </button>
        )}
        {error && <div role="alert">{error}</div>}
        {options.local && (
          <button
            className="alt-login"
            disabled={pending}
            onClick={() => {
              mode(!token);
              show("");
              reveal(false);
            }}
          >
            {token ? "Quay lại đăng nhập" : "Dùng token thử nghiệm"}
          </button>
        )}
        <div className="sign-bottom">Sentinel · Agent Governance Gateway</div>
      </section>
    </main>
  );
}
function App() {
  const [options, set] = useState<Options>(),
    [problem, fail] = useState(
      location.search.includes("login=failed") ? "Đăng nhập SSO thất bại" : "",
    );
  useEffect(() => {
    current()
      .then(set)
      .catch(() => fail("Không thể kết nối Gateway"));
  }, []);
  if (!options)
    return (
      <main className="login">
        {problem && (
          <section className="signin">
            <p role="alert">{problem}</p>
            <button onClick={() => location.reload()}>Thử lại</button>
          </section>
        )}
      </main>
    );
  const auth = options.session;
  return auth ? (
    <Desktop
      auth={auth}
      logout={async () => {
        try {
          if (
            !auth.token &&
            !(await fetch("/v1/auth/logout", { method: "POST", headers })).ok
          )
            throw Error();
          fail("");
        } catch {
          fail(
            "Chưa thể thu hồi phiên trên máy chủ. Hãy kết nối lại và đăng xuất.",
          );
        } finally {
          set({ ...options, session: null });
        }
      }}
    />
  ) : (
    <Login
      options={options}
      enter={(s) => set({ ...options, session: s })}
      problem={problem}
    />
  );
}
createRoot(document.getElementById("root")!).render(<App />);
