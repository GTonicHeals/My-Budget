import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { BudgetOwner, SettingsState } from "../../api/types";
import { JOINT_OWNER, OTHER_OWNER, SELF_OWNER, settingsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { SettingsPage } from "./SettingsPage";

interface Rec {
  method: string;
  path: string;
  body: unknown;
}

function setup(state: SettingsState = settingsFixture(), opts: { failPost?: string; firstStatus?: number; postDelayMs?: number } = {}) {
  const calls: Rec[] = [];
  let current = state;
  let gets = 0;
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/settings", () => {
      gets++;
      if (opts.firstStatus && gets === 1) return HttpResponse.json({ title: "Boom" }, { status: opts.firstStatus });
      return HttpResponse.json(current);
    }),
    http.post("/api/settings/:action", async ({ params, request }) => {
      const action = String(params.action);
      const body = (await request.clone().json()) as Record<string, unknown>;
      if (opts.postDelayMs) await new Promise((r) => setTimeout(r, opts.postDelayMs));
      if (opts.failPost === action) return HttpResponse.json({ detail: "Couldn't change the lock." }, { status: 400 });
      if (action === "budget-autolock") {
        current = { ...current, autoLockNextMonth: body.enabled === true };
        return HttpResponse.json({ year: 2026, month: 12, monthLabel: "December 2026", locked: false, autoLockEnabled: body.enabled });
      }
      return new HttpResponse(null, { status: 204 });
    }),
  );
  server.events.on("request:start", async ({ request }) => {
    let body: unknown = null;
    try {
      body = await request.clone().json();
    } catch {
      body = null;
    }
    calls.push({ method: request.method, path: new URL(request.url).pathname, body });
  });
  return { calls };
}

const renderPage = () => renderWithProviders(<SettingsPage />, { route: "/money/settings" });
const posts = (calls: Rec[], path: string) => calls.filter((c) => c.method === "POST" && c.path === path);
const options = (select: HTMLElement) => within(select).getAllByRole("option").map((o) => o.textContent);
const shared = (owners: BudgetOwner[], jointBudgets: BudgetOwner[] | null = null) => settingsFixture({ owners, jointBudgets });

describe("SettingsPage", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(2026, 10, 21));
  });
  afterEach(() => {
    server.events.removeAllListeners();
    vi.useRealTimers();
  });

  test("renders every panel; no default-view panel for a solo user", async () => {
    setup();
    renderPage();
    expect(await screen.findByRole("heading", { level: 1, name: "Settings" })).toBeInTheDocument();
    for (const name of ["Appearance", "Budgeting", "Account", "About"]) {
      expect(await screen.findByRole("heading", { level: 2, name })).toBeInTheDocument();
    }
    expect(screen.queryByText("Default budget view")).not.toBeInTheDocument();
    expect(screen.getByText("Alex")).toBeInTheDocument();
    expect(screen.getByText("alex@example.test")).toBeInTheDocument();
    expect(screen.getByText("A")).toBeInTheDocument();
    expect(screen.getByText("Version test")).toBeInTheDocument();
  });

  test("no taglines, hints or explanatory copy", async () => {
    setup(shared([SELF_OWNER, OTHER_OWNER, JOINT_OWNER], [JOINT_OWNER]));
    renderPage();
    await screen.findByText("Version test");
    const text = document.body.textContent ?? "";
    for (const gone of [
      "Clean & professional", "Refined after dark", "Bright morning sky", "Calm starry night", "Opens the classic app",
      "Change your password", "Display name", "Release & change history", "Simple monthly budgeting",
      "Lock next month's budget automatically", "Choose whose budget", "Theme", "Next month", "Shared budgets",
      "Identity & sign-in", "synced across your devices",
    ]) {
      expect(text).not.toContain(gone);
    }
    expect(text).not.toContain("—");
  });

  test("appearance is a Light | Dark segmented control and a classic-app row", async () => {
    setup();
    renderPage();
    const group = await screen.findByRole("group", { name: "Appearance" });
    expect(within(group).getAllByRole("button").map((b) => b.textContent)).toEqual(["Light", "Dark"]);
    expect(screen.getByRole("button", { name: /Switch to classic app/ })).toBeInTheDocument();
  });

  test("autolock toggles and toasts", async () => {
    const { calls } = setup();
    renderPage();
    const sw = await screen.findByRole("switch", { name: "Auto-lock next month" });
    expect(sw).not.toBeChecked();
    await userEvent.click(sw);
    expect(await screen.findByText("Next month will lock automatically.")).toBeInTheDocument();
    expect(posts(calls, "/api/settings/budget-autolock")[0].body).toEqual({ enabled: true });
    await waitFor(() => expect(screen.getByRole("switch", { name: "Auto-lock next month" })).toBeChecked());
  });

  test("autolock failure reverts", async () => {
    setup(settingsFixture(), { failPost: "budget-autolock", postDelayMs: 100 });
    renderPage();
    const sw = await screen.findByRole("switch", { name: "Auto-lock next month" });
    await userEvent.click(sw);
    expect(sw).toBeChecked();
    expect(await screen.findByText("Couldn't change the lock.")).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole("switch", { name: "Auto-lock next month" })).not.toBeChecked());
  });

  test("default view with shared owners", async () => {
    const { calls } = setup(shared([SELF_OWNER, OTHER_OWNER, JOINT_OWNER], [JOINT_OWNER]));
    renderPage();
    const select = await screen.findByRole("combobox", { name: "Opens to" });
    expect(options(select)).toEqual(["Myself", "Sam (view only)", "Jo"]);
    await userEvent.selectOptions(select, "Jo");
    expect(await screen.findByText("Default budget saved")).toBeInTheDocument();
    expect(posts(calls, "/api/settings/default-budget-view")[0].body).toEqual({ ownerId: "u3" });

    const txn = screen.getByRole("combobox", { name: "New transactions go to" });
    expect(options(txn)).toEqual(["My budget", "Jo’s budget (joint)"]);
    await userEvent.selectOptions(txn, "Jo’s budget (joint)");
    expect(await screen.findByText("New transactions will go to the joint budget")).toBeInTheDocument();
    expect(posts(calls, "/api/settings/default-transaction-budget")[0].body).toEqual({ ownerId: "u3" });
  });

  test("no joint select without joint budgets", async () => {
    setup(shared([SELF_OWNER, OTHER_OWNER]));
    renderPage();
    expect(await screen.findByRole("combobox", { name: "Opens to" })).toBeInTheDocument();
    expect(screen.queryByRole("combobox", { name: "New transactions go to" })).not.toBeInTheDocument();
  });

  test("account links point at Identity pages", async () => {
    setup();
    renderPage();
    const link = await screen.findByRole("link", { name: "Password" });
    expect(link).toHaveAttribute("href", "/Account/Manage/ChangePassword");
    const section = screen.getByRole("region", { name: "Account" });
    expect(within(section).getAllByRole("link")).toHaveLength(5);
    expect(within(section).getByRole("link", { name: "Profile" })).toHaveAttribute("href", "/Account/Manage");
  });

  test("sign out is a danger row", async () => {
    setup();
    renderPage();
    expect(await screen.findByRole("button", { name: "Sign out" })).toBeInTheDocument();
  });

  test("name falls back to the email, then You", async () => {
    setup({ ...settingsFixture(), displayName: null });
    const first = renderPage();
    expect(await screen.findByText("alex", { selector: "span" })).toBeInTheDocument();
    first.unmount();
    setup({ ...settingsFixture(), displayName: null, email: null });
    renderPage();
    expect(await screen.findByText("You", { selector: "span" })).toBeInTheDocument();
  });

  test("About shows the version and links to What's new", async () => {
    setup();
    renderPage();
    expect(await screen.findByText("Version test")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "What's new" })).toHaveAttribute("href", "/money/whats-new?m=2026-11");
  });

  test("no companions or game copy", async () => {
    setup();
    renderPage();
    await screen.findByText("Version test");
    expect(document.body.textContent).not.toMatch(new RegExp(["companion", "mas" + "cot", "po" + "k", "encoun" + "ter"].join("|"), "i"));
  });

  test("shows an error with Retry", async () => {
    setup(settingsFixture(), { firstStatus: 500 });
    renderPage();
    expect(await screen.findByText("Couldn't load your settings.")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Retry" }));
    expect(await screen.findByText("Version test")).toBeInTheDocument();
  });

  test("only calls settings endpoints", async () => {
    const { calls } = setup(shared([SELF_OWNER, JOINT_OWNER], [JOINT_OWNER]));
    renderPage();
    await userEvent.selectOptions(await screen.findByRole("combobox", { name: "Opens to" }), "Jo");
    await screen.findByText("Default budget saved");
    expect(calls.length).toBeGreaterThan(0);
    for (const c of calls) expect(c.path.startsWith("/api/settings") || c.path.startsWith("/api/antiforgery")).toBe(true);
  });
});
