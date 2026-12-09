const { defineConfig } = require("@playwright/test");

module.exports = defineConfig({
  testDir: "./tests/browser",
  workers: 1,
  use: {
    baseURL: "http://127.0.0.1:8923",
    headless: true,
    viewport: { width: 1440, height: 1000 },
    screenshot: "only-on-failure"
  },
  webServer: {
    command: "python3 -m http.server 8923 --bind 127.0.0.1 --directory src/CentralPolicy.Api/wwwroot",
    url: "http://127.0.0.1:8923/dashboard/",
    reuseExistingServer: false,
    timeout: 30000
  }
});
