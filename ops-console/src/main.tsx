import { useState, useEffect } from "react";
import { createRoot } from "react-dom/client";
import {
  ShieldCheck,
  Inbox,
  SlidersHorizontal,
  Activity,
  LogOut,
  ArrowRight,
  LockKeyhole,
} from "lucide-react";
import { session, err, type Session } from "./client";
import { Approvals } from "./Approvals";
import { Policies, Monitor } from "./Operations";
import "./styles.css";

function Logo() {
  return (
    <span className="logo">
      <ShieldCheck size={22} /> Sentinel
    </span>
  );
}
function Login({ enter }: { enter: (v: Session) => void }) {
  const [error, setError] = useState("");
  return (
    <main className="login">
      <form
        onSubmit={(e) => {
          e.preventDefault();
          try {
            enter(
              session(String(new FormData(e.currentTarget).get("jwt")).trim()),
            );
          } catch (x) {
            setError(err(x));
          }
        }}
      >
        <Logo />
        <h1>Phiên vận hành</h1>
        <p>Đăng nhập bằng token của người vận hành.</p>
        <label>
          <LockKeyhole size={14} /> Access token
          <input
            type="password"
            name="jwt"
            placeholder="Dán token tại đây"
            autoFocus
            required
            autoComplete="off"
          />
        </label>
        {error && <div role="alert">{error}</div>}
        <button className="primary">
          Mở console <ArrowRight size={15} />
        </button>
      </form>
    </main>
  );
}
const tabs = [
  ["approvals.read", "Phê duyệt", Inbox],
  ["policies.read", "Chính sách", SlidersHorizontal],
  ["audit.read", "Trace & FinOps", Activity],
] as const;
function Console({ auth, logout }: { auth: Session; logout: () => void }) {
  const [page, setPage] = useState(
    tabs.findIndex(([p]) => auth.permissions.includes(p)),
  );
  useEffect(() => {
    const timer = setTimeout(logout, Math.max(0, auth.exp * 1000 - Date.now()));
    return () => clearTimeout(timer);
  }, [auth]);
  return (
    <>
      <header>
        <Logo />
        <span className="env">LAB</span>
        <nav>
          {tabs.map(([p, label, Icon], i) => (
            <button
              key={p}
              disabled={!auth.permissions.includes(p)}
              className={page === i ? "active" : ""}
              onClick={() => setPage(i)}
            >
              <Icon size={16} />
              {label}
            </button>
          ))}
        </nav>
        <span className="user">
          {auth.role} <b>{auth.branch}</b>
        </span>
        <button onClick={logout} aria-label="Đăng xuất">
          <LogOut size={17} />
        </button>
      </header>
      {page === 0 ? (
        <Approvals auth={auth} />
      ) : page === 1 ? (
        <Policies auth={auth} />
      ) : page === 2 ? (
        <Monitor auth={auth} />
      ) : (
        <p>Không có quyền truy cập console.</p>
      )}
    </>
  );
}
function App() {
  const [auth, set] = useState<Session | null>(null);
  return auth ? (
    <Console auth={auth} logout={() => set(null)} />
  ) : (
    <Login enter={set} />
  );
}
createRoot(document.getElementById("root")!).render(<App />);
