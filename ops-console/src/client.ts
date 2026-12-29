export type Row = Record<string, any>;
export type Session = {
  token: string;
  role: string;
  permissions: string[];
  branch: string;
  exp: number;
};
export function session(token: string): Session {
  const claims = JSON.parse(
    atob(token.split(".")[1].replace(/-/g, "+").replace(/_/g, "/")),
  );
  if (claims.aud !== "gateway-ops" || claims.exp * 1000 < Date.now())
    throw Error("Cần token vận hành còn hiệu lực");
  return { ...claims, token };
}
export async function api(
  auth: Session,
  path: string,
  method = "GET",
  data?: Row,
  version?: number,
): Promise<Row> {
  const headers: Record<string, string> = {
    ...(auth.token
      ? { Authorization: "Bearer " + auth.token }
      : { "X-Sentinel": "console" }),
  };
  if (data) headers["Content-Type"] = "application/json";
  if (version) headers["If-Match"] = '"' + version + '"';
  if (method === "DELETE")
    headers["X-Change-Reason"] = "Operator confirmed removal";
  const res = await fetch("/v1/" + path, {
    method,
    headers,
    body: data ? JSON.stringify(data) : undefined,
    cache: "no-store",
  });
  const body = res.status === 204 ? {} : await res.json();
  if (!res.ok) throw Error(res.status + " · " + (body.code || res.statusText));
  return body;
}
export const money = (v: number) => v.toLocaleString("vi-VN") + " ₫";
export const time = (v: string) =>
  v ? new Date(v).toLocaleTimeString("vi-VN", { hour12: false }) : "—";
export const short = (v: string) =>
  (v?.startsWith("10000000-") ? v.slice(-8) : v?.slice(0, 8)) ?? "—";
export const err = (e: unknown) =>
  e instanceof Error ? e.message : "Không thể kết nối";
