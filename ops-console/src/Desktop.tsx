import { useEffect, useRef, useState } from "react";
import {
  BellRing,
  CircleHelp,
  Clock3,
  LogOut,
  X,
  UserRound,
  Building2,
  ChevronRight,
} from "lucide-react";
import { type Session } from "./client";
import { Approvals } from "./Approvals";
import { Policies, Monitor } from "./Operations";
import { Dashboard } from "./Dashboard";
import { Directory } from "./Directory";
import { Playground, Registry } from "./Play";

const modules = [
  { name: "Trang chủ", scope: "", view: null },
  { name: "Phê duyệt", scope: "approvals.read", view: Approvals },
  { name: "Chính sách", scope: "policies.read", view: Policies },
  { name: "Trace & FinOps", scope: "audit.read", view: Monitor },
  { name: "Danh tính", scope: "directory.manage", view: Directory },
  { name: "Playground", scope: "llm.chat", view: Playground },
  { name: "Công cụ", scope: "policies.read", view: Registry },
  { name: "Tổng quan", scope: "audit.read", view: Dashboard },
];
const icons = [
  <>
    <path fill="#ffe9b7" stroke="#a36b37" d="M4 9h12v9H4z" />
    <path fill="#ca4931" stroke="#973123" d="m1 9 9-8 9 8-1.6 2L10 5l-7.4 6Z" />
    <path fill="#377bb7" d="M8 12h4v6H8z" />
  </>,
  <>
    <rect
      x="3"
      y="3"
      width="13"
      height="15"
      rx="1"
      fill="white"
      stroke="#48759d"
    />
    <rect x="6" y="1" width="7" height="4" rx="1" fill="#dd9c29" />
    <path stroke="#93b5d0" d="M6 8h7M6 11h3M6 14h2" />
    <path stroke="#218448" strokeWidth="2.4" fill="none" d="m10 14 3 3 6-7" />
  </>,
  <>
    <path fill="#3982be" stroke="#1e5796" d="M10 1 18 4v6q0 5-8 9-8-4-8-9V4z" />
    <path fill="#ffd064" d="M10 3v13q6-4 6-7V5z" />
    <path fill="#fff" d="M4 6h5v2H4zM4 10h5v2H4z" />
  </>,
  <>
    <path fill="#fff" stroke="#477eab" d="M2 2h13v15H2Z" />
    <path stroke="#398d61" strokeWidth="2" d="M5 6h7M5 9h5M5 12h3" />
    <circle
      cx="13"
      cy="12"
      r="4"
      fill="#d2efff"
      stroke="#4a7595"
      strokeWidth="1.5"
    />
    <path stroke="#d18a29" strokeWidth="3" d="m16 15 3 4" />
  </>,
  <>
    <circle fill="#edb56a" cx="13" cy="6" r="3.5" />
    <path fill="#359761" d="M8 17q0-8 5-8t6 8Z" />
    <circle fill="#ffd18b" stroke="#a57040" cx="7" cy="6" r="4" />
    <path fill="#3b88c8" stroke="#286390" d="M1 18q0-8 6-8t6 8Z" />
  </>,
  <>
    <rect x="1" y="3" width="18" height="13" rx="1" fill="#266395" />
    <path fill="#b5e1fd" d="M3 5h14v9H3z" />
    <path
      fill="none"
      stroke="#175585"
      strokeWidth="1.6"
      d="m5 7 3 2-3 2m5 0h4M6 18h8"
    />
    <circle cx="16" cy="14" r="3" fill="#38a760" />
  </>,
  <>
    <path d="m3 3 14 14" stroke="#d1892c" strokeWidth="4" />
    <path
      d="M13 1q-4 2-3 6L1 16l3 3 9-9q6 1 6-6l-4 3-3-3 3-3Z"
      fill="#849eb3"
      stroke="#46647c"
    />
  </>,
  <>
    <path d="M2 2v16h17" stroke="#536e89" fill="none" />
    <path fill="#3a90cd" d="M4 9h4v7H4z" />
    <path fill="#e99c32" d="M9 5h4v11H9z" />
    <path fill="#26936e" d="M14 2h4v14h-4z" />
  </>,
];
function Icon({ index }: { index: number }) {
  return (
    <svg width="17" height="17" viewBox="0 0 20 20" aria-hidden="true">
      {icons[index]}
    </svg>
  );
}
function Clock() {
  const [now, tick] = useState(() => new Date());
  useEffect(() => {
    const id = setInterval(() => tick(new Date()), 1000);
    return () => clearInterval(id);
  }, []);
  return (
    <time>
      <Clock3 size={14} />
      {now.toLocaleString("vi-VN", {
        hour12: false,
        day: "2-digit",
        month: "2-digit",
        year: "numeric",
        hour: "2-digit",
        minute: "2-digit",
        second: "2-digit",
      })}
    </time>
  );
}

export function Desktop({
  auth,
  logout,
}: {
  auth: Session;
  logout: () => void;
}) {
  const can = (i: number) =>
    i === 0 || auth.permissions.includes(modules[i].scope);
  const first = Math.max(
    0,
    modules.findIndex((_, i) => i > 0 && can(i)),
  );
  const [page, activate] = useState(first),
    [opened, setOpen] = useState(() => (first ? [0, first] : [0]));
  const [alertsRequested, requestAlerts] = useState(false);
  const help = useRef<HTMLDialogElement>(null);
  const activeTab = useRef<HTMLButtonElement>(null);
  function open(i: number, alerts = false) {
    if (!can(i)) return;
    requestAlerts(alerts);
    setOpen((list) => (list.includes(i) ? list : [...list, i]));
    activate(i);
  }
  function close(i: number) {
    if (i === 0) return;
    setOpen(opened.filter((x) => x !== i));
    if (page === i) activate(opened[opened.indexOf(i) - 1]);
  }
  useEffect(() => {
    const timer = setTimeout(logout, Math.max(0, auth.exp * 1000 - Date.now()));
    return () => clearTimeout(timer);
  }, [auth, logout]);
  useEffect(() => {
    document.title = modules[page].name + " – Sentinel";
    activeTab.current?.scrollIntoView({ block: "nearest", inline: "nearest" });
    return () => {
      document.title = "Sentinel · Agent Governance";
    };
  }, [page]);
  useEffect(() => {
    function onKey(e: KeyboardEvent) {
      if (document.querySelector("dialog[open]") || e.isComposing) return;
      if (e.key === "F1") {
        e.preventDefault();
        help.current?.showModal();
      }
      if (e.ctrlKey && e.key === "F4") {
        e.preventDefault();
        close(page);
      }
      if (e.altKey && /^Digit[1-8]$/.test(e.code)) {
        e.preventDefault();
        open(Number(e.code.slice(-1)) - 1);
      }
      if (e.ctrlKey && (e.key === "PageUp" || e.key === "PageDown")) {
        e.preventDefault();
        open(
          opened[
            (opened.indexOf(page) +
              (e.key === "PageDown" ? 1 : -1) +
              opened.length) %
              opened.length
          ],
        );
      }
    }
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  });
  return (
    <>
      <header className="ribbon">
        <nav aria-label="Phân hệ">
          {modules.map((m, i) => (
            <button
              key={m.name}
              disabled={!can(i)}
              aria-pressed={i === page}
              title={
                can(i) ? m.name + " · Alt+" + (i + 1) : "Chưa được cấp quyền"
              }
              onClick={() => open(i)}
            >
              <Icon index={i} />
              {m.name}
            </button>
          ))}
        </nav>
        <button className="exit" aria-label="Đăng xuất" onClick={logout}>
          <LogOut size={16} />
          Đăng xuất
        </button>
      </header>
      {opened.map((i) => {
        const View = modules[i].view;
        return (
          <div
            className="sheet"
            id={"page-" + i}
            role="tabpanel"
            aria-labelledby={"tab-" + i}
            key={i}
            hidden={page !== i}
          >
            {View ? (
              <View
                auth={auth}
                active={page === i}
                onAlertsShown={
                  alertsRequested ? () => requestAlerts(false) : undefined
                }
              />
            ) : (
              <main className="home">
                <div>
                  <img width="66" height="66" src="/sentinel.svg" alt="" />
                  <h1>Sentinel</h1>
                  <h2>Hệ thống quản trị AI Agent</h2>
                  <p>
                    {auth.role} · Chi nhánh {auth.branch}
                  </p>
                  <div className="shortcuts">
                    {modules.map((m, j) =>
                      j && can(j) ? (
                        <button key={j} onClick={() => open(j)}>
                          <Icon index={j} />
                          {m.name}
                          <ChevronRight size={15} />
                        </button>
                      ) : null,
                    )}
                  </div>
                </div>
              </main>
            )}
          </div>
        );
      })}
      <div className="worktabs" role="tablist" aria-label="Cửa sổ đang mở">
        {opened.map((i) => (
          <div
            className={i === page ? "current" : ""}
            key={i}
            onAuxClick={(e) => {
              if (e.button === 1) close(i);
            }}
          >
            <button
              ref={i === page ? activeTab : undefined}
              id={"tab-" + i}
              role="tab"
              tabIndex={page === i ? 0 : -1}
              onKeyDown={(e) => {
                if (e.key !== "ArrowLeft" && e.key !== "ArrowRight") return;
                e.preventDefault();
                const next =
                  opened[
                    (opened.indexOf(i) +
                      (e.key === "ArrowLeft" ? -1 : 1) +
                      opened.length) %
                      opened.length
                  ];
                open(next);
                document.getElementById("tab-" + next)?.focus();
              }}
              aria-selected={i === page}
              aria-controls={"page-" + i}
              onClick={() => open(i)}
            >
              <Icon index={i} />
              {modules[i].name}
            </button>
            {i !== 0 && (
              <button
                className="close"
                aria-label={"Đóng " + modules[i].name}
                onClick={() => close(i)}
                title="Đóng cửa sổ · Ctrl+F4"
              >
                <X size={13} />
              </button>
            )}
          </div>
        ))}
      </div>
      <div className="statusbar">
        <span className="product">
          <img width="16" height="16" src="/sentinel.svg" alt="" />
          Sentinel
        </span>
        <span className="session">
          <UserRound size={14} />
          {auth.role}
        </span>
        <span className="station">
          <Building2 size={14} />
          Chi nhánh {auth.branch}
        </span>
        <span className="status-center">HỆ THỐNG QUẢN TRỊ AI AGENT</span>
        <span className="method">
          {auth.token ? "Token thử nghiệm" : "Phiên xác thực"}
        </span>
        <Clock />
        {can(7) && (
          <button className="alerts" onClick={() => open(7, true)}>
            <BellRing size={14} />
            Thông báo
          </button>
        )}
        <button className="help" onClick={() => help.current?.showModal()}>
          <CircleHelp size={14} />
          Trợ giúp
        </button>
      </div>
      <dialog ref={help} aria-label="Trợ giúp">
        <h2>Phím tắt Sentinel</h2>
        <dl className="meta">
          <dt>Alt + 1 … 8</dt>
          <dd>Mở phân hệ theo thứ tự trên thanh công cụ</dd>
          <dt>Ctrl + PgUp / PgDn</dt>
          <dd>Chuyển cửa sổ</dd>
          <dt>Ctrl + F4</dt>
          <dd>Đóng cửa sổ hiện tại</dd>
          <dt>J / K</dt>
          <dd>Di chuyển trong hộp duyệt</dd>
          <dt>A / R</dt>
          <dd>Mở hộp duyệt hoặc từ chối</dd>
          <dt>Ctrl / ⌘ + Enter</dt>
          <dd>Gửi quyết định sau khi nhập lý do</dd>
        </dl>
        <footer>
          <button className="primary" onClick={() => help.current?.close()}>
            Đóng
          </button>
        </footer>
      </dialog>
    </>
  );
}
