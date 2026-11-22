import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { ReconcileTarget } from "../../api/balanceQueries";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { ReconcileSheet } from "./ReconcileSheet";

interface Sent {
  url: string;
  body: Record<string, unknown>;
}

function setup(opts: { status?: number; detail?: string; delay?: number } = {}) {
  const sent: Sent[] = [];
  const handler = (path: string) =>
    http.post(path, async ({ request }) => {
      sent.push({ url: new URL(request.url).pathname, body: (await request.json()) as Record<string, unknown> });
      await new Promise((r) => setTimeout(r, opts.delay ?? 10));
      return opts.status && opts.status !== 200
        ? HttpResponse.json({ title: "Bad", detail: opts.detail }, { status: opts.status })
        : new HttpResponse(null, { status: 204 });
    });
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    handler("/api/accounts/reconcile-checking"),
    handler("/api/savings/:id/reconcile"),
    handler("/api/debts/:id/reconcile"),
  );
  return sent;
}

function Harness({ target, onClosed }: { target: ReconcileTarget; onClosed?: () => void }) {
  const [t, setT] = useState<ReconcileTarget | null>(target);
  return (
    <ReconcileSheet
      target={t}
      onClose={() => {
        setT(null);
        onClosed?.();
      }}
    />
  );
}

const checking: ReconcileTarget = { kind: "checking", currentMinor: 245000 };
const goal: ReconcileTarget = { kind: "savings", id: 1, name: "Emergency fund", currentMinor: 420000 };
const debt: ReconcileTarget = { kind: "debt", id: 1, name: "Car loan", currentMinor: 840000 };

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => vi.useRealTimers());

describe("ReconcileSheet", () => {
  test("checking: prefilled, accepts a negative balance", async () => {
    const sent = setup();
    const u = userEvent.setup();
    const onClosed = vi.fn();
    renderWithProviders(<Harness target={checking} onClosed={onClosed} />);
    expect(screen.getByText("Reconcile checking")).toBeInTheDocument();
    const input = screen.getByLabelText("Actual balance");
    expect(input).toHaveValue(2450);
    expect((input as HTMLInputElement).value).toBe("2450.00");
    await u.clear(input);
    await u.type(input, "-120.50");
    await u.click(screen.getByRole("button", { name: "Reconcile" }));
    expect(await screen.findByText("Checking reconciled")).toBeInTheDocument();
    expect(sent).toEqual([{ url: "/api/accounts/reconcile-checking", body: { actualBalance: -120.5, date: "2026-11-21" } }]);
    expect(onClosed).toHaveBeenCalled();
  });

  test("a cleared date toasts and never posts", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness target={checking} />);
    await u.clear(screen.getByLabelText("Date"));
    await u.click(screen.getByRole("button", { name: "Reconcile" }));
    expect(await screen.findByText("Pick a date.")).toBeInTheDocument();
    expect(sent).toEqual([]);
  });

  test("goal: rejects a negative balance without posting", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness target={goal} />);
    expect(screen.getByText("Reconcile · Emergency fund")).toBeInTheDocument();
    const input = screen.getByLabelText("Actual balance");
    await u.clear(input);
    await u.type(input, "-1");
    await u.click(screen.getByRole("button", { name: "Reconcile" }));
    expect(await screen.findByText("Balance can't be negative.")).toBeInTheDocument();
    expect(sent).toHaveLength(0);
  });

  test("blank or text shows 'Enter the actual balance.'", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness target={goal} />);
    await u.clear(screen.getByLabelText("Actual balance"));
    await u.click(screen.getByRole("button", { name: "Reconcile" }));
    expect(await screen.findByText("Enter the actual balance.")).toBeInTheDocument();
    await u.type(screen.getByLabelText("Actual balance"), "abc");
    await u.click(screen.getByRole("button", { name: "Reconcile" }));
    expect(screen.getAllByText("Enter the actual balance.").length).toBeGreaterThan(0);
    expect(sent).toHaveLength(0);
  });

  test("debt posts to the debt endpoint and shows the hint", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness target={debt} />);
    const hint = screen.getByText(/Currently tracked:/);
    expect(hint).toHaveTextContent("$8,400.00");
    expect(hint).toHaveTextContent("we adjust the debt");
    await u.click(screen.getByRole("button", { name: "Reconcile" }));
    expect(await screen.findByText("Debt reconciled")).toBeInTheDocument();
    expect(sent).toEqual([{ url: "/api/debts/1/reconcile", body: { actualBalance: 8400, date: "2026-11-21" } }]);
  });

  test("server message is shown verbatim and the sheet stays open", async () => {
    setup({ status: 400, detail: "Couldn't reconcile checking." });
    const u = userEvent.setup();
    const onClosed = vi.fn();
    renderWithProviders(<Harness target={checking} onClosed={onClosed} />);
    await u.click(screen.getByRole("button", { name: "Reconcile" }));
    expect(await screen.findByText("Couldn't reconcile checking.")).toBeInTheDocument();
    expect(onClosed).not.toHaveBeenCalled();
    expect(screen.getByLabelText("Actual balance")).toBeInTheDocument();
  });

  test("double submit posts once", async () => {
    const sent = setup({ delay: 80 });
    const u = userEvent.setup();
    renderWithProviders(<Harness target={checking} />);
    screen.getByLabelText("Actual balance").focus();
    await u.keyboard("{Enter}{Enter}");
    expect(await screen.findByText("Checking reconciled")).toBeInTheDocument();
    expect(sent).toHaveLength(1);
  });
});
