import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { HistoryList } from "./HistoryList";

const rows = [
  { id: 101, dateText: "Nov 20", label: "Deposit", note: "Birthday", amountText: "+$500.00", tone: "pos" as const, editable: true },
  { id: 102, dateText: "Nov 19", label: "Reconciliation", note: null, amountText: "−$50.00", tone: "neg" as const, editable: false },
];

describe("HistoryList", () => {
  it("shows loading, error and empty states", () => {
    const { rerender } = render(<HistoryList state="loading" rows={[]} emptyText="Nothing yet." onEdit={() => {}} />);
    expect(screen.getByText("Loading…")).toBeInTheDocument();
    rerender(<HistoryList state="error" rows={[]} emptyText="Nothing yet." onEdit={() => {}} />);
    expect(screen.getByText("Couldn't load this history.")).toBeInTheDocument();
    rerender(<HistoryList state="ready" rows={[]} emptyText="Nothing yet." onEdit={() => {}} />);
    expect(screen.getByText("Nothing yet.")).toBeInTheDocument();
  });
  it("renders rows and edits only editable ones", async () => {
    const onEdit = vi.fn();
    render(<HistoryList state="ready" rows={rows} emptyText="x" onEdit={onEdit} />);
    expect(screen.getByText("+$500.00").className).toMatch(/pos/);
    expect(screen.getByText("−$50.00").className).toMatch(/neg/);
    expect(screen.getByText("Birthday")).toHaveAttribute("title", "Birthday");
    const btns = screen.getAllByRole("button", { name: "Edit entry" });
    expect(btns).toHaveLength(1);
    await userEvent.click(btns[0]);
    expect(onEdit).toHaveBeenCalledWith(101);
  });
});
