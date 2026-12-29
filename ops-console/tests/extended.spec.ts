import { test, expect } from "@playwright/test";
import { execFileSync } from "node:child_process";
async function login(page: import("@playwright/test").Page, role: string) {
  await page.goto("/");
  await page.getByRole("button", { name: "Dùng token thử nghiệm" }).click();
  await page.getByPlaceholder("Dán token tại đây").fill(
    execFileSync("python3", ["../infra/issue.py", role], {
      encoding: "utf8",
    }).trim(),
  );
  await page.getByRole("button", { name: "Mở console" }).click();
}
test("6 · Directory and roles", async ({ page }) => {
  await login(page, "SecurityAdmin");
  await expect(
    page.getByRole("heading", { name: "Danh tính và phân quyền" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "AI Agent" }).click();
  await page.getByRole("button", { name: "billing-agent" }).click();
  await expect(page.locator("input[name=daily]")).toHaveValue("500");
  await page.screenshot({ path: "../.local/desktop/directory.png" });
  await page.getByRole("button", { name: "+ Tạo mới" }).click();
  await page.locator("input[name=id]").fill("browser-agent");
  await page.getByRole("button", { name: "Lưu thay đổi" }).click();
  await expect(page.getByText("Đã lưu browser-agent")).toBeVisible();
  await page.getByRole("button", { name: "Đã lưu", exact: true }).click();
  await expect(
    page.getByText("Thông tin chỉ hiển thị một lần.", { exact: false }),
  ).toHaveCount(0);
  await page.getByRole("button", { name: "Đăng xuất" }).click();
  await expect(page.getByLabel("Mã xác thực 6 số")).toBeVisible();
});
test("7 · Review a proposal before execution", async ({ page }) => {
  test.skip(Number(process.env.TEST_PHASE) < 7);
  await login(page, "Manager");
  await page.getByRole("button", { name: "Mẫu tra cứu đơn" }).click();
  await expect(page.getByPlaceholder("Read ORD-1001")).toHaveValue(
    "Read ORD-1001",
  );
  await expect(
    page.getByRole("button", { name: "Xác nhận thao tác" }),
  ).toHaveCount(0);
  await page.getByRole("button", { name: "Gửi yêu cầu" }).click();
  await expect(page.getByText(/orders.read/)).toBeVisible();
  await page.getByRole("button", { name: "Xác nhận thao tác" }).click();
  await expect(
    page.getByRole("heading", { name: /EXECUTED|EXECUTING/ }),
  ).toBeVisible();
  await page.screenshot({ path: "../.local/desktop/play.png" });
});
test("8 · Simulate before publishing", async ({ page }) => {
  test.skip(Number(process.env.TEST_PHASE) < 8);
  await login(page, "PolicyAdmin");
  await page.getByText("p-review", { exact: true }).first().click();
  await page.getByText("Mô phỏng trước khi lưu").click();
  await page.getByLabel("Khoản hoàn mẫu").fill("1100000");
  await page.getByRole("button", { name: "Đánh giá bản nháp" }).click();
  await expect(page.getByText(/2 cấp duyệt/)).toBeVisible();
});
test("9 · Overview filters, notifications, CSV, mobile layout", async ({
  page,
}) => {
  test.skip(Number(process.env.TEST_PHASE) < 9);
  await login(page, "Auditor");
  await page.getByRole("button", { name: "Tổng quan" }).click();
  await expect(page.locator(".day")).toHaveCount(7);
  await page.getByLabel("Kỳ báo cáo").selectOption("30");
  await expect(page.locator(".day")).toHaveCount(30);
  await page.getByRole("button", { name: "Đã đọc" }).click();
  await expect(page.getByText("Thông báo (0)")).toBeVisible();
  const download = page.waitForEvent("download");
  await page.getByRole("button", { name: "Xuất CSV chi phí" }).click();
  const csv = await download;
  const { readFile } = await import("node:fs/promises");
  const data = await readFile(await csv.path(), "utf8");
  expect(data).toContain("spent_micro_usd");
  expect(data).toContain("billing-agent");
  await page.screenshot({ path: "../.local/dashboard.png" });
  await page.setViewportSize({ width: 390, height: 844 });
  await expect(page.getByText("Tổng quan vận hành")).toBeVisible();
  expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBe(
    390,
  );
  await page.screenshot({ path: "../.local/mobile.png" });
  await page.getByRole("button", { name: "Đóng Tổng quan" }).click();
  await page.getByRole("button", { name: "Thông báo" }).click();
  await expect(page.locator(".notices")).toBeFocused();
  await expect(page.getByText("Thông báo (0)")).toBeInViewport();
});
test("10 · Account login, reload and logout", async ({ page }) => {
  test.skip(!process.env.ENROLL_FILE);
  const data = JSON.parse(
    execFileSync(
      "python3",
      [
        "-c",
        `
import os,json,base64,hmac,struct,time
a=next(x for x in json.load(open(os.environ['ENROLL_FILE'])) if x['login']=='support')
b=hmac.digest(base64.b32decode(a['seed']),struct.pack('>Q',int(time.time()//30)),'sha1')
i=b[-1]&15
print(json.dumps([a["password"],"%06d"%((int.from_bytes(b[i:i+4],"big")&0x7fffffff)%1000000)]))
`,
      ],
      { encoding: "utf8" },
    ),
  );
  await page.goto("/");
  await expect(page.getByLabel("Tài khoản", { exact: true })).toBeVisible();
  await page.screenshot({ path: "../.local/desktop/login.png" });
  await page.getByLabel("Ghi nhớ tài khoản").check();
  await page.getByLabel("Tài khoản", { exact: true }).fill("support");
  await page.getByLabel("Mật khẩu").fill(data[0]);
  await page.getByLabel("Mã xác thực 6 số").fill(data[1]);
  await page.getByRole("button", { name: "Đăng nhập", exact: true }).click();
  await expect(
    page.getByRole("heading", { name: "AI Playground" }),
  ).toBeVisible();
  await page.reload();
  await expect(
    page.getByRole("heading", { name: "AI Playground" }),
  ).toBeVisible();
  await page.getByRole("button", { name: "Đăng xuất" }).click();
  await expect(page.getByLabel("Tài khoản", { exact: true })).toBeVisible();
  await page.reload();
  await expect(page.getByLabel("Tài khoản", { exact: true })).toHaveValue(
    "support",
  );
  await expect(page.getByLabel("Mật khẩu")).toHaveValue("");
  await expect(page.getByLabel("Mã xác thực 6 số")).toHaveValue("");
  await page.getByLabel("Ghi nhớ tài khoản").uncheck();
  await page.reload();
  await expect(page.getByLabel("Tài khoản", { exact: true })).toHaveValue("");
});
test("Desktop · switch, close, preserve draft, role shortcuts and help", async ({
  page,
}) => {
  await login(page, "PolicyAdmin");
  await page.getByText("p-review", { exact: true }).first().click();
  const divider = page.getByRole("separator", { name: "Độ rộng danh sách" });
  await divider.press("ArrowLeft");
  await expect(divider).toHaveAttribute("aria-valuenow", "63");
  const bounds = (await divider.boundingBox())!;
  await page.mouse.move(bounds.x + 3, bounds.y + 25);
  await page.mouse.down();
  await page.mouse.move(720, bounds.y + 25);
  await page.mouse.up();
  await expect(divider).toHaveAttribute("aria-valuenow", "50");
  await page.getByLabel("Lý do thay đổi").fill("Bản nháp");
  await page.getByRole("button", { name: "Công cụ", exact: true }).click();
  await expect(page.getByRole("cell", { name: "orders.note" })).toBeVisible();
  await page.screenshot({ path: "../.local/desktop/registry.png" });
  await page.getByRole("tab", { name: "Chính sách" }).click();
  await expect(page.getByLabel("Lý do thay đổi", { exact: true })).toHaveValue(
    "Bản nháp",
  );
  await expect(divider).toHaveAttribute("aria-valuenow", "50");
  await page.getByRole("button", { name: "Đóng Công cụ" }).click();
  await expect(page.getByRole("tab")).toHaveCount(2);
  await page.keyboard.press("F1");
  await expect(page.getByRole("dialog", { name: "Trợ giúp" })).toBeVisible();
  await page.keyboard.press("Escape");
  await page.keyboard.press("Control+F4");
  await expect(page.getByRole("tab", { selected: true })).toHaveText(
    "Trang chủ",
  );
  await expect(page.getByRole("tab")).toHaveCount(1);
  await page.screenshot({ path: "../.local/desktop/home.png" });
  await page.keyboard.press("Alt+5");
  await expect(page.getByRole("tab")).toHaveCount(1);
  await page.keyboard.press("Alt+3");
  await expect(page.getByRole("tab", { selected: true })).toHaveText(
    "Chính sách",
  );
  await expect(page.getByLabel("Lý do thay đổi")).toHaveValue("");
});
