import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { describe, expect, test, vi } from "vitest";
import { contributionsFixture, savingsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { GoalCard } from "./GoalCard";

const state = savingsFixture();
const goalById = (id: number) => state.accounts.find((a) => a.id === id)!;

function setup(id: number, over: { accounts?: typeof state.accounts } = {}) {
  const onAction = vi.fn();
  const onEditEntry = vi.fn();
  let gets = 0;
  server.use(
    http.get("/api/savings/:id/contributions", () => {
      gets++;
      return HttpResponse.json(contributionsFixture());
    }),
  );
  const goal = over.accounts?.[0] ?? goalById(id);
  renderWithProviders(<GoalCard goal={goal} state={state} onAction={onAction} onEditEntry={onEditEntry} />);
  return { onAction, onEditEntry, gets: () => gets, goal };
}

describe("GoalCard", () => {
  test("owned goal: balance, meta, bar and all actions", () => {
    setup(1);
    const card = screen.getByRole("article", { name: "Emergency fund" });
    expect(within(card).getByText("$4,200.00")).toBeInTheDocument();
    expect(within(card).getByText(/of \$10,000\.00/)).toBeInTheDocument();
    expect(within(card).getByText("42% funded · $5,800.00 to go")).toBeInTheDocument();
    const bar = within(card).getByRole("progressbar", { name: "Emergency fund progress" });
    expect(bar).toHaveAttribute("aria-valuenow", "42");
    expect(bar).toHaveAttribute("aria-valuemin", "0");
    expect(bar).toHaveAttribute("aria-valuemax", "100");
    for (const n of ["Deposit", "Withdraw", "Edit Emergency fund goal", "Reconcile Emergency fund", "Archive Emergency fund"]) {
      expect(within(card).getByRole("button", { name: n })).toBeInTheDocument();
    }
    expect(within(card).getByRole("button", { name: "Withdraw" })).toBeEnabled();
  });

  test("open-ended and funded goals", () => {
    const { unmount } = renderOpen(3);
    expect(screen.getByText("$320.00")).toBeInTheDocument();
    expect(screen.getByText(/saved/)).toBeInTheDocument();
    expect(screen.queryByRole("progressbar")).not.toBeInTheDocument();
    unmount();
    setup(2);
    expect(screen.getByText("Funded")).toBeInTheDocument();
    expect(screen.getByText("Goal reached")).toBeInTheDocument();
    expect(screen.getByRole("progressbar")).toHaveAttribute("aria-valuenow", "100");
  });

  test("editor-shared goal has money actions but no manage actions", () => {
    setup(4);
    expect(screen.getByRole("button", { name: "Deposit" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Edit House deposit goal" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Reconcile House deposit" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Archive House deposit" })).not.toBeInTheDocument();
  });

  test("view-only goal has no write actions and no entry edit", async () => {
    setup(5);
    expect(screen.getByText("View only")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Deposit" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Withdraw" })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Activity" }));
    expect(await screen.findByText("+$500.00")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Edit entry" })).not.toBeInTheDocument();
  });

  test("withdraw disabled at zero balance", () => {
    const zero = { ...goalById(1), balanceMinor: 0 };
    setup(1, { accounts: [zero] });
    expect(screen.getByRole("button", { name: "Withdraw" })).toBeDisabled();
  });

  test("activity loads lazily and edits manual entries", async () => {
    const { gets, onEditEntry, goal } = setup(1);
    expect(gets()).toBe(0);
    const toggle = screen.getByRole("button", { name: "Activity" });
    expect(toggle).toHaveAttribute("aria-expanded", "false");
    await userEvent.click(toggle);
    expect(toggle).toHaveAttribute("aria-expanded", "true");
    expect(await screen.findByText("+$500.00")).toBeInTheDocument();
    expect(screen.getByText("Reconciled")).toBeInTheDocument();
    expect(screen.getByText("−$50.00")).toBeInTheDocument();
    expect(gets()).toBe(1);
    await userEvent.click(screen.getAllByRole("button", { name: "Edit entry" })[0]);
    expect(onEditEntry).toHaveBeenCalledWith(goal, contributionsFixture()[0]);
  });

  test("action buttons call onAction", async () => {
    const { onAction, goal } = setup(1);
    await userEvent.click(screen.getByRole("button", { name: "Deposit" }));
    expect(onAction).toHaveBeenCalledWith("deposit", goal);
    await userEvent.click(screen.getByRole("button", { name: "Archive Emergency fund" }));
    expect(onAction).toHaveBeenCalledWith("archive", goal);
  });
});

function renderOpen(id: number) {
  const onAction = vi.fn();
  return renderWithProviders(<GoalCard goal={goalById(id)} state={state} onAction={onAction} onEditEntry={vi.fn()} />);
}
