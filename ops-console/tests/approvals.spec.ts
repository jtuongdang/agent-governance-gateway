import { test, expect, type Page } from "@playwright/test";
// API giả lập và đồng hồ giả: kiểm tra số lần đọc chi tiết, mỗi lần đọc thật
// ghi một sự kiện TICKET_VIEWED.
const id = "20000000-0000-4000-8000-000000000001",
  trace = "30000000-0000-4000-8000-000000000001";
async function setup(page: Page) {
  const ticket = {
    ticket_id: id,
    trace_id: trace,
    status: "PENDING",
    version: 1,
    reconciliation_required: false,
    allowed_actions: ["APPROVE", "REJECT"],
    expires_at: new Date(Date.now() + 3600000).toISOString(),
    created_at: new Date().toISOString(),
    decided_at: null,
    order_id: "ORD-1002",
    amount: 300000,
    tool_name: "orders.refund",
    requested_by_user_id: "10000000-0000-4000-8000-000000000001",
    agent_id: "billing-agent",
    branch: "HN",
    policy_id: "p-review",
    policy_version: 1,
    levels: 1,
    stage: 1,
  };
  const count = { details: 0, lists: 0 };
  await page.clock.install();
  await page.route("**/v1/**", async (route) => {
    const url = new URL(route.request().url());
    const path = url.pathname.replace("/v1/", "");
    if (path === "auth/session")
      return route.fulfill({
        json: {
          local: true,
          sso: false,
          session: {
            token: "",
            role: "FinanceApprover",
            permissions: ["approvals.read", "approvals.decide"],
            branch: "HN",
            exp: Date.now() / 1000 + 7200,
          },
        },
      });
    if (path === "approvals") {
      count.lists++;
      const q = url.searchParams;
      const match =
        ["ALL", ticket.status].includes(q.get("status")!) &&
        [null, trace].includes(q.get("trace_id"));
      return route.fulfill({
        json: { items: match ? [ticket] : [], next_cursor: null },
      });
    }
    if (path === "approvals/" + id) {
      count.details++;
      return route.fulfill({
        json: {
          ...ticket,
          resource: {
            version: 1,
            paid_amount: 950000,
            refunded_amount: 0,
            projected_refund: 300000,
            remaining_after: 650000,
          },
          frozen_payload: {},
          payload_hash: "hash",
          ai_rationale: "",
          execution: null,
        },
      });
    }
    if (/\/(approve|reject)$/.test(path)) {
      ticket.status = path.endsWith("approve") ? "APPROVED" : "REJECTED";
      ticket.version++;
      ticket.allowed_actions = [];
      return route.fulfill({ status: 202, json: { ticket_id: id } });
    }
    return route.fulfill({ status: 404, json: { code: "NOT_FOUND" } });
  });
  await page.goto("/");
  const tag = page.locator("aside .sub .tag");
  await expect(tag).toHaveText("Chờ duyệt");
  return {
    ticket,
    count,
    tag,
    async decide(key: string) {
      await page.keyboard.press(key);
      await page.getByPlaceholder("Lý do quyết định").fill("Đã kiểm tra");
      await page.keyboard.press("Control+Enter");
    },
    // Qua ít nhất n chu kỳ 5 giây, mỗi chu kỳ chờ tới khi danh sách được đọc.
    async cycles(n: number) {
      for (let i = 0; i < n; i++) {
        const before = count.lists;
        await page.clock.runFor(5000);
        await expect.poll(() => count.lists).toBeGreaterThan(before);
        await page.waitForLoadState("networkidle");
        await page.waitForTimeout(50);
      }
    },
  };
}
test("Approvals · detail is read once per change and never after completion", async ({
  page,
}) => {
  const { ticket, count, tag, decide, cycles } = await setup(page);
  await cycles(3);
  expect(count.details).toBe(1);
  await decide("a");
  await expect(tag).toHaveText("Đã duyệt");
  await expect(page.locator("tbody tr")).toHaveCount(0);
  await cycles(3);
  expect(count.details).toBe(2);
  ticket.status = "EXECUTING";
  ticket.version++;
  await cycles(1);
  await expect(tag).toHaveText("Đang chạy");
  ticket.reconciliation_required = true;
  await cycles(1);
  await expect(page.getByText("Đang đối soát biên nhận")).toBeVisible();
  await cycles(3);
  expect(count.details).toBe(4);
  ticket.status = "EXECUTED";
  ticket.version++;
  ticket.reconciliation_required = false;
  await cycles(1);
  await expect(tag).toHaveText("Hoàn tất");
  await expect(page.getByText("Đang đối soát biên nhận")).toHaveCount(0);
  await cycles(6);
  expect(count.details).toBe(5);
  // Người dùng mở lại phiếu thì vẫn đọc, và vẫn ghi TICKET_VIEWED.
  await page.getByRole("button", { name: "Đóng", exact: true }).click();
  await page.getByLabel("Trạng thái").selectOption("EXECUTED");
  await page.locator('tr[id="' + id + '"]').click();
  await expect(tag).toHaveText("Hoàn tất");
  await cycles(3);
  expect(count.details).toBe(6);
});
test("Approvals · reconciling ticket in the list is not read again", async ({
  page,
}) => {
  const { ticket, count, cycles } = await setup(page);
  await page.getByLabel("Trạng thái").selectOption("ALL");
  await page.locator('tr[id="' + id + '"]').click();
  await expect(page.locator("aside .sub")).toBeVisible();
  const opened = count.details;
  ticket.reconciliation_required = true;
  await cycles(4);
  await expect(page.getByText("Đang đối soát biên nhận")).toBeVisible();
  expect(count.details).toBe(opened + 1);
});
test("Approvals · shortcut works as soon as the ticket is shown", async ({
  page,
}) => {
  await page.addInitScript(() => {
    new MutationObserver((_, observer) => {
      if (!document.querySelector("aside .sub .tag")) return;
      observer.disconnect();
      window.dispatchEvent(new KeyboardEvent("keydown", { key: "r" }));
    }).observe(document, { subtree: true, childList: true });
  });
  await setup(page);
  await expect(page.getByPlaceholder("Lý do quyết định")).toBeVisible();
});
for (const [status, label] of [
  ["FAILED", "Thất bại"],
  ["EXPIRED", "Hết hạn"],
  ["REJECTED", "Từ chối"],
])
  test("Approvals · stops after " + status, async ({ page }) => {
    const { ticket, count, tag, decide, cycles } = await setup(page);
    if (status === "REJECTED") await decide("r");
    else {
      if (status === "FAILED") {
        await decide("a");
        await expect(tag).toHaveText("Đã duyệt");
      }
      ticket.status = status;
      ticket.version++;
      await cycles(1);
    }
    await expect(tag).toHaveText(label);
    const settled = count.details;
    await cycles(4);
    expect(count.details).toBe(settled);
  });
