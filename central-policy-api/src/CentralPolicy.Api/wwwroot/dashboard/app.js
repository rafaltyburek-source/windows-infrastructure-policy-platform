"use strict";

const state = {
  overview: null,
  status: "all",
  search: "",
  attributeSearch: "",
  drifts: [],
  driftsFilter: "",
  advisoryStatus: null,
  access: null,
  accessUnavailable: false,
  requestToken: null,
  accessUsers: [],
  accessLoading: false,
  accessSaving: false,
  accessRequestId: 0,
  firewallInventories: new Map(),
  refreshRemaining: 30
};

const dashboardTimeZone = "Europe/Warsaw";
const applicationAttributeLabels = {
  "software.google.chrome.version": "Google Chrome",
  "software.notepadplusplus.version": "Notepad++"
};

const elements = {
  error: document.querySelector("#error-alert"),
  generatedAt: document.querySelector("#generated-at"),
  currentUser: document.querySelector("#current-user"),
  countdown: document.querySelector("#refresh-countdown"),
  statusFilter: document.querySelector("#status-filter"),
  search: document.querySelector("#node-search"),
  attributeSearch: document.querySelector("#attribute-search"),
  searchTable: document.querySelector("#search-table"),
  searchEmpty: document.querySelector("#search-empty"),
  searchCount: document.querySelector("#search-count"),
  searchExport: document.querySelector("#search-export"),
  table: document.querySelector("#nodes-table"),
  empty: document.querySelector("#nodes-empty"),
  overviewTable: document.querySelector("#overview-nodes-table"),
  overviewEmpty: document.querySelector("#overview-nodes-empty"),
  driftsTable: document.querySelector("#drifts-table"),
  driftsEmpty: document.querySelector("#drifts-empty"),
  driftsRefresh: document.querySelector("#drifts-refresh"),
  driftsFilter: document.querySelector("#drifts-filter"),
  driftsExport: document.querySelector("#drifts-export"),
  advisoryDot: document.querySelector("#advisory-dot"),
  advisoryLabel: document.querySelector("#advisory-label"),
  advisoryStatus: document.querySelector("#advisory-status"),
  advisoryDialog: document.querySelector("#advisory-dialog"),
  advisoryDialogTitle: document.querySelector("#advisory-dialog-title"),
  advisoryDialogContent: document.querySelector("#advisory-dialog-content"),
  settingsButton: document.querySelector("#settings-button"),
  settingsDialog: document.querySelector("#settings-dialog"),
  settingsClose: document.querySelector("#settings-close"),
  settingsNavigation: document.querySelector("#settings-navigation"),
  settingsTabs: Array.from(document.querySelectorAll("[data-settings-target]")),
  settingsPanels: document.querySelectorAll("[data-settings-panel]"),
  accessSection: document.querySelector("#access-section"),
  accessControls: document.querySelector("#access-controls"),
  accessForm: document.querySelector("#access-form"),
  accessUserName: document.querySelector("#access-user-name"),
  accessRole: document.querySelector("#access-role"),
  accessRefresh: document.querySelector("#access-refresh"),
  accessError: document.querySelector("#access-error"),
  accessTable: document.querySelector("#access-users-table"),
  accessEmpty: document.querySelector("#access-empty"),
  accessStatus: document.querySelector("#access-status"),
  dialog: document.querySelector("#node-dialog"),
  dialogTitle: document.querySelector("#dialog-title"),
  dialogContent: document.querySelector("#dialog-content"),
  healthDot: document.querySelector("#health-dot"),
  healthLabel: document.querySelector("#health-label")
};

function escapeHtml(value) {
  return String(value ?? "")
    .replaceAll("&", "&amp;")
    .replaceAll("<", "&lt;")
    .replaceAll(">", "&gt;")
    .replaceAll('"', "&quot;")
    .replaceAll("'", "&#039;");
}

function showDashboardSection(target) {
  document.querySelectorAll(".page-section").forEach(section => {
    const visible = target === "home" || target === section.id;
    section.classList.toggle("hidden", !visible);
  });
  document.querySelectorAll(".nav-link").forEach(item => {
    item.classList.toggle("active", target !== "home" && item.dataset.target === target);
  });
  document.querySelector(".home-link").classList.toggle("active", target === "home");
  window.scrollTo({ top: 0, behavior: "smooth" });
}

function parseUtcDate(value) {
  if (!value) return null;
  const text = String(value);
  return new Date(/[zZ]$|[+-]\d{2}:\d{2}$/.test(text) ? text : `${text}Z`);
}

function formatDate(value) {
  if (!value) return "—";
  return new Intl.DateTimeFormat("pl-PL", {
    dateStyle: "short",
    timeStyle: "medium",
    timeZone: dashboardTimeZone
  }).format(parseUtcDate(value));
}

function formatDay(value) {
  return new Intl.DateTimeFormat("pl-PL", {
    weekday: "short",
    day: "2-digit",
    month: "2-digit",
    timeZone: dashboardTimeZone
  }).format(parseUtcDate(value));
}

function statusLabel(status) {
  return status === "unreported" ? "Unreported" :
    status === "failed" ? "Failed" : "Healthy";
}

function statusBadge(status) {
  return `<span class="status-badge ${escapeHtml(status)}">${escapeHtml(statusLabel(status))}</span>`;
}

async function api(path, options = {}) {
  const method = (options.method ?? "GET").toUpperCase();
  const headers = { Accept: "application/json", ...(options.headers ?? {}) };
  if (state.access?.requiresAntiforgery && !["GET", "HEAD"].includes(method)) {
    if (!state.requestToken) {
      state.requestToken = (await api("/api/v1/dashboard/antiforgery")).requestToken;
    }
    headers["X-Dashboard-CSRF"] = state.requestToken;
  }
  const response = await fetch(path, {
    ...options,
    credentials: "same-origin",
    headers
  });
  if (response.status === 401) {
    const error = new Error("Logowanie domenowe nie powiodło się. Dodaj witrynę do strefy Local Intranet lub podaj poświadczenia domenowe.");
    error.status = response.status;
    throw error;
  }
  if (response.status === 403) {
    state.requestToken = null;
    const error = new Error("Brak uprawnień do tej operacji lub dostęp do panelu został cofnięty.");
    error.status = response.status;
    throw error;
  }
  if (!response.ok) {
    const contentType = response.headers.get("content-type") ?? "";
    const problem = contentType.includes("application/json") ? await response.json() : null;
    const detail = typeof problem?.detail === "string" ? ` ${problem.detail}` : "";
    throw new Error(`API zwróciło HTTP ${response.status}.${detail}`);
  }
  if (response.status === 202 || response.status === 204) return null;
  return response.json();
}

function hasAdminAccess() {
  return state.access?.role === "Admin";
}

function canManageAccess() {
  return hasAdminAccess() && state.access?.canManageAccess === true;
}

async function refreshAccess() {
  try {
    const previous = state.access;
    const access = await api("/api/v1/dashboard/me");
    if (previous?.sid !== access.sid || previous?.userName !== access.userName) {
      state.requestToken = null;
    }
    state.access = access;
    elements.currentUser.textContent = access.requiresAntiforgery
      ? `${access.userName} · ${access.role}`
      : `${access.userName} · pełny dostęp (tryb zgodności)`;
    elements.settingsButton.classList.toggle("hidden", !canManageAccess());
    if (previous?.role === "Admin" && access.role !== "Admin") {
      renderDrifts();
      if (elements.dialog.open) elements.dialog.close();
      if (elements.advisoryDialog.open) elements.advisoryDialog.close();
    }
    if (!canManageAccess()) closeSettings(true);
    if (state.accessUnavailable) {
      showDashboardSection("overview-section");
      state.accessUnavailable = false;
    }
  } catch (error) {
    state.access = null;
    state.requestToken = null;
    state.accessUnavailable = true;
    elements.settingsButton.classList.add("hidden");
    closeSettings(true);
    document.querySelectorAll(".page-section").forEach(section => section.classList.add("hidden"));
    if (elements.dialog.open) elements.dialog.close();
    if (elements.advisoryDialog.open) elements.advisoryDialog.close();
    throw error;
  }
}

function showError(error) {
  elements.error.textContent = error.message ?? String(error);
  elements.error.classList.remove("hidden");
}

function clearError() {
  elements.error.classList.add("hidden");
  elements.error.textContent = "";
}

async function checkHealth() {
  try {
    const response = await fetch("/health/ready", { credentials: "same-origin" });
    if (!response.ok) throw new Error();
    elements.healthDot.className = "health-dot ready";
    elements.healthLabel.textContent = "API i SQL gotowe";
  } catch {
    elements.healthDot.className = "health-dot failed";
    elements.healthLabel.textContent = "API lub SQL niedostępne";
  }
}

function renderCounts(overview) {
  document.querySelector("#count-total").textContent = overview.counts.total;
  document.querySelector("#count-healthy").textContent = overview.counts.healthy;
  document.querySelector("#count-failed").textContent = overview.counts.failed;
  document.querySelector("#count-unreported").textContent = overview.counts.unreported;
  document.querySelector("#unreported-threshold").textContent =
    `Brak raportu przez ${overview.staleAfterMinutes} min`;
}

function renderDailyChart(days) {
  const chart = document.querySelector("#daily-chart");
  const maximum = Math.max(...days.map(day => day.count), 1);
  chart.innerHTML = days.map(day => {
    const height = Math.max(3, Math.round((day.count / maximum) * 150));
    return `<div class="bar-column" title="${escapeHtml(day.count)} obserwacji">
      <span class="bar-value">${escapeHtml(day.count)}</span>
      <span class="bar" style="height:${height}px"></span>
      <span class="bar-label">${escapeHtml(formatDay(day.dateUtc))}</span>
    </div>`;
  }).join("");
}

function renderAttention(endpoints) {
  const container = document.querySelector("#attention-list");
  const attention = endpoints
    .filter(node => node.status !== "healthy")
    .slice(0, 8);
  if (attention.length === 0) {
    container.innerHTML = `<div class="empty-state">Wszystkie serwery raportują poprawnie.</div>`;
    return;
  }
  container.innerHTML = attention.map(node => `
    <div class="attention-item">
      ${statusBadge(node.status)}
      <div>
        <button class="node-link" data-node="${escapeHtml(node.computerName)}">${escapeHtml(node.computerName)}</button>
        <small>${escapeHtml(node.failedChecks.join(", ") || "Brak aktualnego raportu")}</small>
      </div>
      <span class="subtle">${escapeHtml(formatDate(node.latestCollectedAtUtc))}</span>
    </div>`).join("");
}

function filteredNodes() {
  if (!state.overview) return [];
  const search = state.search.trim().toLocaleLowerCase("pl");
  return state.overview.endpoints.filter(node => {
    const statusMatches = state.status === "all" || node.status === state.status;
    const haystack = `${node.computerName} ${node.fullyQualifiedDomainName ?? ""} ${node.operatingSystem ?? ""} ${node.agentVersion ?? ""} ${(node.attributeNames ?? []).join(" ")}`.toLocaleLowerCase("pl");
    return statusMatches && (!search || haystack.includes(search));
  });
}

function filteredSearchNodes() {
  if (!state.overview) return [];
  const search = state.attributeSearch.trim().toLocaleLowerCase("pl");
  if (!search) return [];
  return state.overview.endpoints
    .map(node => ({
      node,
      matches: (node.attributeNames ?? []).filter(name =>
        name.toLocaleLowerCase("pl").includes(search))
    }))
    .filter(item =>
      `${item.node.computerName} ${item.node.fullyQualifiedDomainName ?? ""}`.toLocaleLowerCase("pl").includes(search) ||
      item.matches.length > 0);
}

function renderSearch() {
  const results = filteredSearchNodes();
  elements.searchTable.innerHTML = results.map(({ node, matches }) => `
    <tr>
      <td><button class="node-link" data-node="${escapeHtml(node.computerName)}">${escapeHtml(node.computerName)}</button></td>
      <td>${statusBadge(node.status)}</td>
      <td>${escapeHtml(matches.join(", ") || "Dopasowanie nazwy endpointa")}</td>
      <td>${escapeHtml(formatDate(node.latestCollectedAtUtc))}</td>
      <td><button class="button secondary node-link" data-node="${escapeHtml(node.computerName)}">Szczegóły</button></td>
    </tr>`).join("");
  elements.searchEmpty.classList.toggle("hidden", results.length !== 0 || !state.attributeSearch.trim());
  elements.searchCount.textContent = state.attributeSearch.trim()
    ? `${results.length} wyników`
    : "Wpisz frazę, aby rozpocząć wyszukiwanie.";
  elements.searchExport.disabled = results.length === 0;
}

function csvCell(value) {
  return `"${String(value ?? "").replaceAll('"', '""')}"`;
}

function exportSearchResults() {
  const rows = filteredSearchNodes();
  if (rows.length === 0) return;
  const csv = [
    ["FQDN", "Status", "MatchedAttributes", "LastReport"],
    ...rows.map(({ node, matches }) => [
      node.fullyQualifiedDomainName,
      statusLabel(node.status),
      matches.join("; ") || "EndpointName",
      formatDate(node.latestCollectedAtUtc)
    ])
  ].map(row => row.map(csvCell).join(",")).join("\r\n");
  const blob = new Blob(["\uFEFF", csv], { type: "text/csv;charset=utf-8" });
  const link = document.createElement("a");
  link.href = URL.createObjectURL(blob);
  link.download = "endpoint-search-results.csv";
  link.click();
  URL.revokeObjectURL(link.href);
}

function renderNodes() {
  const nodes = filteredNodes();
  const renderRows = () => nodes.map(node => {
    const checks = node.status === "unreported"
      ? "Brak aktualnego raportu"
      : node.failedCheckCount > 0
        ? `<span class="failed-count">${node.failedCheckCount} failed</span> / ${node.checkCount}`
        : `<span class="pass-count">${node.checkCount} pass</span>`;
    return `<tr>
      <td>${statusBadge(node.status)}</td>
      <td>
        <button class="node-link" data-node="${escapeHtml(node.computerName)}">${escapeHtml(node.computerName)}</button>
        <div class="subtle">${escapeHtml(node.operatingSystem ?? "—")}</div>
      </td>
      <td>
        ${escapeHtml(formatDate(node.latestCollectedAtUtc))}
        <div class="subtle">Odebrano: ${escapeHtml(formatDate(node.latestReceivedAtUtc))}</div>
      </td>
      <td>${escapeHtml(node.agentVersion ?? "—")}</td>
      <td>${checks}</td>
      <td><button class="button secondary node-link" data-node="${escapeHtml(node.computerName)}">Szczegóły</button></td>
    </tr>`;
  }).join("");
  elements.empty.classList.toggle("hidden", nodes.length !== 0);
  elements.table.innerHTML = renderRows();
  elements.overviewEmpty.classList.toggle("hidden", nodes.length !== 0);
  elements.overviewTable.innerHTML = renderRows();
}

function remediationStatus(remediation) {
  if (!remediation) {
    return `<span class="status-badge failed">Nie zatwierdzono</span>`;
  }
  const labels = {
    Pending: `Pending · wykonanie ${formatDate(remediation.estimatedExecutionAtUtc)}`,
    Claimed: `Claimed · wykonanie ${formatDate(remediation.estimatedExecutionAtUtc)}`,
    Succeeded: "Succeeded · remediacja potwierdzona",
    Failed: `Failed · ${escapeHtml(remediation.resultMessage ?? "próba remediacji nie powiodła się")}`
  };
  const label = labels[remediation.status] ?? remediation.status;
  const className = remediation.status === "Succeeded"
    ? "healthy"
    : remediation.status === "Failed"
      ? "failed"
      : "unreported";
  return `<span class="status-badge ${className}">${label}</span>`;
}

function filteredDrifts() {
  const search = state.driftsFilter.trim().toLocaleLowerCase("pl");
  return state.drifts.filter(item => {
    const haystack = [
      item.computerName,
      item.attributeName,
      item.observedValue,
      item.expectedValue,
      item.policyName
    ].join(" ").toLocaleLowerCase("pl");
    return !search || haystack.includes(search);
  });
}

function renderDrifts() {
  const drifts = filteredDrifts();
  elements.driftsTable.innerHTML = drifts.map(item => {
    const active = item.activeRemediation;
    const locked = active && ["Pending", "Claimed", "Succeeded"].includes(active.status);
    const label = locked
      ? active.status === "Succeeded"
        ? "Remediacja wykonana"
        : active.status === "Claimed"
        ? `Claimed · wykonanie ${formatDate(active.estimatedExecutionAtUtc)}`
        : `Pending · wykonanie ${formatDate(active.estimatedExecutionAtUtc)}`
      : active?.status === "Failed"
        ? "Retry remediation"
        : active?.status === "Succeeded"
          ? "Approve remediation again"
          : "Approve remediation to baseline";
    return `<tr>
      <td><button class="node-link" data-node="${escapeHtml(item.computerName)}">${escapeHtml(item.computerName)}</button></td>
      <td>${escapeHtml(item.attributeName)}</td>
      <td>${renderFactValue(item.observedValue, "String")}</td>
      <td>${renderFactValue(item.expectedValue, "String")}</td>
      <td>${remediationStatus(active)}</td>
      <td>${hasAdminAccess() ? `<button class="button secondary advisory-button"
          ${state.advisoryStatus?.enabled && state.advisoryStatus?.ready ? "" : "disabled"}
          data-advisory-attribute="${escapeHtml(item.attributeName)}"
          data-advisory-endpoint="${escapeHtml(item.computerName)}">Analyze with AI</button>
          <button class="button remediation-button" ${locked ? "disabled" : ""}
          data-remediation-attribute="${escapeHtml(item.attributeName)}"
          data-remediation-endpoint="${escapeHtml(item.computerName)}">${escapeHtml(label)}</button>`
        : `<span class="subtle">Tylko podgląd</span>`}</td>
    </tr>`;
  }).join("");
  elements.driftsEmpty.classList.toggle("hidden", drifts.length !== 0);
  elements.driftsEmpty.textContent = state.driftsFilter.trim() && drifts.length === 0
    ? "Brak driftów pasujących do filtra."
    : "Brak driftów wymagających remediacji.";
  elements.driftsExport.disabled = drifts.length === 0;
}

async function refreshDrifts() {
  elements.driftsTable.innerHTML = `<tr><td colspan="6"><div class="empty-state">Ładowanie driftów...</div></td></tr>`;
  elements.driftsEmpty.classList.add("hidden");
  try {
    state.drifts = await api("/api/v1/dashboard/remediation-drifts");
    renderDrifts();
  } catch (error) {
    elements.driftsTable.innerHTML = "";
    elements.driftsEmpty.textContent = error.message;
    elements.driftsEmpty.classList.remove("hidden");
  }
}

async function refreshAdvisoryStatus() {
  try {
    state.advisoryStatus = await api("/api/v1/dashboard/advisory/status");
    const ready = state.advisoryStatus.enabled && state.advisoryStatus.ready;
    elements.advisoryDot.classList.toggle("ready", ready);
    elements.advisoryDot.classList.toggle("failed", !ready);
    elements.advisoryDot.title = ready
      ? "vLLM gotowy do pracy"
      : `vLLM niedostępny: ${state.advisoryStatus.readiness}`;
    elements.advisoryLabel.textContent = ready
      ? "vLLM gotowy"
      : `vLLM: ${state.advisoryStatus.readiness}`;
    elements.advisoryStatus.textContent = ready
      ? `Tryb doradczy: gotowy · ${state.advisoryStatus.modelId} · automatyczne wykonanie wyłączone`
      : `Tryb doradczy: vLLM niegotowy (${state.advisoryStatus.readiness})`;
    renderDrifts();
  } catch (error) {
    state.advisoryStatus = null;
    elements.advisoryDot.classList.remove("ready");
    elements.advisoryDot.classList.add("failed");
    elements.advisoryDot.title = "Nie można sprawdzić gotowości vLLM";
    elements.advisoryLabel.textContent = "vLLM: błąd statusu";
    elements.advisoryStatus.textContent = `Tryb doradczy: ${error.message}`;
  }
}

async function showAdvisory(button) {
  const endpoint = button.dataset.advisoryEndpoint;
  const attributeName = button.dataset.advisoryAttribute;
  if (!hasAdminAccess() ||
      !endpoint ||
      !attributeName ||
      !state.advisoryStatus?.enabled ||
      !state.advisoryStatus?.ready) return;

  button.disabled = true;
  elements.advisoryDialogTitle.textContent = `${endpoint} · ${attributeName}`;
  elements.advisoryDialogContent.innerHTML =
    `<div class="empty-state">Analiza driftu przez model...</div>`;
  elements.advisoryDialog.showModal();
  try {
    const result = await api(
      `/api/v1/dashboard/endpoints/${encodeURIComponent(endpoint)}/advisory-analysis`,
      {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ attributeName })
      });
    const analysis = result.analysis;
    elements.advisoryDialogContent.innerHTML = `
      <div class="detail-meta">
        <div class="meta-card"><span>Model</span><strong>${escapeHtml(result.modelId)}</strong></div>
        <div class="meta-card"><span>Ryzyko</span><strong>${escapeHtml(analysis.riskLevel)}</strong></div>
        <div class="meta-card"><span>Wygenerowano</span><strong>${escapeHtml(formatDate(result.generatedAtUtc))}</strong></div>
        <div class="meta-card"><span>Wykonanie automatyczne</span><strong>Wyłączone</strong></div>
      </div>
      <section class="history-section"><h3>Diagnoza</h3><p>${escapeHtml(analysis.diagnosis)}</p></section>
      <section class="history-section"><h3>Prawdopodobna przyczyna</h3><p>${escapeHtml(analysis.likelyCause)}</p></section>
      <section class="history-section"><h3>Wpływ</h3><p>${escapeHtml(analysis.impact)}</p></section>
      <section class="history-section"><h3>Rekomendacja</h3><p>${escapeHtml(analysis.recommendation)}</p></section>
      <section class="history-section"><h3>Walidacja</h3><ol>${
        analysis.validationSteps.map(step => `<li>${escapeHtml(step)}</li>`).join("")
      }</ol></section>
      ${result.powerShellPreview ? `<section class="history-section">
        <h3>Deterministyczny podgląd PowerShell</h3>
        <p class="operational-note">Wygenerowany przez allowlistę API, nie przez model. Kod nie został wykonany.</p>
        <pre>${escapeHtml(result.powerShellPreview)}</pre>
      </section>` : ""}`;
  } catch (error) {
    elements.advisoryDialogContent.innerHTML =
      `<div class="alert">${escapeHtml(error.message)}</div>`;
  } finally {
    button.disabled = false;
  }
}

function exportDrifts() {
  const rows = filteredDrifts();
  if (rows.length === 0) return;
  const csv = [
    ["Endpoint", "Attribute", "Observed", "Baseline", "RemediationStatus", "EstimatedExecution"],
    ...rows.map(item => [
      item.computerName,
      item.attributeName,
      item.observedValue,
      item.expectedValue,
      item.activeRemediation?.status ?? "Not approved",
      item.activeRemediation ? formatDate(item.activeRemediation.estimatedExecutionAtUtc) : ""
    ])
  ].map(row => row.map(csvCell).join(",")).join("\r\n");
  const blob = new Blob(["\uFEFF", csv], { type: "text/csv;charset=utf-8" });
  const link = document.createElement("a");
  link.href = URL.createObjectURL(blob);
  link.download = "configuration-drifts.csv";
  link.click();
  URL.revokeObjectURL(link.href);
}

function renderOverview(overview) {
  state.overview = overview;
  elements.generatedAt.textContent = `Stan wygenerowany: ${formatDate(overview.generatedAtUtc)}`;
  renderCounts(overview);
  renderDailyChart(overview.dailyObservations);
  renderAttention(overview.endpoints);
  renderNodes();
  renderSearch();
}

function parseFactValue(value) {
  try {
    return JSON.parse(value);
  } catch {
    return value;
  }
}

function isFactScalar(value) {
  return value === null ||
    value === undefined ||
    typeof value === "string" ||
    typeof value === "number" ||
    typeof value === "boolean";
}

function formatFactScalar(value) {
  if (value === null || value === undefined || value === "") return "—";
  if (typeof value === "boolean") return value ? "true" : "false";
  return String(value);
}

function getFactItemLabel(item, index) {
  if (item && typeof item === "object" && !Array.isArray(item)) {
    return item.InterfaceAlias ?? item.Name ?? item.DisplayName ?? item.Id ?? `#${index + 1}`;
  }
  return `#${index + 1}`;
}

function renderFactRows(value, label = "", omittedKeys = []) {
  if (isFactScalar(value)) {
    return `<div class="fact-row">
      <span class="fact-name">${escapeHtml(label || "Wartość")}</span>
      <span class="fact-value">${escapeHtml(formatFactScalar(value))}</span>
    </div>`;
  }

  if (Array.isArray(value)) {
    if (value.length === 0) {
      return label ? `<div class="fact-row">
        <span class="fact-name">${escapeHtml(label)}</span>
        <span class="fact-value">—</span>
      </div>` : "";
    }

    if (value.every(isFactScalar)) {
      return `<div class="fact-row">
        <span class="fact-name">${escapeHtml(label || "Wartość")}</span>
        <span class="fact-value">${escapeHtml(value.map(formatFactScalar).join(", "))}</span>
      </div>`;
    }

    return `<div class="fact-group">
      ${label ? `<div class="fact-group-title">${escapeHtml(label)}</div>` : ""}
      ${value.map((item, index) => {
        const itemLabel = getFactItemLabel(item, index);
        const identityKeys = item && typeof item === "object" && !Array.isArray(item)
          ? ["InterfaceAlias", "Name", "DisplayName", "Id"].filter(key => key in item)
          : [];
        return `<div class="fact-group-item">
          <div class="fact-item-title">${escapeHtml(itemLabel)}</div>
          ${renderFactRows(item, "", [...omittedKeys, ...identityKeys])}
        </div>`;
      }).join("")}
    </div>`;
  }

  const rows = Object.entries(value)
    .filter(([key]) => !omittedKeys.includes(key))
    .map(([key, child]) => renderFactRows(child, key, []))
    .join("");
  return label
    ? `<div class="fact-group">
        <div class="fact-group-title">${escapeHtml(label)}</div>
        ${rows || `<div class="fact-value">—</div>`}
      </div>`
    : rows;
}

function renderFactValue(value, valueType) {
  if (value === null || value === undefined) {
    return `<div class="fact-value">brak</div>`;
  }
  const parsed = parseFactValue(value);
  if (isFactScalar(parsed)) {
    return `<div class="fact-value">${escapeHtml(formatFactScalar(parsed))}</div>`;
  }
  if (Array.isArray(parsed) && parsed.every(isFactScalar)) {
    return `<div class="fact-value">${escapeHtml(parsed.map(formatFactScalar).join(", ") || "—")}</div>`;
  }
  return renderFactRows(parsed, "", []);
}

function prettyDetails(value) {
  try {
    return JSON.stringify(JSON.parse(value), null, 2);
  } catch {
    return value;
  }
}

function renderRawDetails(value) {
  return `<details class="raw-details">
    <summary>Pokaż JSON techniczny</summary>
    <pre>${escapeHtml(prettyDetails(value))}</pre>
  </details>`;
}

function renderChecks(results) {
  if (!results?.length) return `<div class="empty-state">Brak wyników kontroli.</div>`;
  return `<div class="check-grid">${results.map(result => `
    <article class="check-card ${result.status === "Pass" ? "" : "failed"}">
      <header>
        <strong>${escapeHtml(result.name)}</strong>
        ${statusBadge(result.status === "Pass" ? "healthy" : "failed")}
      </header>
      <div class="subtle">${escapeHtml(formatDate(result.checkedAtUtc))}</div>
      <details class="raw-details check-details">
        <summary>Pokaż szczegóły kontroli</summary>
        <div class="fact-list">${renderFactRows(parseFactValue(result.details))}</div>
        ${renderRawDetails(result.details)}
      </details>
    </article>`).join("")}</div>`;
}

function firewallRuleLabel(rule) {
  const action = rule.action ?? "—";
  const name = rule.displayName || rule.name || "Reguła bez nazwy";
  const protocol = Array.isArray(rule.protocol) && rule.protocol.length
    ? ` · ${rule.protocol.join(", ")}`
    : "";
  return `${action} · ${name}${protocol}`;
}

function renderFirewallRule(rule, index, computerName) {
  return `<li>
    <details class="firewall-rule-details"
      data-firewall-endpoint="${escapeHtml(computerName)}"
      data-firewall-rule-index="${escapeHtml(index)}">
      <summary>${escapeHtml(firewallRuleLabel(rule))}</summary>
      <div class="fact-list firewall-rule-facts"></div>
    </details>
  </li>`;
}

function renderFirewallInventory(inventory, computerName) {
  if (!inventory) return "";
  const rules = inventory.rules ?? [];
  state.firewallInventories.set(computerName, rules);
  const baseline = inventory.baseline;
  const preview = rules.slice(0, 5);
  const baselineAction = !hasAdminAccess()
    ? ""
    : baseline?.status === "PendingApproval"
    ? `<button class="button secondary firewall-approve-button"
        data-firewall-baseline="${escapeHtml(baseline.id)}"
        data-firewall-endpoint="${escapeHtml(computerName)}">Zatwierdź baseline</button>`
    : `<button class="button secondary firewall-capture-button" data-firewall-capture="true"
        data-firewall-endpoint="${escapeHtml(computerName)}">Przygotuj baseline z bieżącej ewidencji</button>`;
  return `<section class="history-section firewall-inventory">
    <div class="panel-heading" style="padding:0 0 12px">
      <h3>Reguły Windows Firewall — Inbound</h3>
      <p>${escapeHtml(inventory.ruleCount)} włączonych reguł · ostatnia ewidencja:
        ${escapeHtml(formatDate(inventory.collectedAtUtc))}</p>
    </div>
    ${rules.length === 0
      ? `<div class="empty-state">Brak włączonych reguł inbound.</div>`
      : `<ol class="firewall-rule-preview">
          ${preview.map((rule, index) => renderFirewallRule(rule, index, computerName)).join("")}
        </ol>
        ${rules.length > 5 ? `<details class="raw-details"
          data-firewall-full-list-endpoint="${escapeHtml(computerName)}">
          <summary>Pokaż pełną listę (${escapeHtml(rules.length)})</summary>
          <ol class="firewall-rule-list" data-firewall-lazy-list></ol>
        </details>` : ""}`}
    <div class="firewall-baseline-actions">
      ${baseline
        ? `<span class="subtle">Baseline rev. ${escapeHtml(baseline.revision)}:
            ${escapeHtml(baseline.status === "Approved"
              ? `zatwierdzony${baseline.approvedBy ? ` przez ${baseline.approvedBy}` : ""}`
              : "oczekuje na zatwierdzenie")}</span>`
        : `<span class="subtle">Baseline nie został jeszcze utworzony.</span>`}
      ${baselineAction}
    </div>
  </section>`;
}

async function captureFirewallBaseline(button) {
  const endpoint = button.dataset.firewallEndpoint;
  if (!hasAdminAccess() || !endpoint || !window.confirm(`Przygotować baseline Firewall dla ${endpoint}?`)) return;
  button.disabled = true;
  try {
    await api(`/api/v1/dashboard/endpoints/${encodeURIComponent(endpoint)}/firewall-baseline`, {
      method: "POST"
    });
    await showNode(endpoint);
  } catch (error) {
    button.disabled = false;
    showError(error);
  }
}

async function approveFirewallBaseline(button) {
  const endpoint = button.dataset.firewallEndpoint;
  const baselineId = button.dataset.firewallBaseline;
  if (!hasAdminAccess() || !endpoint || !baselineId ||
      !window.confirm(`Zatwierdzić baseline Firewall dla ${endpoint}?`)) return;
  button.disabled = true;
  try {
    await api(`/api/v1/dashboard/endpoints/${encodeURIComponent(endpoint)}/firewall-baseline/${baselineId}/approve`, {
      method: "POST"
    });
    await showNode(endpoint);
  } catch (error) {
    button.disabled = false;
    showError(error);
  }
}

function renderFirewallDrift(drift) {
  if (!drift || drift.state === "NoBaseline") {
    return `<section class="history-section">
      <h3>Drift reguł Firewall</h3>
      <div class="empty-state">Brak zatwierdzonego baseline do porównania.</div>
    </section>`;
  }
  if (drift.state === "Unreported") {
    return `<section class="history-section">
      <h3>Drift reguł Firewall</h3>
      <div class="empty-state">Brak aktualnej ewidencji reguł.</div>
    </section>`;
  }

  const items = drift.items ?? [];
  const status = drift.state === "InSync" ? "healthy" : "failed";
  const changeLabel = {
    Added: "Nowa",
    Removed: "Usunięta",
    Changed: "Zmieniona"
  };
  return `<section class="history-section">
    <div class="panel-heading" style="padding:0 0 12px">
      <h3>Drift reguł Firewall</h3>
      <p>${statusBadge(status)} · baseline rev. ${escapeHtml(drift.baselineRevision)} ·
        +${escapeHtml(drift.addedCount)} / -${escapeHtml(drift.removedCount)} /
        ≠${escapeHtml(drift.changedCount)}</p>
    </div>
    ${items.length === 0
      ? `<div class="empty-state">Reguły są zgodne z baseline.</div>`
      : `<div class="firewall-drift-list">
          ${items.map(item => {
            const rule = item.current ?? item.baseline;
            return `<div class="firewall-drift-item">
              <strong>${escapeHtml(changeLabel[item.changeType] ?? item.changeType)}</strong>
              <span>${escapeHtml(rule?.displayName || rule?.name || item.ruleKey)}</span>
              <small>Źródło: ${escapeHtml(rule?.policyStoreSource || "—")}</small>
            </div>`;
          }).join("")}
        </div>`}
  </section>`;
}

function renderAttributeDrift(drift) {
  if (!drift) return "";
  if (!drift.policyName) {
    return `<section class="history-section">
      <h3>Atrybuty bazowe</h3>
      <div class="empty-state">${escapeHtml(drift.message)}</div>
    </section>`;
  }

  const states = {
    InSync: ["healthy", "In sync"],
    Drift: ["failed", "Drift"],
    Missing: ["failed", "Missing"]
  };
  const driftCount = drift.attributes.filter(item => item.state !== "InSync").length;
  const groups = [
    { title: "System i sieć", attributes: [] },
    { title: "Agenty i usługi", attributes: [] },
    { title: "Aplikacje", attributes: [] }
  ];
  for (const item of drift.attributes) {
    const category = Object.hasOwn(applicationAttributeLabels, item.attributeName)
      ? 2
      : /(?:\.agent\.version|\.(?:Status|StartupType))$/i.test(item.attributeName) ? 1 : 0;
    groups[category].attributes.push(item);
  }
  return `<section class="history-section">
    <div class="panel-heading" style="padding:0 0 12px">
      <h3>Atrybuty bazowe</h3>
      <p>Polityka: ${escapeHtml(drift.policyName)} · Tryb: ${escapeHtml(drift.enforcementMode)} ·
        ${driftCount === 0 ? "Stan zgodny" : `${driftCount} różnic do zatwierdzenia`}</p>
    </div>
    ${groups.filter(group => group.attributes.length > 0).map(group => `
    <section class="attribute-group" aria-label="${escapeHtml(group.title)}">
      <h4>${escapeHtml(group.title)}</h4>
      <div class="attribute-list">
      ${group.attributes.map(item => {
        const [className] = states[item.state] ?? ["unreported"];
        const remediable = item.canRemediate === true;
        const activeRemediation = item.activeRemediation;
        const remediationLocked = remediable && activeRemediation &&
          ["Pending", "Claimed", "Succeeded"].includes(activeRemediation.status);
        const remediationPending = remediable && activeRemediation &&
          ["Pending", "Claimed"].includes(activeRemediation.status);
        const remediationLabel = remediationPending
          ? activeRemediation.status === "Claimed"
            ? `Remediation in progress · estimated completion ${formatDate(activeRemediation.estimatedExecutionAtUtc)}`
            : `Approved · estimated execution ${formatDate(activeRemediation.estimatedExecutionAtUtc)}`
          : activeRemediation?.status === "Succeeded"
            ? "Remediacja wykonana"
          : "Approve remediation to baseline";
        const advisoryAvailable = hasAdminAccess() &&
          state.advisoryStatus?.enabled &&
          state.advisoryStatus?.ready &&
          ["Drift", "Missing"].includes(item.state);
        return `<article class="attribute-card ${className}">
          <header>
            <strong>${escapeHtml(item.attributeName)}</strong>
            ${statusBadge(className)}
          </header>
          <details class="raw-details attribute-details">
            <summary>Pokaż szczegóły atrybutu</summary>
            <div class="attribute-values">
              <div><span>Zaobserwowano</span><div class="attribute-fact-value">${renderFactValue(item.observedValue, item.observedValueType)}</div></div>
              <div><span>Bazowy atrybut</span><div class="attribute-fact-value">${renderFactValue(item.expectedValue, item.expectedValueType)}</div></div>
            </div>
            ${item.proposedAction ? `<small>${escapeHtml(item.proposedAction)}</small>` : ""}
            ${advisoryAvailable ? `<button class="button secondary advisory-button"
              data-advisory-attribute="${escapeHtml(item.attributeName)}"
              data-advisory-endpoint="${escapeHtml(drift.computerName)}">
              Analyze with AI
            </button>` : ""}
            ${remediable && hasAdminAccess() ? `<button class="button remediation-button"${remediationLocked ? " disabled" : ""}
              data-remediation-attribute="${escapeHtml(item.attributeName)}"
              data-remediation-endpoint="${escapeHtml(drift.computerName)}">
              ${escapeHtml(remediationLabel)}
            </button>` : ""}
          </details>
        </article>`;
      }).join("")}
      </div>
    </section>`).join("")}
  </section>`;
}

async function approveRemediation(button) {
  const endpoint = button.dataset.remediationEndpoint;
  const attributeName = button.dataset.remediationAttribute;
  if (!hasAdminAccess() || !endpoint || !attributeName) return;
  if (!window.confirm(`Approve one-time remediation for ${attributeName} on ${endpoint}?`)) {
    return;
  }

  button.disabled = true;
  button.textContent = "Approving...";
  try {
    await api(`/api/v1/dashboard/endpoints/${encodeURIComponent(endpoint)}/remediation-approvals`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ attributeName })
    });
    await refreshDrifts();
  } catch (error) {
    button.disabled = false;
    button.textContent = "Approve remediation to baseline";
    showError(error);
  }
}

function renderOperationalFacts(facts, drift) {
  if (!facts?.length) return "";
  const operational = facts.filter(fact =>
    !Object.hasOwn(applicationAttributeLabels, fact.attributeName));
  const applications = facts.filter(fact =>
    Object.hasOwn(applicationAttributeLabels, fact.attributeName) &&
    !drift?.attributes?.some(item => item.attributeName === fact.attributeName));
  return `${operational.length > 0 ? `<section class="history-section">
    <h3>Stany obserwowane</h3>
    <p class="operational-note">Informacyjne wartości z ostatniego raportu; nie są porównywane z baseline.</p>
    <div class="fact-list operational-facts">
      ${operational.map(fact => renderFactRows(
        parseFactValue(fact.value),
        fact.attributeName)).join("")}
    </div>
  </section>` : ""}
  ${applications.length > 0 ? `<section class="history-section application-facts" aria-label="Aplikacje">
    <h3>Aplikacje</h3>
    <p class="operational-note">Wersje aplikacji zainstalowanych dla komputera z ostatniego raportu; bez automatycznego baseline.</p>
    <div class="attribute-list">
      ${applications.map(fact => `<article class="attribute-card application-version">
        <header>
          <strong>${escapeHtml(applicationAttributeLabels[fact.attributeName])}</strong>
          <span class="attribute-kind">Aplikacja</span>
        </header>
        <div class="application-version-value">
          <span>Wersja</span>
          <div class="attribute-fact-value">${renderFactValue(fact.value, fact.valueType)}</div>
        </div>
        <details class="raw-details">
          <summary>Pokaż nazwę atrybutu</summary>
          <code>${escapeHtml(fact.attributeName)}</code>
        </details>
      </article>`).join("")}
    </div>
  </section>` : ""}`;
}

function renderHistory(history) {
  return `<section class="history-section">
    <h3>Historia raportów</h3>
    <div class="table-wrap">
      <table>
        <thead><tr><th>Pomiar</th><th>Odebrano</th><th>Wynik</th><th></th></tr></thead>
        <tbody>${history.map(item => `
          <tr>
            <td>${escapeHtml(formatDate(item.collectedAtUtc))}</td>
            <td>${escapeHtml(formatDate(item.receivedAtUtc))}</td>
            <td>${item.failedCheckCount > 0
              ? `<span class="failed-count">${item.failedCheckCount} failed</span>`
              : `<span class="pass-count">Pass</span>`}</td>
            <td><button class="report-link" data-report="${escapeHtml(item.id)}">Pokaż raport</button></td>
          </tr>`).join("")}</tbody>
      </table>
    </div>
    <div id="selected-report"></div>
  </section>`;
}

async function showNode(computerName) {
  clearError();
  elements.dialogTitle.textContent = computerName;
  elements.dialogContent.innerHTML = `<div class="empty-state">Ładowanie szczegółów...</div>`;
  elements.dialog.showModal();
  try {
    const [data, firewallInventory, firewallDrift] = await Promise.all([
      api(`/api/v1/dashboard/endpoints/${encodeURIComponent(computerName)}?historyLimit=20`),
      api(`/api/v1/dashboard/endpoints/${encodeURIComponent(computerName)}/firewall-inventory`),
      api(`/api/v1/dashboard/endpoints/${encodeURIComponent(computerName)}/firewall-drift`)
    ]);
    elements.dialogContent.innerHTML = `
      <div class="detail-meta">
        <div class="meta-card"><span>Status</span><strong>${statusBadge(data.status)}</strong></div>
        <div class="meta-card"><span>System</span><strong>${escapeHtml(data.operatingSystem ?? "—")}</strong></div>
        <div class="meta-card"><span>Agent</span><strong>${escapeHtml(data.agentVersion ?? "—")}</strong></div>
        <div class="meta-card"><span>Last seen</span><strong>${escapeHtml(formatDate(data.lastSeenUtc))}</strong></div>
      </div>
      <h3>Najnowsze kontrole</h3>
      <section class="firewall-overview">
        ${renderFirewallInventory(firewallInventory, computerName)}
        ${renderFirewallDrift(firewallDrift)}
      </section>
      ${renderChecks((data.latest?.results ?? []).filter(result => result.name !== "FirewallRules"))}
      ${renderOperationalFacts(data.operationalFacts, data.attributeDrift)}
      ${renderAttributeDrift(data.attributeDrift)}
      ${renderHistory(data.history)}`;
  } catch (error) {
    elements.dialogContent.innerHTML = `<div class="alert">${escapeHtml(error.message)}</div>`;
  }
}

async function showReport(id) {
  const container = document.querySelector("#selected-report");
  if (!container) return;
  container.innerHTML = `<div class="empty-state">Ładowanie raportu...</div>`;
  try {
    const report = await api(`/api/v1/dashboard/observations/${encodeURIComponent(id)}`);
    container.innerHTML = `
      <h3>Raport ${escapeHtml(report.id)}</h3>
      <p class="subtle">Pomiar: ${escapeHtml(formatDate(report.collectedAtUtc))}, odebrano: ${escapeHtml(formatDate(report.receivedAtUtc))}</p>
      ${renderChecks(report.results)}`;
  } catch (error) {
    container.innerHTML = `<div class="alert">${escapeHtml(error.message)}</div>`;
  }
}

async function refresh() {
  clearError();
  state.refreshRemaining = 30;
  try {
    await refreshAccess();
    const overview = await api("/api/v1/dashboard/overview");
    renderOverview(overview);
  } catch (error) {
    showError(error);
  }
  await checkHealth();
}

function activateSettingsSection(tab) {
  elements.settingsTabs.forEach(item => {
    const selected = item === tab;
    item.setAttribute("aria-selected", String(selected));
    item.tabIndex = selected ? 0 : -1;
  });
  elements.settingsPanels.forEach(panel => {
    panel.classList.toggle("hidden", panel.id !== tab.dataset.settingsTarget);
  });
}

function updateAccessControls() {
  const busy = state.accessLoading || state.accessSaving;
  elements.accessControls.disabled = busy;
  elements.settingsClose.disabled = state.accessSaving;
  elements.accessSection.setAttribute("aria-busy", String(busy));
}

function accessRoleDrafts() {
  const roles = new Map(state.accessUsers.map(user => [user.id, user.role]));
  const drafts = new Map();
  elements.accessTable.querySelectorAll("[data-access-id]").forEach(select => {
    const id = select.dataset.accessId;
    if (roles.has(id) && select.value !== roles.get(id)) drafts.set(id, select.value);
  });
  return drafts;
}

function hasUnsavedAccessChanges() {
  return elements.accessUserName.value.trim() !== "" ||
    elements.accessRole.value !== "User" || accessRoleDrafts().size > 0;
}

function closeSettings(force = false) {
  if (!force) {
    if (state.accessSaving) {
      showAccessError(new Error("Poczekaj na zakończenie zapisywania zmian."));
      return;
    }
    if (hasUnsavedAccessChanges() &&
        !window.confirm("Odrzucić niezapisane zmiany w ustawieniach?")) return;
  }
  state.accessRequestId += 1;
  state.accessLoading = false;
  state.accessUsers = [];
  elements.accessForm.reset();
  elements.accessTable.innerHTML = "";
  elements.accessEmpty.classList.add("hidden");
  elements.accessError.classList.add("hidden");
  elements.accessError.textContent = "";
  elements.accessStatus.textContent = "";
  updateAccessControls();
  if (elements.settingsDialog.open) elements.settingsDialog.close();
}

async function showSettings() {
  if (!canManageAccess() || elements.settingsDialog.open) return;
  activateSettingsSection(elements.settingsTabs[0]);
  elements.settingsDialog.showModal();
  elements.settingsTabs[0].focus();
  await refreshAccessUsers();
}

function showAccessError(error) {
  if (!canManageAccess()) {
    showError(error);
    return;
  }
  elements.accessError.textContent = error.message ?? String(error);
  elements.accessError.classList.remove("hidden");
}

async function handleAccessError(error) {
  if (error.status === 401 || error.status === 403) {
    try {
      await refreshAccess();
    } catch (accessError) {
      showError(accessError);
      return;
    }
  }
  showAccessError(error);
}

function renderAccessUsers(drafts = new Map()) {
  elements.accessTable.innerHTML = state.accessUsers.map(item => {
    const role = drafts.get(item.id) ?? item.role;
    return `<tr>
    <td>${escapeHtml(item.userName)}</td>
    <td><select class="access-role-select" data-access-id="${escapeHtml(item.id)}"
      aria-label="Rola użytkownika ${escapeHtml(item.userName)}">
      <option value="User"${role === "User" ? " selected" : ""}>User</option>
      <option value="Admin"${role === "Admin" ? " selected" : ""}>Admin</option>
    </select></td>
    <td>${escapeHtml(formatDate(item.updatedAtUtc))}</td>
    <td>${escapeHtml(item.updatedBy)}</td>
    <td><div class="access-row-actions">
      <button class="button secondary" type="button" data-access-save="${escapeHtml(item.id)}">Zapisz rolę</button>
      <button class="button secondary" type="button" data-access-remove="${escapeHtml(item.id)}">Odbierz dostęp</button>
    </div></td>
  </tr>`;
  }).join("");
  elements.accessEmpty.classList.toggle("hidden", state.accessUsers.length !== 0);
}

async function refreshAccessUsers() {
  if (!canManageAccess() || !elements.settingsDialog.open) return false;
  const requestId = ++state.accessRequestId;
  const drafts = accessRoleDrafts();
  state.accessLoading = true;
  updateAccessControls();
  elements.accessError.classList.add("hidden");
  elements.accessStatus.textContent = "Ładowanie listy użytkowników...";
  try {
    const users = await api("/api/v1/dashboard/access/users");
    if (requestId !== state.accessRequestId || !canManageAccess() ||
        !elements.settingsDialog.open) return false;
    state.accessUsers = users;
    renderAccessUsers(drafts);
    elements.accessStatus.textContent = `Przypisane konta: ${users.length}`;
    if (Array.from(drafts.keys()).some(id => !users.some(user => user.id === id))) {
      showAccessError(new Error("Lista zmieniła się. Niezapisane zmiany usuniętych wpisów nie mogły zostać zachowane."));
    }
    return true;
  } catch (error) {
    if (requestId === state.accessRequestId) {
      elements.accessStatus.textContent = "";
      await handleAccessError(error);
    }
    return false;
  } finally {
    if (requestId === state.accessRequestId) {
      state.accessLoading = false;
      updateAccessControls();
    }
  }
}

async function afterAccessChange() {
  await refreshAccess();
  if (canManageAccess()) {
    return refreshAccessUsers();
  } else {
    showDashboardSection("overview-section");
    await refresh();
    return false;
  }
}

async function addAccess(event) {
  event.preventDefault();
  if (!canManageAccess() || state.accessLoading || state.accessSaving) return;
  const userName = elements.accessUserName.value.trim();
  const role = elements.accessRole.value;
  if (!userName) {
    showAccessError(new Error("Podaj użytkownika domenowego w formacie DOMENA\\login."));
    return;
  }
  if (role === "Admin" &&
      !window.confirm(`Nadać ${userName} pełne uprawnienia administratora dashboardu?`)) return;

  state.accessSaving = true;
  updateAccessControls();
  elements.accessError.classList.add("hidden");
  elements.accessStatus.textContent = "Zapisywanie zmian...";
  try {
    await api("/api/v1/dashboard/access/users", {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ userName, role })
    });
    elements.accessForm.reset();
    if (await afterAccessChange()) elements.accessStatus.textContent = "Dostęp został dodany.";
  } catch (error) {
    elements.accessStatus.textContent = "";
    await handleAccessError(error);
  } finally {
    state.accessSaving = false;
    updateAccessControls();
  }
}

async function changeAccess(button, remove) {
  if (!canManageAccess() || state.accessLoading || state.accessSaving) return;
  const id = remove ? button.dataset.accessRemove : button.dataset.accessSave;
  const user = state.accessUsers.find(item => item.id === id);
  if (!user) {
    showAccessError(new Error("Wybrany wpis nie jest już dostępny. Odśwież listę."));
    return;
  }
  const role = button.closest("tr").querySelector("select").value;
  if (!remove && role === user.role) return;
  const message = remove
    ? `Odebrać dostęp do dashboardu użytkownikowi ${user.userName}?`
    : `Zmienić rolę ${user.userName} z ${user.role} na ${role}?`;
  if (!window.confirm(message)) return;

  state.accessSaving = true;
  updateAccessControls();
  elements.accessError.classList.add("hidden");
  elements.accessStatus.textContent = "Zapisywanie zmian...";
  try {
    await api(`/api/v1/dashboard/access/users/${encodeURIComponent(id)}`, remove
      ? { method: "DELETE" }
      : {
          method: "PUT",
          headers: { "Content-Type": "application/json" },
          body: JSON.stringify({ role })
        });
    if (await afterAccessChange()) elements.accessStatus.textContent = "Zmiany zostały zapisane.";
  } catch (error) {
    elements.accessStatus.textContent = "";
    await handleAccessError(error);
  } finally {
    state.accessSaving = false;
    updateAccessControls();
  }
}

document.addEventListener("click", event => {
  const saveAccessButton = event.target.closest("[data-access-save]");
  if (saveAccessButton) {
    changeAccess(saveAccessButton, false);
    return;
  }

  const removeAccessButton = event.target.closest("[data-access-remove]");
  if (removeAccessButton) {
    changeAccess(removeAccessButton, true);
    return;
  }

  const firewallCaptureButton = event.target.closest("[data-firewall-capture]");
  if (firewallCaptureButton) {
    event.preventDefault();
    event.stopPropagation();
    captureFirewallBaseline(firewallCaptureButton);
    return;
  }

  const firewallApproveButton = event.target.closest("[data-firewall-baseline]");
  if (firewallApproveButton) {
    event.preventDefault();
    event.stopPropagation();
    approveFirewallBaseline(firewallApproveButton);
    return;
  }

  const remediationButton = event.target.closest("[data-remediation-attribute]");
  if (remediationButton) {
    event.preventDefault();
    event.stopPropagation();
    approveRemediation(remediationButton);
    return;
  }

  const nodeButton = event.target.closest("[data-node]");
  if (nodeButton) showNode(nodeButton.dataset.node);

  const reportButton = event.target.closest("[data-report]");
  if (reportButton) showReport(reportButton.dataset.report);

  const advisoryButton = event.target.closest("[data-advisory-attribute]");
  if (advisoryButton) showAdvisory(advisoryButton);
});

document.addEventListener("toggle", event => {
  const details = event.target;
  if (!(details instanceof HTMLDetailsElement) || !details.open) return;

  const endpoint = details.dataset.firewallEndpoint;
  const ruleIndex = Number(details.dataset.firewallRuleIndex);
  if (endpoint && Number.isInteger(ruleIndex) && ruleIndex >= 0) {
    const rule = state.firewallInventories.get(endpoint)?.[ruleIndex];
    const facts = details.querySelector(".firewall-rule-facts");
    if (rule && facts && facts.dataset.rendered !== "true") {
      facts.innerHTML = renderFactRows(rule);
      facts.dataset.rendered = "true";
    }
  }

  const fullListEndpoint = details.dataset.firewallFullListEndpoint;
  const list = details.querySelector("[data-firewall-lazy-list]");
  if (fullListEndpoint && list && list.dataset.rendered !== "true") {
    const rules = state.firewallInventories.get(fullListEndpoint) ?? [];
    list.innerHTML = rules
      .map((rule, index) => renderFirewallRule(rule, index, fullListEndpoint))
      .join("");
    list.dataset.rendered = "true";
  }
}, true);

document.querySelectorAll(".nav-link").forEach(button => {
  button.addEventListener("click", () => {
    if (button.dataset.home === "true") {
      showDashboardSection("home");
      return;
    }
    showDashboardSection(button.dataset.target);
    if (button.dataset.target === "drifts-section") {
      refreshDrifts();
      refreshAdvisoryStatus();
    }
  });
});

document.querySelectorAll(".status-card").forEach(card => {
  card.addEventListener("click", () => {
    state.status = card.dataset.status;
    elements.statusFilter.value = state.status;
    renderNodes();
    document.querySelector("#overview-nodes-panel").scrollIntoView({ behavior: "smooth" });
  });
});

elements.statusFilter.addEventListener("change", event => {
  state.status = event.target.value;
  renderNodes();
});

elements.search.addEventListener("input", event => {
  state.search = event.target.value;
  renderNodes();
});

elements.attributeSearch.addEventListener("input", event => {
  state.attributeSearch = event.target.value;
  renderSearch();
});

elements.searchExport.addEventListener("click", exportSearchResults);
elements.driftsRefresh.addEventListener("click", refreshDrifts);
elements.driftsFilter.addEventListener("input", event => {
  state.driftsFilter = event.target.value;
  renderDrifts();
});
elements.driftsExport.addEventListener("click", exportDrifts);
elements.accessForm.addEventListener("submit", addAccess);
elements.accessRefresh.addEventListener("click", refreshAccessUsers);
elements.settingsButton.addEventListener("click", showSettings);
elements.settingsClose.addEventListener("click", () => closeSettings());
elements.settingsDialog.addEventListener("cancel", event => {
  event.preventDefault();
  closeSettings();
});
elements.settingsDialog.addEventListener("click", event => {
  if (event.target === elements.settingsDialog) closeSettings();
});
elements.settingsDialog.addEventListener("close", () => {
  if (!elements.settingsDialog.open) {
    const target = canManageAccess() ? elements.settingsButton : document.querySelector("#refresh-button");
    target.focus();
  }
});
elements.settingsTabs.forEach(tab => {
  tab.addEventListener("click", () => activateSettingsSection(tab));
  tab.addEventListener("keydown", event => {
    const index = elements.settingsTabs.indexOf(tab);
    let next;
    if (["ArrowDown", "ArrowRight"].includes(event.key)) next = (index + 1) % elements.settingsTabs.length;
    else if (["ArrowUp", "ArrowLeft"].includes(event.key)) next = (index - 1 + elements.settingsTabs.length) % elements.settingsTabs.length;
    else if (event.key === "Home") next = 0;
    else if (event.key === "End") next = elements.settingsTabs.length - 1;
    else return;
    event.preventDefault();
    activateSettingsSection(elements.settingsTabs[next]);
    elements.settingsTabs[next].focus();
  });
});
const settingsNarrowScreen = window.matchMedia("(max-width: 760px)");
function updateSettingsOrientation() {
  elements.settingsNavigation.setAttribute("aria-orientation", settingsNarrowScreen.matches ? "horizontal" : "vertical");
}
settingsNarrowScreen.addEventListener("change", updateSettingsOrientation);
updateSettingsOrientation();

document.querySelector("#refresh-button").addEventListener("click", refresh);
document.querySelector("#dialog-close").addEventListener("click", () => elements.dialog.close());
document.querySelector("#advisory-dialog-close").addEventListener(
  "click",
  () => elements.advisoryDialog.close());
elements.dialog.addEventListener("click", event => {
  if (event.target === elements.dialog) elements.dialog.close();
});
elements.advisoryDialog.addEventListener("click", event => {
  if (event.target === elements.advisoryDialog) elements.advisoryDialog.close();
});

setInterval(() => {
  state.refreshRemaining -= 1;
  if (state.refreshRemaining <= 0) {
    refresh();
    refreshAdvisoryStatus();
  }
  elements.countdown.textContent = Math.max(state.refreshRemaining, 0);
}, 1000);

refresh();
