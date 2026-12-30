import { test, expect } from "@playwright/test";
import { execFileSync } from "node:child_process";
test("Operator review, policy and trace screens", async ({ page }) => {
  const errors: string[] = [];
  page.on("pageerror", (e) => errors.push(e.message));
  async function login(role: string) {
    await page.goto("/");
    await page.getByRole("button", { name: "Dùng token thử nghiệm" }).click();
    const jwt = execFileSync("python3", ["../infra/issue.py", role], {
      encoding: "utf8",
    }).trim();
    await page.getByPlaceholder("Dán token tại đây").fill(jwt);
    await page.getByRole("button", { name: "Mở console" }).click();
  }
  await login("FinanceApprover");
  await page.getByRole("row").filter({ hasText: "ORD-1002" }).last().click();
  const expected = process.env.TICKET_ID!;
  await page.locator('tr[id="' + expected + '"]').click();
  await expect(page.getByText("550.000 ₫")).toBeVisible();
  await expect(page.getByRole("button", { name: "Chính sách" })).toBeDisabled();
  let sends = 0,
    details = 0;
  page.on("request", (r) => {
    if (r.url().endsWith("/approve")) sends++;
    if (r.url().endsWith("/approvals/" + expected)) details++;
  });
  await page.screenshot({ path: "../.local/inbox.png" });
  await page.getByRole("tab", { name: "Trang chủ" }).click();
  await page.keyboard.press("a");
  await expect(page.getByRole("dialog")).toHaveCount(0);
  await page.getByRole("tab", { name: "Phê duyệt" }).click();
  await page.keyboard.press("a");
  await expect(page.getByRole("dialog")).toBeVisible();
  expect(sends).toBe(0);
  await page.getByPlaceholder("Lý do quyết định").fill("Đã kiểm tra biên nhận");
  await page.keyboard.press("Control+Enter");
  await expect(page.getByText("Hoàn tất", { exact: true }).last()).toBeVisible({
    timeout: 12000,
  });
  expect(sends).toBe(1);
  const settled = details;
  await page.waitForTimeout(11000);
  expect(details).toBe(settled);
  await login("PolicyAdmin");
  await expect(
    page.getByText("p-review", { exact: true }).first(),
  ).toBeVisible();
  await page.screenshot({ path: "../.local/policies.png" });
  await login("Auditor");
  await expect(page.getByText("mock-fast-v1").first()).toBeVisible();
  await page.getByPlaceholder("Trace ID").fill(process.env.TRACE_ID!);
  await page.getByRole("button", { name: "Tra cứu" }).click();
  await expect(page.getByText("TICKET_CREATED", { exact: true })).toBeVisible();
  await page.getByRole("button", { name: "Xác minh sổ" }).click();
  await expect(page.getByText(/VERIFIED|PARTIAL|UNANCHORED/)).toBeVisible();
  await page.screenshot({ path: "../.local/monitor.png" });
  expect(errors).toEqual([]);
});
