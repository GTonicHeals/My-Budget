import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { contributionsFixture, savingsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { GoalSheet, type GoalSheetMode } from "./GoalSheet";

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
    handler("post", "/api/savings"),
    handler("put", "/api/savings/contributions/:id"),
    handler("put", "/api/savings/:id"),
    handler("post", "/api/savings/:id/adjust"),
  );
  return sent;
}

function Harness({ mode, onClosed }: { mode: GoalSheetMode; onClosed?: () => void }) {
  const [m, setM] = useState<GoalSheetMode | null>(mode);
  return (
    <GoalSheet
      mode={m}
      onClose={() => {
        setM(null);
        onClosed?.();
      }}
    />
  );
}

const goal = savingsFixture().accounts[0]; // 1 Emergency fund, 4200.00, target 10000
const entry = contributionsFixture()[3]; // 104, -10000, 2026-09-20, null note

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => vi.useRealTimers());

describe("GoalSheet", () => {
  test("create sends a null target when blank", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "create" }} />);
    expect(screen.getByText("New goal")).toBeInTheDocument();
    expect(screen.getByText("Leave blank for an open-ended goal with no target.")).toBeInTheDocument();
    await u.type(screen.getByLabelText("Goal name"), "Holiday");
    await u.click(screen.getByRole("button", { name: "Create goal" }));
    expect(await screen.findByText("Created Holiday")).toBeInTheDocument();
    expect(sent).toEqual([{ method: "POST", url: "/api/savings", body: { name: "Holiday", target: null } }]);
  });

  test("create requires a name", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "create" }} />);
    await u.type(screen.getByLabelText("Goal name"), "  ");
    await u.click(screen.getByRole("button", { name: "Create goal" }));
    expect(await screen.findByText("Give the goal a name.")).toBeInTheDocument();
    expect(sent).toHaveLength(0);
  });

  test("edit prefills and can clear the target", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "edit", goal }} />);
    expect(screen.getByText("Edit Emergency fund")).toBeInTheDocument();
    expect(screen.getByLabelText("Goal name")).toHaveValue("Emergency fund");
    const target = screen.getByLabelText(/Target/);
    expect(target).toHaveValue("10000");
    await u.clear(target);
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Saved")).toBeInTheDocument();
    expect(sent).toEqual([{ method: "PUT", url: "/api/savings/1", body: { name: "Emergency fund", target: null } }]);
  });

  test("deposit and withdraw post dollars", async () => {
    const sent = setup();
    const u = userEvent.setup();
    const { unmount } = renderWithProviders(<Harness mode={{ kind: "deposit", goal }} />);
    expect(screen.getByText("Deposit to Emergency fund")).toBeInTheDocument();
    expect(screen.getByText(/Current balance:/)).toHaveTextContent("$4,200.00");
    await u.type(screen.getByLabelText("Amount"), "25.50");
    await u.type(screen.getByLabelText(/Note/), "  ");
    await u.click(screen.getByRole("button", { name: "Deposit" }));
    expect(await screen.findByText("Deposit recorded")).toBeInTheDocument();
    expect(sent[0]).toEqual({
      method: "POST",
      url: "/api/savings/1/adjust",
      body: { amount: 25.5, date: "2026-11-21", isWithdrawal: false, note: null },
    });
    unmount();

    renderWithProviders(<Harness mode={{ kind: "withdraw", goal }} />);
    expect(screen.getByText("Withdraw from Emergency fund")).toBeInTheDocument();
    await u.type(screen.getByLabelText("Amount"), "10");
    await u.type(screen.getByLabelText(/Note/), " Fees ");
    await u.click(screen.getByRole("button", { name: "Withdraw" }));
    expect(await screen.findByText("Withdrawal recorded")).toBeInTheDocument();
    expect(sent[1].body).toEqual({ amount: 10, date: "2026-11-21", isWithdrawal: true, note: "Fees" });
  });

  test("a cleared date toasts and never posts", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "deposit", goal }} />);
    await u.type(screen.getByLabelText("Amount"), "5");
    await u.clear(screen.getByLabelText("Date"));
    await u.click(screen.getByRole("button", { name: "Deposit" }));
    expect(await screen.findByText("Pick a date.")).toBeInTheDocument();
    expect(sent).toEqual([]);
  });

  test.each(["", "0", "-5", "abc"])("deposit rejects %j", async (raw) => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "deposit", goal }} />);
    if (raw) await u.type(screen.getByLabelText("Amount"), raw);
    await u.click(screen.getByRole("button", { name: "Deposit" }));
    expect(await screen.findByText("Enter a positive amount.")).toBeInTheDocument();
    expect(sent).toHaveLength(0);
  });

  test("edit entry preselects the direction and keeps the note", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "entry", goal, entry }} />);
    expect(screen.getByText("Edit entry · Emergency fund")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Withdraw" })).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByRole("button", { name: "Deposit" })).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByLabelText("Amount")).toHaveValue("100");
    expect(screen.getByLabelText("Date")).toHaveValue("2026-09-20");
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Saved changes")).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: "PUT",
        url: "/api/savings/contributions/104",
        body: { amount: 100, date: "2026-09-20", isWithdrawal: true, note: null },
      },
    ]);
  });

  test("server message is shown verbatim and the sheet stays open", async () => {
    setup({ status: 400, detail: "Not enough in this goal." });
    const u = userEvent.setup();
    const onClosed = vi.fn();
    renderWithProviders(<Harness mode={{ kind: "withdraw", goal }} onClosed={onClosed} />);
    await u.type(screen.getByLabelText("Amount"), "99999");
    await u.click(screen.getByRole("button", { name: "Withdraw" }));
    expect(await screen.findByText("Not enough in this goal.")).toBeInTheDocument();
    expect(onClosed).not.toHaveBeenCalled();
  });

  test("Enter twice posts once", async () => {
    const sent = setup({ delay: 80 });
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "deposit", goal }} />);
    await u.type(screen.getByLabelText("Amount"), "5");
    await u.keyboard("{Enter}{Enter}");
    expect(await screen.findByText("Deposit recorded")).toBeInTheDocument();
    expect(sent).toHaveLength(1);
  });
});
