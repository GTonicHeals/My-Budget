import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useState } from "react";
import { describe, expect, test } from "vitest";
import type { SavingsState } from "../../api/types";
import { savingsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { TransferSheet } from "./TransferSheet";

function setup(opts: { status?: number; detail?: string } = {}) {
  const sent: Record<string, unknown>[] = [];
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.post("/api/savings/transfer", async ({ request }) => {
      sent.push((await request.json()) as Record<string, unknown>);
      return opts.status && opts.status !== 200
        ? HttpResponse.json({ title: "Bad", detail: opts.detail }, { status: opts.status })
        : new HttpResponse(null, { status: 204 });
    }),
  );
  return sent;
}

function Harness({ state }: { state: SavingsState }) {
  const [open, setOpen] = useState(true);
  return <TransferSheet open={open} state={state} onClose={() => setOpen(false)} />;
}

const optionTexts = (sel: HTMLElement) => within(sel).getAllByRole("option").map((o) => o.textContent);

describe("TransferSheet", () => {
  test("allocates from checking by default", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness state={savingsFixture()} />);
    expect(screen.getByText("Transfer / allocate")).toBeInTheDocument();
    const from = screen.getByLabelText("From") as HTMLSelectElement;
    expect(from.selectedOptions[0]).toHaveTextContent("Checking · $2,450.00 available");
    expect((screen.getByLabelText("To (goal)") as HTMLSelectElement).selectedOptions[0]).toHaveTextContent("Emergency fund");
    await u.type(screen.getByLabelText("Amount"), "100");
    await u.click(screen.getByRole("button", { name: "Move funds" }));
    expect(await screen.findByText("Transfer complete")).toBeInTheDocument();
    expect(sent).toEqual([{ sourceKind: "Checking", fromAccountId: 0, toAccountId: 1, amount: 100, memo: null }]);
  });

  test("choosing a goal as the source removes it from To", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness state={savingsFixture()} />);
    await u.selectOptions(screen.getByLabelText("From"), "Savings:1");
    const to = screen.getByLabelText("To (goal)") as HTMLSelectElement;
    expect(optionTexts(to)).toEqual(["Holiday", "Rainy day", "House deposit · Sam"]);
    expect(to.value).toBe("2");
    expect(screen.getByText(/Up to/)).toHaveTextContent("$4,200.00");
    await u.type(screen.getByLabelText("Amount"), "5");
    await u.click(screen.getByRole("button", { name: "Move funds" }));
    expect(await screen.findByText("Transfer complete")).toBeInTheDocument();
    expect(sent[0]).toMatchObject({ sourceKind: "Savings", fromAccountId: 1, toAccountId: 2 });
  });

  test("view-only goal is neither a source nor a destination", () => {
    setup();
    renderWithProviders(<Harness state={savingsFixture()} />);
    for (const sel of [screen.getByLabelText("From"), screen.getByLabelText("To (goal)")]) {
      expect(optionTexts(sel).join("|")).not.toContain("Sam's car");
    }
  });

  test("no eligible destination blocks submit", async () => {
    const sent = setup();
    const u = userEvent.setup();
    const s = savingsFixture();
    renderWithProviders(<Harness state={{ ...s, checkingMinor: 0, destinations: [s.destinations[0]] }} />);
    await u.selectOptions(screen.getByLabelText("From"), "Savings:1");
    const to = screen.getByLabelText("To (goal)") as HTMLSelectElement;
    expect(optionTexts(to)).toEqual(["No eligible goal"]);
    await u.type(screen.getByLabelText("Amount"), "5");
    await u.click(screen.getByRole("button", { name: "Move funds" }));
    expect(await screen.findByText("Pick a destination goal.")).toBeInTheDocument();
    expect(sent).toHaveLength(0);
  });

  test("bad amount never posts", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness state={savingsFixture()} />);
    await u.click(screen.getByRole("button", { name: "Move funds" }));
    expect(await screen.findByText("Enter a positive amount.")).toBeInTheDocument();
    expect(sent).toHaveLength(0);
  });

  test("server message verbatim", async () => {
    setup({ status: 400, detail: "Insufficient funds in the source account." });
    const u = userEvent.setup();
    renderWithProviders(<Harness state={savingsFixture()} />);
    await u.type(screen.getByLabelText("Amount"), "99999");
    await u.type(screen.getByLabelText(/Memo/), "x");
    await u.click(screen.getByRole("button", { name: "Move funds" }));
    expect(await screen.findByText("Insufficient funds in the source account.")).toBeInTheDocument();
  });
});
