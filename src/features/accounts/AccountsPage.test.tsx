import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { AccountsState } from "../../api/types";
import { accountsFixture, emptyAccountsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { AccountsPage } from "./AccountsPage";

interface Rec {
  method: string;
  path: string;
  body?: unknown;
}

function setup(state: AccountsState = accountsFixture(), opts: { failFirst?: boolean } = {}) {
  const calls: Rec[] = [];
  let gets = 0;
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/accounts", () => {
      gets++;
      return opts.failFirst && gets === 1 ? HttpResponse.json({ title: "Boom" }, { status: 500 }) : HttpResponse.json(state);
    }),
    http.post("/api/accounts/reconcile-checking", () => new HttpResponse(null, { status: 204 })),
  );
  server.events.on("request:start", async ({ request }) => {
    const rec: Rec = { method: request.method, path: new URL(request.url).pathname };
    if (request.method === "POST") rec.body = await request.clone().json();
    calls.push(rec);
  });
  return { calls, gets: () => gets };
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => {
  server.events.removeAllListeners();
  vi.useRealTimers();
});

describe("AccountsPage", () => {
  test("KPIs, savings cards, shared and checking breakdown", async () => {
    setup();
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    const kpis = await screen.findByRole("region", { name: "Account totals" });
    expect(within(kpis).getByText("Net worth")).toBeInTheDocument();
    expect(within(kpis).getByText("−$17,930.00")).toBeInTheDocument();
    expect(within(kpis).getByText("after $26,400.00 debt")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Accounts", level: 1 })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Savings goals" })).toBeInTheDocument();
    expect(within(screen.getByRole("heading", { name: "Savings goals" }).parentElement as HTMLElement).getByText("3 goals")).toBeInTheDocument();
    expect(screen.getByText("42% of $10,000.00 target")).toBeInTheDocument();
    expect(screen.getAllByText("Open-ended").length).toBeGreaterThan(0);
    const bars = screen.getAllByRole("progressbar");
    expect(bars.some((b) => b.getAttribute("aria-label") === "Emergency fund progress")).toBe(true);
    expect(screen.getByRole("heading", { name: "Shared with me" })).toBeInTheDocument();
    expect(screen.getByText("not in total assets")).toBeInTheDocument();
    expect(screen.getAllByText("Shared")).toHaveLength(2);
    expect(screen.getByText("Lifetime income")).toBeInTheDocument();
    expect(screen.getByText("$12,600.00")).toBeInTheDocument();
    expect(screen.getByText("Lifetime expenses")).toBeInTheDocument();
    expect(screen.getByText("$9,400.00")).toBeInTheDocument();
    expect(screen.getByText("Net to savings")).toBeInTheDocument();
    expect(screen.getByText("$750.00")).toBeInTheDocument();
    expect(screen.getByText("Lifetime income − expenses − transfers to savings")).toBeInTheDocument();
  });

  test("reconcile checking posts and refreshes accounts", async () => {
    const { calls, gets } = setup();
    const u = userEvent.setup();
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    await u.click(await screen.findByRole("button", { name: "Reconcile checking" }));
    const input = await screen.findByLabelText("Actual balance");
    expect(input).toHaveDisplayValue("2450.00");
    await u.clear(input);
    await u.type(input, "2400");
    await u.click(screen.getByRole("button", { name: "Reconcile" }));
    expect(await screen.findByText("Checking reconciled")).toBeInTheDocument();
    await waitFor(() => expect(gets()).toBe(2));
    expect(calls.find((c) => c.method === "POST" && c.path === "/api/accounts/reconcile-checking")?.body).toEqual({
      actualBalance: 2400,
      date: "2026-11-21",
    });
  });

  test("brand-new account", async () => {
    setup(emptyAccountsFixture());
    const { container } = renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    expect(await screen.findByText("No savings goals yet.")).toBeInTheDocument();
    expect(screen.getByText("no debts")).toBeInTheDocument();
    expect(screen.queryByText("Shared with me")).not.toBeInTheDocument();
    expect(container.textContent).not.toMatch(/NaN|Infinity/);
  });

  test("overdrawn checking shows a minus and over tone", async () => {
    setup({ ...accountsFixture(), checkingMinor: -1200 });
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    const card = (await screen.findByRole("heading", { name: "Checking" })).closest("section") as HTMLElement;
    const big = within(card).getByText("−$12.00");
    expect(big.className).toMatch(/over/);
  });

  test("500 shows the error and Retry refetches", async () => {
    const { gets } = setup(accountsFixture(), { failFirst: true });
    const u = userEvent.setup();
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    expect(await screen.findByText("Couldn't load your accounts.")).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Retry" }));
    expect(await screen.findByRole("heading", { name: "Savings goals" })).toBeInTheDocument();
    expect(gets()).toBe(2);
  });

  test("only calls the accounts endpoints", async () => {
    const { calls } = setup();
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    await screen.findByRole("heading", { name: "Savings goals" });
    expect(calls.every((c) => c.path.startsWith("/api/accounts") || c.path.startsWith("/api/antiforgery") || c.path === "/api/settings")).toBe(true);
  });
});
