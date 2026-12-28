import { defineConfig } from "@playwright/test";
export default defineConfig({
  testDir: "tests",
  workers: 1,
  timeout: 40000,
  use: {
    baseURL: "http://127.0.0.1:5178",
    viewport: { width: 1440, height: 900 },
    channel: "chrome",
    headless: true,
  },
  webServer: {
    command: "npm run dev",
    url: "http://127.0.0.1:5178",
    reuseExistingServer: false,
  },
});
