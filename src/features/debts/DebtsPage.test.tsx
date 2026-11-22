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

describe("DebtsPage", () => {
  test("renders KPIs, owned, shared and archived", async () => {
    setup();
    renderPage();
    const kpis = await screen.findByRole("region", { name: "Debt totals" });
    expect(within(kpis).getByText("$26,400.00")).toBeInTheDocument();
    const heading = screen.getByRole("heading", { name: "Shared with me" });
    const articles = screen.getAllByRole("article");
    expect(articles).toHaveLength(4);
    const before = articles.filter((a) => a.compareDocumentPosition(heading) & Node.DOCUMENT_POSITION_FOLLOWING);
    const after = articles.filter((a) => a.compareDocumentPosition(heading) & Node.DOCUMENT_POSITION_PRECEDING);
    expect(before).toHaveLength(3);
    expect(after).toHaveLength(1);
    expect(screen.getByRole("heading", { name: "Debts", level: 1 })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Archived debts/ })).toHaveTextContent("1");
  });

  test("search filters owned and shared", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    const box = screen.getByLabelText("Search debts");
    await u.type(box, "loan");
    expect(screen.getAllByRole("article").map((a) => a.getAttribute("aria-label"))).toEqual([
      "Car loan",
      "Student loan",
      "Family loan",
    ]);
    expect(screen.getByTestId("loc")).toHaveTextContent("/debts?q=loan");
    await u.clear(box);
    await u.type(box, "card");
    expect(screen.getAllByRole("article").map((a) => a.getAttribute("aria-label"))).toEqual(["Credit card"]);
    expect(screen.queryByRole("heading", { name: "Shared with me" })).not.toBeInTheDocument();
    await u.clear(box);
    await u.type(box, "zzz");
    expect(screen.getByText('No debt matches "zzz".')).toBeInTheDocument();
  });

  test("brand-new account", async () => {
    setup(emptyDebtsFixture());
    renderPage();
    expect(await screen.findByText("No debts tracked yet — add one to watch it shrink.")).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Shared with me" })).not.toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/NaN|Infinity/);
  });

  test("pay flow refreshes", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    const card = await screen.findByRole("article", { name: "Car loan" });
    const before = rec.debtsGets();
    await u.click(within(card).getByRole("button", { name: "Payment" }));
    const dlg = await screen.findByRole("dialog", { name: "Payment to Car loan" });
    await u.type(within(dlg).getByLabelText(/Amount/), "300");
    await u.click(within(dlg).getByRole("button", { name: "Record payment" }));
    expect(await screen.findByText("Payment recorded")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "POST" && c.path === "/api/debts/1/pay")).toBe(true);
    await waitFor(() => expect(rec.debtsGets()).toBeGreaterThan(before));
  });

  test("archive confirms; restore posts", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Archive Car loan" }));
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
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Reconcile Car loan" }));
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
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: /Archived debts/ }));
    const paths = rec.calls.map((c) => c.path);
    expect(paths.length).toBeGreaterThan(0);
    for (const p of paths) expect(p.startsWith("/api/debts") || p.startsWith("/api/antiforgery") || p === "/api/settings").toBe(true);
  });
});
