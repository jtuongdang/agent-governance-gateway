import { useState, type ReactNode, type CSSProperties } from "react";

export function Split({
  children,
  matrix = false,
}: {
  children: [ReactNode, ReactNode];
  matrix?: boolean;
}) {
  const initial = matrix ? 65 : 58;
  const [width, setWidth] = useState(initial);
  const resize = (value: number) =>
    setWidth(Math.max(32, Math.min(70, Math.round(value))));
  return (
    <main
      className={matrix ? "split matrix" : "split"}
      style={{ "--left": width + "%" } as CSSProperties}
    >
      {children[0]}
      <span
        role="separator"
        aria-label="Độ rộng danh sách"
        aria-orientation="vertical"
        aria-valuemin={32}
        aria-valuemax={70}
        aria-valuenow={width}
        aria-valuetext={width + "%"}
        className="divider"
        tabIndex={0}
        title="Kéo để đổi độ rộng · Nhấp đúp để đặt lại"
        onDoubleClick={() => setWidth(initial)}
        onKeyDown={(e) => {
          if (e.key === "ArrowLeft" || e.key === "ArrowRight") {
            e.preventDefault();
            resize(width + (e.key === "ArrowLeft" ? -2 : 2));
          }
          if (e.key === "Home") resize(32);
          if (e.key === "End") resize(70);
          if (e.key === "Enter") setWidth(initial);
        }}
        onPointerDown={(e) => {
          if (e.button === 0) e.currentTarget.setPointerCapture(e.pointerId);
        }}
        onPointerMove={(e) => {
          if (!e.currentTarget.hasPointerCapture(e.pointerId)) return;
          const bounds = e.currentTarget.parentElement!.getBoundingClientRect();
          resize(((e.clientX - bounds.left) * 100) / bounds.width);
        }}
      />
      {children[1]}
    </main>
  );
}
