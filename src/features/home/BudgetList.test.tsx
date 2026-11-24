import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { monthFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { BudgetList } from "./BudgetList";

function setup(onOpenCategory: (id: number) => void = () => {}) {
  return renderWithProviders(<BudgetList month={monthFixture()} onOpenCategory={onOpenCategory} />);
}

describe("BudgetList", () => {
  it("renders groups in order as section headings", () => {
    setup();
    const heads = screen.getAllByRole("heading", { level: 2 }).map((h) => h.textContent);
    expect(heads).toEqual(["Essentials", "Lifestyle", "Goals"]);
    expect(screen.getByText("No budget")).toBeInTheDocument();
  });

  it("each category is one row button with a progress bar and no underlined amount", () => {
    const { container } = setup();
    expect(screen.getByRole("button", { name: /Groceries/ })).toBeInTheDocument();
    expect(screen.getByRole("progressbar", { name: /Groceries/ })).toBeInTheDocument();
    expect(container.querySelector("u")).toBeNull();
    expect(screen.queryByRole("spinbutton")).toBeNull();
  });

  it("tapping a row opens the category", async () => {
    const onOpen = vi.fn();
    setup(onOpen);
    await userEvent.click(screen.getByRole("button", { name: /Groceries/ }));
    await waitFor(() => expect(onOpen).toHaveBeenCalledWith(3));
  });

  it("shows remaining in over tone", () => {
    setup();
    expect(screen.getByText(/\$70 over/).className).toMatch(/over/);
  });

  it("shows the weekly line under a category that has one, in its tone", () => {
    renderWithProviders(
      <BudgetList
        month={monthFixture()}
        onOpenCategory={() => {}}
        weekHints={new Map([[3, { text: "This week $800 of $233 · $567 over", tone: "over" as const }]])}
      />,
    );
    const line = screen.getByText("This week $800 of $233 · $567 over");
    expect(line.className).toMatch(/over/);
    expect(screen.getAllByText(/^This week/)).toHaveLength(1);
  });

  it("no weekly line without hints", () => {
    setup();
    expect(screen.queryByText(/^This week/)).toBeNull();
  });
});
