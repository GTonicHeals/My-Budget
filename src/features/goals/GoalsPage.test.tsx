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

const rowOf = (name: string) => screen.getByRole("button", { name: new RegExp(`^${name}`) });

async function openDetail(u: ReturnType<typeof userEvent.setup>, name: string) {
  await u.click(await screen.findByRole("button", { name: new RegExp(`^${name}`) }));
  return screen.findByRole("dialog", { name });
}

/** The fixture plus enough extra goals to cross the search threshold (> 8). */
function manyGoals(): SavingsState {
  const s = savingsFixture();
  const extra = Array.from({ length: 5 }, (_, i) => ({ ...s.accounts[2], id: 20 + i, name: `Extra ${i + 1}` }));
  return { ...s, accounts: [...s.accounts, ...extra] };
}

describe("GoalsPage", () => {
  test("renders stats without captions, rows with progress and the archived drawer", async () => {
    setup();
    renderPage();
    const stats = await screen.findByRole("region", { name: "Goal totals" });
    expect(within(stats).getByText("Saved")).toBeInTheDocument();
    expect(within(stats).getByText("$6,020")).toBeInTheDocument();
    expect(within(stats).getByText("Target")).toBeInTheDocument();
    expect(within(stats).getByText("$11,500")).toBeInTheDocument();
    expect(within(stats).getByText("Available")).toBeInTheDocument();
    expect(within(stats).getByText("$2,450")).toBeInTheDocument();
    expect(within(stats).queryByText(/goals?$|to reach|available to/)).not.toBeInTheDocument();
    const emergency = rowOf("Emergency fund");
    expect(emergency).toHaveTextContent("of $10,000.00");
    expect(emergency).toHaveTextContent("$4,200.00");
    expect(screen.getByRole("progressbar", { name: "Emergency fund progress" })).toHaveAttribute("aria-valuenow", "42");
    // Only goals with a target get a bar: Emergency fund, Holiday, House deposit.
    expect(screen.getAllByRole("progressbar")).toHaveLength(3);
    expect(rowOf("Rainy day")).toHaveTextContent("$320.00");
    expect(rowOf("House deposit")).toHaveTextContent("Shared");
    expect(rowOf("Sam's car")).toHaveTextContent("Shared · View only");
    expect(screen.getByRole("button", { name: /Archived goals/ })).toHaveTextContent("2");
    expect(screen.getByRole("heading", { name: "Goals", level: 1 })).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "New goal" })).toHaveLength(1);
    expect(screen.getByRole("button", { name: "Transfer" })).toBeEnabled();
    expect(screen.getByRole("button", { name: "Transfer" })).not.toHaveAttribute("title");
    expect(screen.queryByText(/Checking pool/)).not.toBeInTheDocument();
    expect(screen.queryByLabelText("Search goals")).not.toBeInTheDocument();
  });

  test("Transfer disabled with nothing to move says why", async () => {
    const s = savingsFixture();
    setup({ ...s, checkingMinor: 0, destinations: s.destinations.slice(0, 1) });
    renderPage();
    const transfer = await screen.findByRole("button", { name: "Transfer" });
    expect(transfer).toBeDisabled();
    expect(transfer).toHaveAttribute("title", "Nothing to transfer");
    expect(transfer).toHaveAccessibleDescription("Nothing to transfer");
  });

  test("search appears only above 8 goals, filters by name and writes ?q=", async () => {
    setup(manyGoals());
    const u = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^Holiday/ });
    await u.type(screen.getByLabelText("Search goals"), "hol");
    expect(screen.getByRole("button", { name: /^Holiday/ })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Rainy day/ })).not.toBeInTheDocument();
    expect(screen.getByTestId("loc")).toHaveTextContent("/goals?q=hol");
    await u.clear(screen.getByLabelText("Search goals"));
    await u.type(screen.getByLabelText("Search goals"), "zzz");
    expect(screen.getByText("No match")).toBeInTheDocument();
  });

  test("brand-new account shows one primary button, no stats and no transfer", async () => {
    setup(emptySavingsFixture());
    renderPage();
    expect(await screen.findByText("No goals yet")).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "New goal" })).toHaveLength(1);
    expect(screen.queryByRole("region", { name: "Goal totals" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Transfer" })).not.toBeInTheDocument();
    expect(screen.queryByText(/Checking pool|Create a goal first/)).not.toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/NaN|Infinity/);
  });

  test("tapping a row opens the detail sheet with actions and lazy history", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^Emergency fund/ });
    expect(rec.calls.some((c) => c.path.endsWith("/contributions"))).toBe(false);
    const dlg = await openDetail(u, "Emergency fund");
    for (const n of ["Deposit", "Withdraw", "Edit", "Reconcile", "Archive"]) {
      expect(within(dlg).getByRole("button", { name: n })).toBeInTheDocument();
    }
    expect(within(dlg).getByRole("button", { name: "Withdraw" })).toBeEnabled();
    expect(await within(dlg).findByText("+$500.00")).toBeInTheDocument();
    expect(within(dlg).getByText("Reconciled")).toBeInTheDocument();
    expect(within(dlg).getByText("−$50.00")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.path === "/api/savings/1/contributions")).toBe(true);
  });

  test("editor-shared goal has money actions but no manage actions", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    const dlg = await openDetail(u, "House deposit");
    expect(within(dlg).getByRole("button", { name: "Deposit" })).toBeInTheDocument();
    for (const n of ["Edit", "Reconcile", "Archive"]) expect(within(dlg).queryByRole("button", { name: n })).not.toBeInTheDocument();
  });

  test("view-only goal has no write actions and no entry edit", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    const dlg = await openDetail(u, "Sam's car");
    expect(within(dlg).queryByRole("button", { name: "Deposit" })).not.toBeInTheDocument();
    expect(within(dlg).queryByRole("button", { name: "Withdraw" })).not.toBeInTheDocument();
    expect(await within(dlg).findByText("+$500.00")).toBeInTheDocument();
    expect(within(dlg).queryByRole("button", { name: "Edit entry" })).not.toBeInTheDocument();
  });

  test("withdraw is disabled at a zero balance", async () => {
    const s = savingsFixture();
    s.accounts[0] = { ...s.accounts[0], balanceMinor: 0 };
    setup(s);
    const u = userEvent.setup();
    renderPage();
    const dlg = await openDetail(u, "Emergency fund");
    expect(within(dlg).getByRole("button", { name: "Withdraw" })).toBeDisabled();
  });

  test("deposit flow refreshes the page", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    const detail = await openDetail(u, "Emergency fund");
    const before = rec.savingsGets();
    await u.click(within(detail).getByRole("button", { name: "Deposit" }));
    const dlg = await screen.findByRole("dialog", { name: "Deposit to Emergency fund" });
    await u.type(within(dlg).getByLabelText(/Amount/), "50");
    await u.click(within(dlg).getByRole("button", { name: "Deposit" }));
    expect(await screen.findByText("Deposit recorded")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "POST" && c.path === "/api/savings/1/adjust")).toBe(true);
    await waitFor(() => expect(rec.savingsGets()).toBeGreaterThan(before));
  });

  test("editing a manual entry opens the entry sheet", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    const detail = await openDetail(u, "Emergency fund");
    await u.click((await within(detail).findAllByRole("button", { name: "Edit entry" }))[0]);
    expect(await screen.findByRole("dialog", { name: "Edit entry · Emergency fund" })).toBeInTheDocument();
  });

  test("edit opens the goal sheet", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    const detail = await openDetail(u, "Emergency fund");
    await u.click(within(detail).getByRole("button", { name: "Edit" }));
    expect(await screen.findByRole("dialog", { name: "Edit Emergency fund" })).toBeInTheDocument();
  });

  test("transfer opens the transfer sheet", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    await u.click(await screen.findByRole("button", { name: "Transfer" }));
    expect(await screen.findByRole("dialog")).toBeInTheDocument();
  });

  test("archive asks first, then posts", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    const archive = async () => {
      const detail = await openDetail(u, "Emergency fund");
      await u.click(within(detail).getByRole("button", { name: "Archive" }));
    };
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
    await screen.findByRole("button", { name: /^Emergency fund/ });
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

  test("reconcile opens the goal variant", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    const detail = await openDetail(u, "Emergency fund");
    await u.click(within(detail).getByRole("button", { name: "Reconcile" }));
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
    await screen.findByRole("button", { name: /^Emergency fund/ });
    await u.click(screen.getByRole("button", { name: /Archived goals/ }));
    const paths = rec.calls.map((c) => c.path);
    expect(paths.length).toBeGreaterThan(0);
    for (const p of paths) expect(p.startsWith("/api/savings") || p.startsWith("/api/antiforgery") || p === "/api/settings").toBe(true);
  });
});
