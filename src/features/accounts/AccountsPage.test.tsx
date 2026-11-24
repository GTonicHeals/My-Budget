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
  test("net worth hero, rows, lifetime breakdown and shared", async () => {
    setup();
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    const hero = await screen.findByRole("region", { name: "Net worth" });
    expect(within(hero).getByText("−$17,930")).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Accounts", level: 1 })).toBeInTheDocument();
    expect(screen.getByText("$2,450")).toBeInTheDocument();
    const savings = screen.getByRole("link", { name: /Savings/ });
    expect(savings).toHaveAttribute("href", "/money/goals");
    expect(savings).toHaveTextContent("3 goals");
    expect(savings).toHaveTextContent("$6,020");
    const debts = screen.getByRole("link", { name: /Debts/ });
    expect(debts).toHaveAttribute("href", "/money/debts");
    expect(debts).toHaveTextContent("−$26,400");
    const lifetime = screen.getByRole("heading", { name: "Lifetime" });
    expect(screen.queryByRole("heading", { name: "Checking" })).not.toBeInTheDocument();
    expect(screen.getAllByText("Checking")).toHaveLength(1);
    expect(lifetime).toBeInTheDocument();
    expect(screen.getByText("Income")).toBeInTheDocument();
    expect(screen.getByText("$12,600")).toBeInTheDocument();
    expect(screen.getByText("Expenses")).toBeInTheDocument();
    expect(screen.getByText("$9,400")).toBeInTheDocument();
    expect(screen.getByText("Net to savings")).toBeInTheDocument();
    expect(screen.getByText("$750")).toBeInTheDocument();
    expect(screen.queryByText(/Lifetime income . expenses/)).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Shared with me" })).toBeInTheDocument();
    expect(screen.queryByText("not in total assets")).not.toBeInTheDocument();
    expect(screen.getAllByText("Not in net worth")).toHaveLength(1);
  });

  test("hero keeps cents when the value has them and hides Debts when none", async () => {
    setup({ ...accountsFixture(), netWorthMinor: 123456, debtTotalMinor: 0 });
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    expect(await screen.findByText("$1,234.56")).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /Debts/ })).not.toBeInTheDocument();
  });

  test("reconcile checking posts and refreshes accounts", async () => {
    const { calls, gets } = setup();
    const u = userEvent.setup();
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    const rec = await screen.findByRole("button", { name: "Reconcile checking" });
    expect(rec).toHaveTextContent("Reconcile");
    await u.click(rec);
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
    expect(await screen.findByRole("region", { name: "Net worth" })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /Debts/ })).not.toBeInTheDocument();
    expect(screen.queryByText("Shared with me")).not.toBeInTheDocument();
    expect(container.textContent).not.toMatch(/NaN|Infinity/);
  });

  test("checking balance is plain ink, even when positive or overdrawn", async () => {
    setup({ ...accountsFixture(), checkingMinor: -1200 });
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    const bal = await screen.findByText("−$12");
    expect(bal.className).not.toMatch(/pos|over/);
    expect(bal.className).toMatch(/ink/);
  });

  test("500 shows the error and Retry refetches", async () => {
    const { gets } = setup(accountsFixture(), { failFirst: true });
    const u = userEvent.setup();
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    expect(await screen.findByText("Couldn't load your accounts.")).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Retry" }));
    expect(await screen.findByRole("region", { name: "Net worth" })).toBeInTheDocument();
    expect(gets()).toBe(2);
  });

  test("only calls the accounts endpoints", async () => {
    const { calls } = setup();
    renderWithProviders(<AccountsPage />, { route: "/money/accounts" });
    await screen.findByRole("region", { name: "Net worth" });
    expect(calls.every((c) => c.path.startsWith("/api/accounts") || c.path.startsWith("/api/antiforgery") || c.path === "/api/settings")).toBe(true);
  });
});
