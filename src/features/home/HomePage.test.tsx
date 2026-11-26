import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { describe, expect, it, vi } from "vitest";
import type { BudgetMonth, SettingsState } from "../../api/types";
import {
  OTHER_OWNER,
  SELF_OWNER,
  billsFixture,
  budgetReportFixture,
  emptyMonthFixture,
  emptyReportsFixture,
  monthFixture,
  reportsFixture,
  settingsFixture,
} from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { HomePage } from "./HomePage";

interface Opts {
  settings?: SettingsState;
  route?: string;
  month?: () => BudgetMonth;
  empty?: boolean;
  monthStatus?: number;
}

function setup(opts: Opts = {}) {
  const monthCalls: Array<string | null> = [];
  const posts: unknown[] = [];
  let monthStatus = opts.monthStatus ?? 200;
  server.use(
    http.get("/api/settings", () => HttpResponse.json(opts.settings ?? settingsFixture())),
    http.get("/api/budget/month", ({ request }) => {
      monthCalls.push(new URL(request.url).searchParams.get("ownerId"));
      if (monthStatus !== 200) return HttpResponse.json("boom", { status: monthStatus });
      return HttpResponse.json(opts.empty ? emptyMonthFixture() : (opts.month ?? monthFixture)());
    }),
    http.get("/api/reports", ({ request }) =>
      HttpResponse.json(
        opts.empty ? emptyReportsFixture() : reportsFixture(Number(new URL(request.url).searchParams.get("months"))),
      ),
    ),
    http.get("/api/budget/report", () => HttpResponse.json(budgetReportFixture())),
    http.get("/api/budget/upcoming-bills", () => HttpResponse.json(opts.empty ? [] : billsFixture())),
    http.get("/api/transactions", () => HttpResponse.json({ items: [], total: 0, page: 1, pageSize: 100 })),
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.post("/api/budget/cap", async ({ request }) => {
      posts.push(await request.json());
      return new HttpResponse(null, { status: 204 });
    }),
  );
  const view = renderWithProviders(<HomePage />, { route: opts.route ?? "/money?m=2026-11" });
  return { ...view, monthCalls, posts, setMonthStatus: (s: number) => (monthStatus = s) };
}

describe("HomePage", () => {
  it("shows the joint label and no switcher when settings.joint is set", async () => {
    setup({
      settings: settingsFixture({
        joint: { status: "Active", ledgerIsMine: true, partnerName: "Alex" },
      }),
    });
    expect(await screen.findByText("Joint budget · with Alex")).toBeInTheDocument();
    expect(screen.queryByRole("group", { name: "Budget" })).not.toBeInTheDocument();
  });

  it("renders no praise copy", async () => {
    const { container } = setup({ month: () => ({ ...monthFixture(), groups: monthFixture().groups.map((g) => ({ ...g, categories: g.categories.map((c) => ({ ...c, status: "Good" as const, spentMinor: 0, leftMinor: c.budgetMinor })) })) }) });
    await screen.findByLabelText("Budget summary");
    expect(container.textContent).not.toMatch(/Nicely done|All on plan/);
    expect(screen.queryByLabelText("Insight")).not.toBeInTheDocument();
  });

  it("renders hero, trend, insight, budgets and bills", async () => {
    setup();
    expect(await screen.findByLabelText("Budget summary")).toBeInTheDocument();
    expect(await screen.findByText("Spending by month")).toBeInTheDocument();
    expect(screen.getByLabelText("Insight")).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Where your income flowed" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Essentials" })).toBeInTheDocument();
    expect(await screen.findByText("Internet")).toBeInTheDocument();
  });

  it("joint user with a third-party share still sees the switcher", async () => {
    setup({
      settings: settingsFixture({
        owners: [SELF_OWNER, OTHER_OWNER],
        joint: { status: "Active", ledgerIsMine: true, partnerName: "Alex" },
      }),
      route: "/money?m=2026-11&owner=u2",
    });
    expect(await screen.findByText("Joint budget · with Alex")).toBeInTheDocument();
    expect(screen.getByRole("group", { name: "Budget" })).toBeInTheDocument();
  });

  it("joint user with no other owners: stale ?owner= falls back to the joint budget", async () => {
    const { monthCalls } = setup({
      settings: settingsFixture({ joint: { status: "Active", ledgerIsMine: true, partnerName: "Alex" } }),
      route: "/money?m=2026-11&owner=u9",
    });
    expect(await screen.findByText("Internet")).toBeInTheDocument();
    expect(monthCalls.every((c) => c === null)).toBe(true);
    expect(screen.queryByRole("group", { name: "Budget" })).not.toBeInTheDocument();
  });

  it("raises a budget from the insight card", async () => {
    const { posts } = setup();
    const raise = await screen.findByRole("button", { name: /Raise budget to/ });
    await userEvent.click(raise);
    expect((await screen.findAllByText(/Dining budget set to \$320\.00/)).length).toBeGreaterThan(0);
    expect(posts[0]).toMatchObject({ categoryId: 5, limit: 320, enableCarryOver: true, year: 2026, month: 11 });
  });

  it("switching to a non-self owner refetches with ownerId and goes read-only", async () => {
    const { monthCalls } = setup({ settings: settingsFixture({ owners: [SELF_OWNER, OTHER_OWNER] }) });
    expect(await screen.findByText("Internet")).toBeInTheDocument();
    expect(await screen.findByText("Spending by month")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: /Sam/ }));
    await waitFor(() => expect(monthCalls).toContain("u2"));
    await waitFor(() => expect(screen.queryByText("Spending by month")).not.toBeInTheDocument());
    expect(screen.queryByText("Upcoming bills")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Raise budget to/ })).not.toBeInTheDocument();
    expect(screen.getByText("Read-only")).toBeInTheDocument();
  });

  it("uses the default owner from settings", async () => {
    const { monthCalls } = setup({
      settings: { ...settingsFixture({ owners: [SELF_OWNER, OTHER_OWNER] }), defaultBudgetOwnerId: "u2" },
    });
    expect(await screen.findByLabelText("Budget summary")).toBeInTheDocument();
    expect(monthCalls).toEqual(["u2"]);
    expect(screen.queryByText("Upcoming bills")).not.toBeInTheDocument();
  });

  it("month error shows retry, and retry refetches", async () => {
    const { monthCalls, setMonthStatus } = setup({ monthStatus: 500 });
    const retry = await screen.findByRole("button", { name: "Retry" });
    expect(screen.getByText(/Couldn't load this month/)).toBeInTheDocument();
    setMonthStatus(200);
    await userEvent.click(retry);
    expect(await screen.findByLabelText("Budget summary")).toBeInTheDocument();
    expect(monthCalls.length).toBe(2);
  });

  it("month 401 keeps the skeleton while the login redirect is in flight (no error card)", async () => {
    const assign = vi.fn();
    vi.stubGlobal("location", { ...window.location, assign });
    try {
      const { container } = setup({ monthStatus: 401 });
      await waitFor(() => expect(assign).toHaveBeenCalled());
      expect(assign.mock.calls[0][0]).toMatch(/^\/Account\/Login\?ReturnUrl=/);
      expect(screen.queryByText(/Couldn't load this month/)).not.toBeInTheDocument();
      expect(screen.queryByRole("button", { name: "Retry" })).not.toBeInTheDocument();
      expect(screen.queryByText("Could not load spending.")).not.toBeInTheDocument();
      expect(container.querySelector('[aria-busy="true"]')).not.toBeNull();
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it("insight raise button is disabled while the cap save is in flight", async () => {
    let release!: () => void;
    const { posts } = setup();
    server.use(
      http.post("/api/budget/cap", async ({ request }) => {
        posts.push(await request.json());
        await new Promise<void>((r) => (release = r));
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const raise = await screen.findByRole("button", { name: /Raise budget to/ });
    await userEvent.click(raise);
    await waitFor(() => expect(raise).toBeDisabled());
    await userEvent.click(raise);
    release();
    expect((await screen.findAllByText(/Dining budget set to/)).length).toBeGreaterThan(0);
    expect(posts.length).toBe(1);
  });

  it("renders the empty fixtures without NaN", async () => {
    const { container } = setup({ empty: true });
    expect(await screen.findByText(/No budgets yet/)).toBeInTheDocument();
    expect(await screen.findByText(/No upcoming bills/)).toBeInTheDocument();
    expect(screen.queryByText("Spending by month")).not.toBeInTheDocument();
    expect(screen.queryByLabelText("Insight")).not.toBeInTheDocument();
    expect(container.textContent).not.toMatch(/NaN|Infinity|\$-0/);
  });

  it("shows this week's line under a Show weekly category", async () => {
    setup();
    expect(await screen.findByText("This week $60 of $150 · $90 left · on pace")).toBeInTheDocument();
  });
});
