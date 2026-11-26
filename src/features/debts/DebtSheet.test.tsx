import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { debtsFixture, paymentsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { DebtSheet, type DebtSheetMode } from "./DebtSheet";

interface Sent {
  method: string;
  url: string;
  body: Record<string, unknown>;
}

function setup(opts: { status?: number; detail?: string; delay?: number } = {}) {
  const sent: Sent[] = [];
  const handler = (method: "post" | "put", path: string) =>
    http[method](path, async ({ request }) => {
      sent.push({ method: request.method, url: new URL(request.url).pathname, body: (await request.json()) as Record<string, unknown> });
      await new Promise((r) => setTimeout(r, opts.delay ?? 10));
      return opts.status && opts.status !== 200
        ? HttpResponse.json({ title: "Bad", detail: opts.detail }, { status: opts.status })
        : new HttpResponse(null, { status: 204 });
    });
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    handler("post", "/api/debts"),
    handler("put", "/api/debts/payments/:id"),
    handler("put", "/api/debts/:id"),
    handler("post", "/api/debts/:id/pay"),
  );
  return sent;
}

function Harness({ mode }: { mode: DebtSheetMode }) {
  const [m, setM] = useState<DebtSheetMode | null>(mode);
  return <DebtSheet mode={m} onClose={() => setM(null)} />;
}

const debt = debtsFixture().owned[0]; // 1 Car loan, 8400.00 of 12000.00
const payment = paymentsFixture()[0]; // 201, 300.00, 2026-11-01, "November"

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => vi.useRealTimers());

describe("DebtSheet", () => {
  test("add debt with a blank balance sends null", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "create" }} />);
    expect(screen.getByText("Leave blank to start at the full original amount.")).toBeInTheDocument();
    await u.type(screen.getByLabelText("Name"), "Car loan");
    await u.type(screen.getByLabelText("Original amount owed"), "12000");
    await u.click(screen.getByRole("button", { name: "Add debt" }));
    expect(await screen.findByText("Added Car loan")).toBeInTheDocument();
    expect(sent).toEqual([
      { method: "POST", url: "/api/debts", body: { name: "Car loan", originalPrincipal: 12000, currentBalance: null } },
    ]);
  });

  test("add debt validation", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "create" }} />);
    const submit = screen.getByRole("button", { name: "Add debt" });
    await u.click(submit);
    expect(await screen.findByText("Give the debt a name.")).toBeInTheDocument();
    await u.type(screen.getByLabelText("Name"), "Car loan");
    await u.type(screen.getByLabelText("Original amount owed"), "0");
    await u.click(submit);
    expect(await screen.findByText("Enter the original amount owed.")).toBeInTheDocument();
    await u.clear(screen.getByLabelText("Original amount owed"));
    await u.type(screen.getByLabelText("Original amount owed"), "500");
    await u.type(screen.getByLabelText(/Current balance/), "-1");
    await u.click(submit);
    expect(await screen.findByText("Balance can't be negative.")).toBeInTheDocument();
    expect(sent).toEqual([]);
  });

  test("edit prefills and re-baselines", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "edit", debt }} />);
    expect(screen.getByText("Edit Car loan")).toBeInTheDocument();
    expect(screen.getByText("Adjust if your records have drifted.")).toBeInTheDocument();
    expect(screen.getByLabelText("Original amount owed")).toHaveValue("12000");
    const bal = screen.getByLabelText(/Current balance/);
    expect(bal).toHaveValue("8400");
    await u.clear(bal);
    await u.type(bal, "8000");
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Saved")).toBeInTheDocument();
    expect(sent).toEqual([
      { method: "PUT", url: "/api/debts/1", body: { name: "Car loan", originalPrincipal: 12000, currentBalance: 8000 } },
    ]);
  });

  test("pay posts dollars with the hint", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "pay", debt }} />);
    expect(screen.getByText("Payment to Car loan")).toBeInTheDocument();
    expect(screen.getByText("$8,400.00")).toBeInTheDocument();
    await u.type(screen.getByLabelText("Amount"), "300");
    await u.click(screen.getByRole("button", { name: "Record payment" }));
    expect(await screen.findByText("Payment recorded")).toBeInTheDocument();
    expect(sent).toEqual([
      { method: "POST", url: "/api/debts/1/pay", body: { amount: 300, date: "2026-11-21", note: null } },
    ]);
  });

  test("a cleared date toasts and never posts", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "pay", debt }} />);
    await u.type(screen.getByLabelText("Amount"), "5");
    await u.clear(screen.getByLabelText("Date"));
    await u.click(screen.getByRole("button", { name: "Record payment" }));
    expect(await screen.findByText("Pick a date.")).toBeInTheDocument();
    expect(sent).toEqual([]);
  });

  test("add debt balance field is blank by default", () => {
    setup();
    renderWithProviders(<Harness mode={{ kind: "create" }} />);
    expect(screen.getByLabelText(/Current balance/)).toHaveAttribute("placeholder", "");
  });

  test("pay rejects bad amounts", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "pay", debt }} />);
    await u.click(screen.getByRole("button", { name: "Record payment" }));
    expect(await screen.findByText("Enter a positive amount.")).toBeInTheDocument();
    expect(sent).toEqual([]);
  });

  test("edit payment shows the available amount", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "payment", debt, payment }} />);
    expect(screen.getByText("Edit payment · Car loan")).toBeInTheDocument();
    expect(screen.getByText("$8,700.00")).toBeInTheDocument();
    expect(screen.getByLabelText("Amount")).toHaveValue("300");
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Saved changes")).toBeInTheDocument();
    expect(sent).toEqual([
      { method: "PUT", url: "/api/debts/payments/201", body: { amount: 300, date: "2026-11-01", note: "November" } },
    ]);
  });

  test("server message verbatim; Enter twice posts once", async () => {
    const detail = "Couldn't record that — the debt may be cleared or unavailable.";
    const sent = setup({ status: 400, detail, delay: 50 });
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "pay", debt }} />);
    await u.type(screen.getByLabelText("Amount"), "300{Enter}{Enter}");
    expect(await screen.findByText(detail)).toBeInTheDocument();
    expect(sent).toHaveLength(1);
  });
});
