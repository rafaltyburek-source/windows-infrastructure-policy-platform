"use strict";

const assert = require("node:assert/strict");
const fs = require("node:fs");
const path = require("node:path");
const test = require("node:test");
const vm = require("node:vm");

function dashboard() {
  const elements = new Map();
  function element(selector) {
    if (!elements.has(selector)) {
      const classes = new Set();
      elements.set(selector, {
        id: selector.startsWith("#") ? selector.slice(1) : selector,
        dataset: {},
        innerHTML: "",
        textContent: "",
        value: "",
        classList: {
          add: name => classes.add(name),
          remove: name => classes.delete(name),
          contains: name => classes.has(name),
          toggle: (name, force) => {
            const enabled = force === undefined ? !classes.has(name) : Boolean(force);
            if (enabled) classes.add(name);
            else classes.delete(name);
            return enabled;
          }
        },
        setAttribute() {},
        addEventListener() {},
        scrollIntoView() {}
      });
    }
    return elements.get(selector);
  }

  const document = {
    querySelector: element,
    querySelectorAll: () => [],
    addEventListener() {}
  };
  const context = {
    document,
    window: {
      scrollTo() {},
      confirm: () => true,
      matchMedia: () => ({ matches: false, addEventListener() {} })
    },
    fetch: () => new Promise(() => {}),
    setInterval() {}
  };
  const source = fs.readFileSync(
    path.join(__dirname, "../src/CentralPolicy.Api/wwwroot/dashboard/app.js"),
    "utf8");
  vm.runInNewContext(`${source}
    globalThis.dashboardApi = {
      state, renderDrifts, renderFirewallInventory, renderAttributeDrift, renderOperationalFacts
    };`, context);
  return { ...context.dashboardApi, element };
}

function sampleDrift() {
  return {
    computerName: "HOST",
    policyName: "test",
    enforcementMode: "Advisory",
    attributes: [{
      attributeName: "WinLogBeat.Status",
      state: "Drift",
      canRemediate: true,
      observedValue: "\"Stopped\"",
      observedValueType: "string",
      expectedValue: "\"Running\"",
      expectedValueType: "string"
    }]
  };
}

test("viewer sees drift and firewall details without administrative controls", () => {
  const ui = dashboard();
  ui.state.access = { role: "User", canManageAccess: false };
  ui.state.advisoryStatus = { enabled: true, ready: true };
  ui.state.drifts = [{
    computerName: "HOST",
    attributeName: "WinLogBeat.Status",
    observedValue: "\"Stopped\"",
    expectedValue: "\"Running\""
  }];
  ui.renderDrifts();
  const overview = ui.element("#drifts-table").innerHTML;
  assert.match(overview, /Tylko podgląd/);
  assert.doesNotMatch(overview, /data-remediation-attribute|data-advisory-attribute/);
  const attributes = ui.renderAttributeDrift(sampleDrift());
  assert.doesNotMatch(attributes, /data-remediation-attribute|data-advisory-attribute/);
  const firewall = ui.renderFirewallInventory(
    { rules: [], ruleCount: 0, collectedAtUtc: "2026-10-27T12:00:00Z" }, "HOST");
  assert.doesNotMatch(firewall, /data-firewall-capture|data-firewall-baseline/);
});

test("administrator retains remediation, advisory and firewall controls", () => {
  const ui = dashboard();
  ui.state.access = { role: "Admin", canManageAccess: true };
  ui.state.advisoryStatus = { enabled: true, ready: true };
  ui.state.drifts = [{
    computerName: "HOST",
    attributeName: "WinLogBeat.Status",
    observedValue: "\"Stopped\"",
    expectedValue: "\"Running\""
  }];
  ui.renderDrifts();
  assert.match(ui.element("#drifts-table").innerHTML, /data-remediation-attribute/);
  assert.match(ui.element("#drifts-table").innerHTML, /data-advisory-attribute/);
  assert.match(ui.renderAttributeDrift(sampleDrift()), /data-remediation-attribute/);
  assert.match(ui.renderFirewallInventory(
    { rules: [], ruleCount: 0, collectedAtUtc: "2026-10-27T12:00:00Z" }, "HOST"),
  /data-firewall-capture/);
});

test("baseline attributes distinguish agents and services from application and system attributes", () => {
  const ui = dashboard();
  const drift = sampleDrift();
  drift.attributes.push(
    { attributeName: "software.zabbix.agent.version", state: "InSync" },
    { attributeName: "software.qualys.agent.version", state: "InSync" },
    { attributeName: "software.google.chrome.version", state: "InSync" },
    { attributeName: "network.dns.servers", state: "InSync" });
  const html = ui.renderAttributeDrift(drift);
  const agents = html.match(/<section class="attribute-group" aria-label="Agenty i usługi">([\s\S]*?)<\/section>/)[1];
  assert.match(agents, /WinLogBeat.Status|software.zabbix.agent.version|software.qualys.agent.version/);
  assert.doesNotMatch(agents, /software.google.chrome.version|network.dns.servers/);
  const applications = html.match(/<section class="attribute-group" aria-label="Aplikacje">([\s\S]*?)<\/section>/)[1];
  assert.match(applications, /software.google.chrome.version/);
  assert.doesNotMatch(applications, /WinLogBeat|zabbix|qualys|network/);
});

test("installed application facts are visible without a baseline and remain information only", () => {
  const ui = dashboard();
  const html = ui.renderOperationalFacts([
    { attributeName: "software.google.chrome.version", value: "\"131.0.1.2\"", valueType: "string" },
    { attributeName: "software.notepadplusplus.version", value: "\"8.8.8\"", valueType: "string" },
    { attributeName: "PendingReboot", value: "false", valueType: "boolean" }
  ]);
  assert.match(html, /aria-label="Aplikacje"/);
  assert.match(html, /Google Chrome[\s\S]*131.0.1.2/);
  assert.match(html, /Notepad\+\+[\s\S]*8.8.8/);
  assert.match(html, /Stany obserwowane[\s\S]*PendingReboot/);
  assert.doesNotMatch(html, /data-remediation|data-advisory|status-badge/);
});

test("application facts do not invent absent applications or duplicate baseline cards", () => {
  const ui = dashboard();
  const chrome = { attributeName: "software.google.chrome.version", value: "\"131.0.1.2\"", valueType: "string" };
  assert.doesNotMatch(ui.renderOperationalFacts([chrome]), /Notepad\+\+|software.notepadplusplus/);
  assert.doesNotMatch(ui.renderOperationalFacts([
    { attributeName: "PendingReboot", value: "false", valueType: "boolean" }
  ]), /aria-label="Aplikacje"/);
  assert.doesNotMatch(ui.renderOperationalFacts([chrome], {
    attributes: [{ attributeName: chrome.attributeName }]
  }), /Google Chrome|131.0.1.2/);
});
