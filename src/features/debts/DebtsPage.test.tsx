import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useLocation } from "react-router";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { DebtState } from "../../api/types";
import { debtsFixture, emptyDebtsFixture, paymentsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { DebtsPage } from "./DebtsPage";

interface Rec {
  method: string;
  path: string;
}

function setup(state: DebtState = debtsFixture(), opts: { debtsStatus?: number } = {}) {
  const calls: Rec[] = [];
  let debtsGets = 0;
  const noContent = () => new HttpResponse(null, { status: 204 });
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/debts", () => {
      debtsGets++;
      return opts.debtsStatus && debtsGets === 1
        ? HttpResponse.json({ title: "Boom" }, { status: opts.debtsStatus })
        : HttpResponse.json(state);
    }),
    http.get("/api/debts/:id/payments", () => HttpResponse.json(paymentsFixture())),
    http.post("/api/debts/:id/pay", noContent),
    http.post("/api/debts/:id/archive", noContent),
    http.post("/api/debts/:id/restore", noContent),
  );
  server.events.on("request:start", ({ request }) => {
    calls.push({ method: request.method, path: new URL(request.url).pathname });
  });
  return { calls, debtsGets: () => debtsGets };
}

function Loc() {
  const l = useLocation();
  return <output data-testid="loc">{l.pathname + l.search}</output>;
}

function renderPage(route = "/money/debts") {
  renderWithProviders(
    <>
      <DebtsPage />
      <Loc />
    </>,
    { route },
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

/** The fixture plus enough extra debts to cross the search threshold (> 8). */
function manyDebts(): DebtState {
  const s = debtsFixture();
  const extra = Array.from({ length: 6 }, (_, i) => ({ ...s.owned[2], id: 20 + i, name: `Extra ${i + 1}` }));
  return { ...s, owned: [...s.owned, ...extra] };
}

describe("DebtsPage", () => {
  test("renders stats without captions, rows with progress, shared section and archived", async () => {
    setup();
    renderPage();
    const stats = await screen.findByRole("region", { name: "Debt totals" });
    expect(within(stats).getByText("Owed")).toBeInTheDocument();
    expect(within(stats).getByText("$26,400")).toBeInTheDocument();
    expect(within(stats).getByText("Paid off")).toBeInTheDocument();
    expect(within(stats).getByText("19%")).toBeInTheDocument();
    expect(within(stats).queryByText(/you own|since you started|original/)).not.toBeInTheDocument();
    const car = rowOf("Car loan");
    expect(car).toHaveTextContent("$3,600.00 of $12,000.00");
    expect(car).toHaveTextContent("$8,400.00");
    expect(screen.getByRole("progressbar", { name: "Car loan progress" })).toHaveAttribute("aria-valuenow", "30");
    expect(screen.getAllByRole("progressbar")).toHaveLength(4);
    const heading = screen.getByRole("heading", { name: "Shared" });
    expect(heading.compareDocumentPosition(rowOf("Family loan")) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(heading.compareDocumentPosition(rowOf("Car loan")) & Node.DOCUMENT_POSITION_PRECEDING).toBeTruthy();
    expect(screen.getByRole("heading", { name: "Debts", level: 1 })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Archived debts/ })).toHaveTextContent("1");
    expect(screen.getAllByRole("button", { name: "Add debt" })).toHaveLength(1);
    expect(screen.queryByLabelText("Search debts")).not.toBeInTheDocument();
  });

  test("search appears only above 8 debts and filters owned and shared", async () => {
    setup(manyDebts());
    const u = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^Car loan/ });
    const box = screen.getByLabelText("Search debts");
    await u.type(box, "loan");
    expect(screen.getByRole("button", { name: /^Car loan/ })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^Family loan/ })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Credit card/ })).not.toBeInTheDocument();
    expect(screen.getByTestId("loc")).toHaveTextContent("/debts?q=loan");
    await u.clear(box);
    await u.type(box, "card");
    expect(screen.getByRole("button", { name: /^Credit card/ })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Shared" })).not.toBeInTheDocument();
    await u.clear(box);
    await u.type(box, "zzz");
    expect(screen.getByText("No match")).toBeInTheDocument();
  });

  test("brand-new account shows one primary add button and no stats", async () => {
    setup(emptyDebtsFixture());
    renderPage();
    expect(await screen.findByText("No debts")).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "Add debt" })).toHaveLength(1);
    expect(screen.queryByRole("region", { name: "Debt totals" })).not.toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Shared" })).not.toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/NaN|Infinity/);
  });

  test("tapping a row opens the detail sheet with its actions and history", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    const dlg = await openDetail(u, "Car loan");
    expect(within(dlg).getByText(/Debt-free March 2028/)).toBeInTheDocument();
    for (const n of ["Payment", "Edit", "Reconcile", "Archive"]) {
      expect(within(dlg).getByRole("button", { name: n })).toBeInTheDocument();
    }
    expect(await within(dlg).findByText("Paycheck")).toBeInTheDocument();
  });

  test("shared debt can pay but not manage; paid-off debt cannot pay", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    const dlg = await openDetail(u, "Family loan");
    expect(within(dlg).getByRole("button", { name: "Payment" })).toBeEnabled();
    expect(within(dlg).queryByRole("button", { name: "Edit" })).not.toBeInTheDocument();
    expect(within(dlg).queryByRole("button", { name: "Archive" })).not.toBeInTheDocument();
    await u.click(within(dlg).getByRole("button", { name: "Close" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    const paid = await openDetail(u, "Credit card");
    expect(within(paid).getByRole("button", { name: "Payment" })).toBeDisabled();
  });

  test("pay flow refreshes", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    const detail = await openDetail(u, "Car loan");
    const before = rec.debtsGets();
    await u.click(within(detail).getByRole("button", { name: "Payment" }));
    const dlg = await screen.findByRole("dialog", { name: "Payment to Car loan" });
    await u.type(within(dlg).getByLabelText(/Amount/), "300");
    await u.click(within(dlg).getByRole("button", { name: "Record payment" }));
    expect(await screen.findByText("Payment recorded")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "POST" && c.path === "/api/debts/1/pay")).toBe(true);
    await waitFor(() => expect(rec.debtsGets()).toBeGreaterThan(before));
  });

  test("editing a manual payment opens the payment sheet", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    const detail = await openDetail(u, "Car loan");
    await u.click(await within(detail).findByRole("button", { name: "Edit entry" }));
    expect(await screen.findByRole("dialog", { name: "Edit payment · Car loan" })).toBeInTheDocument();
  });

  test("edit opens the edit sheet", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    const detail = await openDetail(u, "Car loan");
    await u.click(within(detail).getByRole("button", { name: "Edit" }));
    expect(await screen.findByRole("dialog", { name: "Edit Car loan" })).toBeInTheDocument();
  });

  test("archive confirms; restore posts", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    const detail = await openDetail(u, "Car loan");
    await u.click(within(detail).getByRole("button", { name: "Archive" }));
    const dlg = await screen.findByRole("alertdialog");
    expect(
      within(dlg).getByText("Archive “Car loan”? It’s hidden from your list; payment history is kept and you can restore it."),
    ).toBeInTheDocument();
    await u.click(within(dlg).getByRole("button", { name: "Archive" }));
    expect(await screen.findByText("Archived Car loan")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "POST" && c.path === "/api/debts/1/archive")).toBe(true);

    await u.click(screen.getByRole("button", { name: /Archived debts/ }));
    await u.click(screen.getByRole("button", { name: "Restore Old phone plan" }));
    expect(await screen.findByText("Restored")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "POST" && c.path === "/api/debts/8/restore")).toBe(true);
  });

  test("reconcile opens the debt variant", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    const detail = await openDetail(u, "Car loan");
    await u.click(within(detail).getByRole("button", { name: "Reconcile" }));
    const dlg = await screen.findByRole("dialog", { name: "Reconcile · Car loan" });
    expect((within(dlg).getByLabelText("Actual balance") as HTMLInputElement).value).toBe("8400.00");
  });

  test("500 shows the error and Retry refetches", async () => {
    const rec = setup(debtsFixture(), { debtsStatus: 500 });
    const u = userEvent.setup();
    renderPage();
    expect(await screen.findByText("Couldn't load your debts.")).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Retry" }));
    expect(await screen.findByRole("region", { name: "Debt totals" })).toBeInTheDocument();
    expect(rec.debtsGets()).toBeGreaterThanOrEqual(2);
  });

  test("only calls debt endpoints", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^Car loan/ });
    await u.click(screen.getByRole("button", { name: /Archived debts/ }));
    const paths = rec.calls.map((c) => c.path);
    expect(paths.length).toBeGreaterThan(0);
    for (const p of paths) expect(p.startsWith("/api/debts") || p.startsWith("/api/antiforgery") || p === "/api/settings").toBe(true);
  });
});
