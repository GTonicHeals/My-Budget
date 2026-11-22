import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useLocation } from "react-router";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { SavingsState } from "../../api/types";
import { contributionsFixture, emptySavingsFixture, savingsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { GoalsPage } from "./GoalsPage";

interface Rec {
  method: string;
  path: string;
}

function setup(state: SavingsState = savingsFixture(), opts: { savingsStatus?: number } = {}) {
  const calls: Rec[] = [];
  let savingsGets = 0;
  const noContent = () => new HttpResponse(null, { status: 204 });
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/savings", () => {
      savingsGets++;
      return opts.savingsStatus && savingsGets === 1
        ? HttpResponse.json({ title: "Boom" }, { status: opts.savingsStatus })
        : HttpResponse.json(state);
    }),
    http.get("/api/savings/:id/contributions", () => HttpResponse.json(contributionsFixture())),
    http.post("/api/savings/:id/adjust", noContent),
    http.post("/api/savings/:id/archive", noContent),
    http.post("/api/savings/:id/restore", noContent),
    http.delete("/api/savings/:id", noContent),
  );
  server.events.on("request:start", ({ request }) => {
    calls.push({ method: request.method, path: new URL(request.url).pathname });
  });
  return { calls, savingsGets: () => savingsGets };
}

function Loc() {
  const l = useLocation();
  return <output data-testid="loc">{l.pathname + l.search}</output>;
}

function renderPage() {
  renderWithProviders(
    <>
      <GoalsPage />
      <Loc />
    </>,
    { route: "/money/goals" },
  );
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => {
  server.events.removeAllListeners();
  vi.useRealTimers();
});

describe("GoalsPage", () => {
  test("renders KPIs, cards, checking pool and the archived drawer", async () => {
    setup();
    renderPage();
    const kpis = await screen.findByRole("region", { name: "Goal totals" });
    expect(within(kpis).getByText("52%")).toBeInTheDocument();
    expect(screen.getAllByRole("article")).toHaveLength(5);
    expect(screen.getByText(/Checking pool:/)).toHaveTextContent("Checking pool: $2,450.00");
    expect(screen.getByRole("button", { name: /Archived goals/ })).toHaveTextContent("2");
    expect(screen.getByRole("heading", { name: "Goals", level: 1 })).toBeInTheDocument();
  });

  test("search filters by name and writes ?q=", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.type(screen.getByLabelText("Search goals"), "hol");
    expect(screen.getAllByRole("article")).toHaveLength(1);
    expect(screen.getByRole("article", { name: "Holiday" })).toBeInTheDocument();
    expect(screen.getByTestId("loc")).toHaveTextContent("/goals?q=hol");
    await u.clear(screen.getByLabelText("Search goals"));
    await u.type(screen.getByLabelText("Search goals"), "zzz");
    expect(screen.getByText('No goal matches "zzz".')).toBeInTheDocument();
  });

  test("brand-new account shows the empty state and a disabled transfer with its reason", async () => {
    setup(emptySavingsFixture());
    renderPage();
    expect(await screen.findByText("No savings goals yet — create one to start tracking.")).toBeInTheDocument();
    const t = screen.getByRole("button", { name: "Transfer / allocate" });
    expect(t).toBeDisabled();
    const reason = screen.getByText("Create a goal first, then move money into it");
    expect(t).toHaveAttribute("aria-describedby", reason.id);
    expect(screen.getAllByRole("button", { name: "New goal" }).length).toBeGreaterThanOrEqual(1);
    expect(document.body.textContent).not.toMatch(/NaN|Infinity/);
  });

  test("deposit flow refreshes the page", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    const card = await screen.findByRole("article", { name: "Emergency fund" });
    const before = rec.savingsGets();
    await u.click(within(card).getByRole("button", { name: "Deposit" }));
    const dlg = await screen.findByRole("dialog", { name: "Deposit to Emergency fund" });
    await u.type(within(dlg).getByLabelText(/Amount/), "50");
    await u.click(within(dlg).getByRole("button", { name: "Deposit" }));
    expect(await screen.findByText("Deposit recorded")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "POST" && c.path === "/api/savings/1/adjust")).toBe(true);
    await waitFor(() => expect(rec.savingsGets()).toBeGreaterThan(before));
  });

  test("archive asks first, then posts", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    const archive = () => u.click(screen.getByRole("button", { name: "Archive Emergency fund" }));
    await archive();
    const dlg = await screen.findByRole("alertdialog");
    expect(within(dlg).getByText(/Its \$4,200\.00 balance/)).toBeInTheDocument();
    await u.click(within(dlg).getByRole("button", { name: "Cancel" }));
    expect(rec.calls.some((c) => c.path === "/api/savings/1/archive")).toBe(false);
    await archive();
    await u.click(within(await screen.findByRole("alertdialog")).getByRole("button", { name: "Archive" }));
    expect(await screen.findByText("Archived Emergency fund")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "POST" && c.path === "/api/savings/1/archive")).toBe(true);
  });

  test("restore keeps the drawer open; delete confirms", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    const toggle = screen.getByRole("button", { name: /Archived goals/ });
    await u.click(toggle);
    await u.click(screen.getByRole("button", { name: "Restore Concert" }));
    expect(await screen.findByText("Restored")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "POST" && c.path === "/api/savings/10/restore")).toBe(true);
    expect(toggle).toHaveAttribute("aria-expanded", "true");
    await u.click(screen.getByRole("button", { name: "Delete Old laptop" }));
    const dlg = await screen.findByRole("alertdialog");
    expect(within(dlg).getByText(/Permanently delete “Old laptop”\?/)).toBeInTheDocument();
    await u.click(within(dlg).getByRole("button", { name: "Delete" }));
    expect(await screen.findByText("Deleted")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "DELETE" && c.path === "/api/savings/9")).toBe(true);
  });

  test("reconcile from a card opens the goal variant", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Reconcile Emergency fund" }));
    const dlg = await screen.findByRole("dialog", { name: "Reconcile · Emergency fund" });
    expect((within(dlg).getByLabelText("Actual balance") as HTMLInputElement).value).toBe("4200.00");
  });

  test("500 shows the error and Retry refetches", async () => {
    const rec = setup(savingsFixture(), { savingsStatus: 500 });
    const u = userEvent.setup();
    renderPage();
    expect(await screen.findByText("Couldn't load your goals.")).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Retry" }));
    expect(await screen.findByRole("region", { name: "Goal totals" })).toBeInTheDocument();
    expect(rec.savingsGets()).toBeGreaterThanOrEqual(2);
  });

  test("only calls savings endpoints", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: /Archived goals/ }));
    const paths = rec.calls.map((c) => c.path);
    expect(paths.length).toBeGreaterThan(0);
    for (const p of paths) expect(p.startsWith("/api/savings") || p.startsWith("/api/antiforgery") || p === "/api/settings").toBe(true);
  });
});
