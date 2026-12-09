const { test: base, expect } = require("@playwright/test");

const actor = {
  id: "00000000-0000-0000-0000-000000000001",
  sid: "S-1-5-21-1-2-3-1001",
  userName: "EXAMPLE\\admin",
  role: "Admin",
  updatedAtUtc: "2026-01-01T10:00:00Z",
  updatedBy: "EXAMPLE\\admin"
};
const reader = {
  ...actor,
  id: "00000000-0000-0000-0000-000000000002",
  sid: "S-1-5-21-1-2-3-1002",
  userName: "EXAMPLE\\reader",
  role: "User"
};

const test = base.extend({
  api: async ({ page }, use) => {
    const api = {
      role: "Admin",
      managementEnabled: true,
      users: [{ ...actor }, { ...reader }],
      endpoints: [],
      endpointDetail: null,
      requests: [],
      pageErrors: [],
      unexpected: [],
      delayList: null,
      delayMutation: null,
      failNextMutation: null,
      nextId: 3
    };
    page.on("pageerror", error => api.pageErrors.push(error.message));
    await page.route("**/health/ready", route => route.fulfill({ status: 200, body: "Healthy" }));
    await page.route("**/api/v1/dashboard/**", async route => {
      const request = route.request();
      const path = new URL(request.url()).pathname;
      const method = request.method();
      const body = request.postData() ? request.postDataJSON() : null;
      api.requests.push({ method, path, body });
      const json = (status, data) => route.fulfill({
        status, contentType: "application/json", body: JSON.stringify(data)
      });
      if (path === "/api/v1/dashboard/me") {
        return json(200, {
          userName: actor.userName,
          sid: actor.sid,
          role: api.role,
          canManageAccess: api.role === "Admin" && api.managementEnabled,
          requiresAntiforgery: api.managementEnabled
        });
      }
      if (path === "/api/v1/dashboard/overview") {
        return json(200, {
          generatedAtUtc: "2026-01-01T10:00:00Z",
          staleAfterMinutes: 90,
          counts: { total: api.endpoints.length, healthy: api.endpoints.length, failed: 0, unreported: 0 },
          dailyObservations: [],
          endpoints: api.endpoints
        });
      }
      if (api.endpointDetail && path === "/api/v1/dashboard/endpoints/HOST") {
        return json(200, api.endpointDetail);
      }
      if (api.endpointDetail && path === "/api/v1/dashboard/endpoints/HOST/firewall-inventory") {
        return json(200, { ruleCount: 0, rules: [], collectedAtUtc: "2026-01-01T10:00:00Z" });
      }
      if (api.endpointDetail && path === "/api/v1/dashboard/endpoints/HOST/firewall-drift") {
        return json(200, { state: "NoBaseline" });
      }
      if (path === "/api/v1/dashboard/advisory/status") {
        return json(200, { enabled: false, ready: false, readiness: "Disabled" });
      }
      if (path === "/api/v1/dashboard/antiforgery") {
        return json(200, { requestToken: "synthetic-ui-csrf" });
      }
      if (path.startsWith("/api/v1/dashboard/access/users")) {
        if (api.role !== "Admin" || !api.managementEnabled) {
          return json(403, { detail: "Administrator access is required." });
        }
        if (method === "GET") {
          const users = api.users.map(user => ({ ...user }));
          if (api.delayList) await api.delayList;
          return json(200, users);
        }
        if (request.headers()["x-dashboard-csrf"] !== "synthetic-ui-csrf") {
          return json(403, { detail: "Missing test CSRF header." });
        }
        if (api.delayMutation) await api.delayMutation;
        if (api.failNextMutation) {
          const failure = api.failNextMutation;
          api.failNextMutation = null;
          return json(failure.status, { detail: failure.detail });
        }
        if (method === "POST") {
          const sequence = api.nextId++;
          const added = {
            ...actor,
            id: `00000000-0000-0000-0000-${String(sequence).padStart(12, "0")}`,
            sid: `S-1-5-21-1-2-3-${1000 + sequence}`,
            userName: body.userName,
            role: body.role
          };
          api.users.push(added);
          return json(201, added);
        }
        const id = path.split("/").at(-1);
        const user = api.users.find(item => item.id === id);
        if (user && method === "PUT") {
          user.role = body.role;
          return json(200, user);
        }
        if (user && method === "DELETE") {
          api.users = api.users.filter(item => item.id !== id);
          return route.fulfill({ status: 204 });
        }
      }
      api.unexpected.push(`${method} ${path}`);
      return json(404, { detail: "Unexpected test request." });
    });
    await use(api);
    expect(api.unexpected).toEqual([]);
    expect(api.pageErrors).toEqual([]);
  }
});

async function openSettings(page) {
  await page.goto("/dashboard/");
  await expect(page.locator("#settings-button")).toBeVisible();
  await expect(page.locator("#settings-dialog")).not.toBeVisible();
  await page.getByRole("button", { name: "Ustawienia", exact: true }).click();
  await expect(page.getByRole("dialog", { name: "Ustawienia", exact: true })).toBeVisible();
  await expect(page.locator("#access-controls")).toBeEnabled();
}

function setApplicationEndpoint(api, applicationFacts) {
  const attributes = [
    { attributeName: "software.zabbix.agent.version", version: "7.0.23" },
    { attributeName: "software.qualys.agent.version", version: "6.4.1.22" }
  ].map(item => ({
    attributeName: item.attributeName,
    observedValue: JSON.stringify(item.version),
    expectedValue: JSON.stringify(item.version),
    observedValueType: "string",
    expectedValueType: "string",
    state: "InSync",
    canRemediate: false
  }));
  api.endpoints = [{
    computerName: "HOST",
    fullyQualifiedDomainName: "host.example.test",
    operatingSystem: "Windows Server",
    agentVersion: "0.1.20",
    lastSeenUtc: "2026-01-01T10:00:00Z",
    status: "healthy",
    checkCount: 5,
    failedCheckCount: 0,
    failedChecks: [],
    attributeNames: [...attributes, ...applicationFacts].map(item => item.attributeName)
  }];
  api.endpointDetail = {
    ...api.endpoints[0],
    latest: { results: [] },
    history: [],
    operationalFacts: [
      { attributeName: "PendingReboot", value: "false", valueType: "boolean" },
      ...applicationFacts
    ],
    attributeDrift: {
      computerName: "HOST",
      policyName: "host.example.test#rev1",
      enforcementMode: "ManualApproval",
      attributes
    }
  };
}

test("Admin opens settings beside Refresh and closes with keyboard/focus restoration", async ({ page, api }, testInfo) => {
  await openSettings(page);
  await page.screenshot({ path: testInfo.outputPath("settings-desktop.png") });
  await expect(page.locator("#refresh-button + #settings-button")).toBeVisible();
  await expect(page.locator("#access-nav")).toHaveCount(0);
  await expect(page.getByRole("tab", { name: "Zarządzanie dostępem" })).toBeFocused();
  for (let index = 0; index < 16; index++) {
    await page.keyboard.press("Tab");
    const focus = await page.evaluate(() => ({
      insideDialog: Boolean(document.activeElement.closest("#settings-dialog")),
      documentFocused: document.hasFocus(),
      element: document.activeElement.tagName
    }));
    // Native dialogs may let Tab move focus to browser chrome, but not the background page.
    expect(focus.insideDialog || !focus.documentFocused, `Tab ${index + 1}: ${JSON.stringify(focus)}`).toBe(true);
  }
  await page.keyboard.press("Escape");
  await expect(page.locator("#settings-dialog")).not.toBeVisible();
  await expect(page.locator("#settings-button")).toBeFocused();
  await page.getByRole("button", { name: "Strona główna", exact: true }).click();
  await expect(page.locator("#access-section")).not.toBeVisible();
  expect(api.requests.some(request => request.method !== "GET")).toBe(false);
});

test("User and compatibility-mode Admin cannot open access settings", async ({ page, api }) => {
  api.role = "User";
  await page.goto("/dashboard/");
  await expect(page.locator("#current-user")).toContainText("User");
  await expect(page.locator("#settings-button")).toBeHidden();
  await page.getByRole("button", { name: "Strona główna", exact: true }).click();
  await expect(page.locator("#access-section")).not.toBeVisible();
  await page.locator("#settings-button").evaluate(button => button.click());
  await expect(page.locator("#settings-dialog")).not.toBeVisible();
  api.role = "Admin";
  api.managementEnabled = false;
  await page.reload();
  await expect(page.locator("#current-user")).toContainText("tryb zgodności");
  await expect(page.locator("#settings-button")).toBeHidden();
  expect(api.requests.some(request => request.path.includes("/access/"))).toBe(false);
});

test("Admin adds, changes and removes access through the existing CSRF-protected API", async ({ page, api }) => {
  await openSettings(page);
  await expect(page.locator("#access-role")).toHaveValue("User");
  await page.getByLabel("Użytkownik domenowy", { exact: true }).fill("EXAMPLE\\new-reader");
  await page.locator("#access-role").selectOption("Admin");
  page.once("dialog", dialog => dialog.accept());
  await page.getByRole("button", { name: "Dodaj dostęp", exact: true }).click();
  const row = page.locator("#access-users-table tr").filter({ hasText: "EXAMPLE\\new-reader" });
  await expect(row).toBeVisible();
  await expect(page.locator("#access-status")).toHaveText("Dostęp został dodany.");
  await expect(row.getByRole("combobox")).toHaveValue("Admin");
  await expect(page.locator("#access-role")).toHaveValue("User");
  await row.getByRole("combobox").selectOption("User");
  page.once("dialog", dialog => dialog.accept());
  await row.getByRole("button", { name: "Zapisz rolę" }).click();
  await expect(page.locator("#access-status")).toHaveText("Zmiany zostały zapisane.");
  expect(api.users.find(user => user.userName === "EXAMPLE\\new-reader").role).toBe("User");
  page.once("dialog", dialog => dialog.accept());
  await row.getByRole("button", { name: "Odbierz dostęp" }).click();
  await expect(row).toHaveCount(0);
  expect(api.users).toEqual([actor, reader]);
  expect(api.requests.filter(request => request.method !== "GET").map(request => request.method))
    .toEqual(["POST", "PUT", "DELETE"]);
});

test("Refresh preserves drafts and closing requires explicit discard", async ({ page, api }) => {
  await openSettings(page);
  const draftName = page.getByLabel("Użytkownik domenowy", { exact: true });
  const readerRole = page.getByRole("combobox", { name: "Rola użytkownika EXAMPLE\\reader" });
  await draftName.fill("EXAMPLE\\unsaved");
  await readerRole.selectOption("Admin");
  await page.getByRole("button", { name: "Odśwież listę", exact: true }).click();
  await expect(page.locator("#access-controls")).toBeEnabled();
  await expect(draftName).toHaveValue("EXAMPLE\\unsaved");
  await expect(readerRole).toHaveValue("Admin");
  page.once("dialog", dialog => dialog.dismiss());
  await page.keyboard.press("Escape");
  await expect(page.locator("#settings-dialog")).toBeVisible();
  await expect(draftName).toHaveValue("EXAMPLE\\unsaved");
  page.once("dialog", dialog => dialog.accept());
  await page.getByRole("button", { name: "Zamknij ustawienia" }).click();
  await expect(page.locator("#settings-dialog")).not.toBeVisible();
  expect(api.requests.some(request => request.method !== "GET")).toBe(false);
});

test("Failed saves retain input and pending writes cannot be dismissed", async ({ page, api }) => {
  await openSettings(page);
  api.failNextMutation = { status: 409, detail: "Simulated role conflict." };
  await page.getByLabel("Użytkownik domenowy", { exact: true }).fill("EXAMPLE\\retry-reader");
  await page.getByRole("button", { name: "Dodaj dostęp", exact: true }).click();
  await expect(page.locator("#access-error")).toContainText("Simulated role conflict.");
  await expect(page.locator("#access-user-name")).toHaveValue("EXAMPLE\\retry-reader");
  await expect(page.locator("#access-controls")).toBeEnabled();
  let release;
  api.delayMutation = new Promise(resolve => { release = resolve; });
  try {
    await page.getByRole("button", { name: "Dodaj dostęp", exact: true }).click();
    await expect.poll(() => api.requests.filter(request => request.method === "POST").length).toBe(2);
    await expect(page.locator("#settings-close")).toBeDisabled();
    await page.keyboard.press("Escape");
    await expect(page.locator("#settings-dialog")).toBeVisible();
  } finally {
    release();
  }
  await expect(page.locator("#access-status")).toHaveText("Dostęp został dodany.");
  await expect(page.locator("#access-error")).toBeHidden();
  await expect(page.locator("#settings-close")).toBeEnabled();
  expect(api.users.find(user => user.userName === "EXAMPLE\\retry-reader").role).toBe("User");
});

test("Permission loss closes settings and discards a late access-list response", async ({ page, api }) => {
  await page.goto("/dashboard/");
  await expect(page.locator("#settings-button")).toBeVisible();
  const pendingResponse = page.waitForResponse(response =>
    new URL(response.url()).pathname === "/api/v1/dashboard/access/users");
  let release;
  api.delayList = new Promise(resolve => { release = resolve; });
  try {
    await page.locator("#settings-button").click();
    await expect.poll(() => api.requests.filter(request => request.path === "/api/v1/dashboard/access/users").length).toBe(1);
    api.role = "User";
    await page.locator("#refresh-button").evaluate(button => button.click());
    await expect(page.locator("#settings-button")).toBeHidden();
    await expect(page.locator("#settings-dialog")).not.toBeVisible();
  } finally {
    release();
  }
  await (await pendingResponse).finished();
  await page.evaluate(() => new Promise(requestAnimationFrame));
  await expect(page.locator("#access-users-table")).toBeEmpty();
  await expect(page.locator("#refresh-button")).toBeFocused();
});

test("Reopening settings ignores the previous access-list response", async ({ page, api }) => {
  await page.goto("/dashboard/");
  await expect(page.locator("#settings-button")).toBeVisible();
  const pendingResponse = page.waitForResponse(response =>
    new URL(response.url()).pathname === "/api/v1/dashboard/access/users");
  let release;
  api.delayList = new Promise(resolve => { release = resolve; });
  try {
    await page.locator("#settings-button").click();
    await expect.poll(() => api.requests.filter(request => request.path === "/api/v1/dashboard/access/users").length).toBe(1);
    await page.getByRole("button", { name: "Zamknij ustawienia" }).click();
    api.delayList = null;
    api.users.push({
      ...reader,
      id: "00000000-0000-0000-0000-000000000003",
      sid: "S-1-5-21-1-2-3-1003",
      userName: "EXAMPLE\\recent-reader"
    });
    await page.locator("#settings-button").click();
    await expect(page.locator("#access-users-table")).toContainText("EXAMPLE\\recent-reader");
  } finally {
    release();
  }
  await (await pendingResponse).finished();
  await page.evaluate(() => new Promise(requestAnimationFrame));
  await expect(page.locator("#access-users-table")).toContainText("EXAMPLE\\recent-reader");
});

test("Settings remains usable within a narrow viewport", async ({ page, api }, testInfo) => {
  await page.setViewportSize({ width: 375, height: 812 });
  await openSettings(page);
  await page.screenshot({ path: testInfo.outputPath("settings-mobile.png") });
  const bounds = await page.locator("#settings-dialog").boundingBox();
  expect(bounds.x).toBeGreaterThanOrEqual(0);
  expect(bounds.x + bounds.width).toBeLessThanOrEqual(375);
  expect(bounds.y).toBeGreaterThanOrEqual(0);
  expect(bounds.y + bounds.height).toBeLessThanOrEqual(812);
  await expect(page.locator("#settings-navigation")).toHaveAttribute("aria-orientation", "horizontal");
  const input = page.getByLabel("Użytkownik domenowy", { exact: true });
  await input.fill("EXAMPLE\\mobile-reader");
  await expect(input).toHaveValue("EXAMPLE\\mobile-reader");
  const panel = await page.locator("#access-section").boundingBox();
  const inputBounds = await input.boundingBox();
  expect(inputBounds.x + inputBounds.width).toBeLessThanOrEqual(panel.x + panel.width + 1);
});

test("Installed application versions are separate from agents and the dashboard has ExampleOrg branding", async ({ page, api }, testInfo) => {
  api.role = "User";
  setApplicationEndpoint(api, [
    { attributeName: "software.google.chrome.version", value: "\"131.0.1.2\"", valueType: "string" },
    { attributeName: "software.notepadplusplus.version", value: "\"8.8.8\"", valueType: "string" }
  ]);
  await page.goto("/dashboard/");
  await expect(page).toHaveTitle("ExampleOrg Central Policy Dashboard");
  await expect(page.getByRole("link", { name: "ExampleOrg Central Policy Dashboard", exact: true })).toBeVisible();
  await page.locator("#overview-nodes-table").getByRole("button", { name: "HOST", exact: true }).click();
  const applications = page.locator("#node-dialog .application-facts");
  await expect(applications).toBeVisible();
  await expect(applications).toContainText("Google Chrome");
  await expect(applications).toContainText("131.0.1.2");
  await expect(applications).toContainText("Notepad++");
  await expect(applications).toContainText("8.8.8");
  await expect(applications).not.toContainText("zabbix");
  const agents = page.locator("#node-dialog .attribute-group[aria-label='Agenty i usługi']");
  await expect(agents).toContainText("software.zabbix.agent.version");
  await expect(agents).toContainText("software.qualys.agent.version");
  await expect(agents).not.toContainText("Chrome");
  await expect(page.locator("#node-dialog [data-remediation-attribute]")).toHaveCount(0);
  await applications.scrollIntoViewIfNeeded();
  await page.screenshot({ path: testInfo.outputPath("applications-desktop.png") });
  await page.setViewportSize({ width: 375, height: 812 });
  await applications.scrollIntoViewIfNeeded();
  const dialog = page.locator("#node-dialog");
  const bounds = await dialog.boundingBox();
  expect(bounds.x).toBeGreaterThanOrEqual(0);
  expect(bounds.x + bounds.width).toBeLessThanOrEqual(375);
  expect(await dialog.evaluate(element => element.scrollWidth <= element.clientWidth)).toBe(true);
  await page.screenshot({ path: testInfo.outputPath("applications-mobile.png") });
  expect(api.requests.some(request => request.method !== "GET")).toBe(false);
});

test("Absent applications have no application attributes or section", async ({ page, api }) => {
  api.role = "User";
  setApplicationEndpoint(api, []);
  await page.goto("/dashboard/");
  await page.locator("#overview-nodes-table").getByRole("button", { name: "HOST", exact: true }).click();
  await expect(page.locator("#node-dialog")).toContainText("PendingReboot");
  await expect(page.locator("#node-dialog .application-facts")).toHaveCount(0);
  await expect(page.locator("#node-dialog")).not.toContainText("software.google.chrome.version");
  await expect(page.locator("#node-dialog")).not.toContainText("software.notepadplusplus.version");
});
