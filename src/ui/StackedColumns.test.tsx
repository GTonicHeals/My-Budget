import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { stackCategories } from "../features/home/stack";
import { reportsFixture } from "../test/fixtures";
import { StackedColumns } from "./StackedColumns";

function setup() {
  const r = reportsFixture(6);
  const series = stackCategories(r.categories);
  const labels = r.trend.map((t) => t.label);
  const utils = render(<StackedColumns labels={labels} series={series} ariaLabel="Spending by month" />);
  return { ...utils, series, labels };
}

describe("StackedColumns", () => {
  it("renders a rect per month and series", () => {
    const { container, series } = setup();
    expect(container.querySelectorAll("[data-segment]").length).toBe(6 * series.length);
    expect(screen.getByRole("img", { name: "Spending by month" })).toBeInTheDocument();
  });

  it("shows a tooltip on hover and hides it on leave", async () => {
    setup();
    const seg = screen.getByLabelText("Nov · Groceries: $412.00 (total $1,384.00)");
    await userEvent.hover(seg);
    expect(screen.getByRole("tooltip")).toHaveTextContent("Nov · Groceries: $412.00 (total $1,384.00)");
    await userEvent.unhover(seg);
    expect(screen.queryByRole("tooltip")).not.toBeInTheDocument();
  });

  it("shows a tooltip on focus and hides on blur", async () => {
    setup();
    const seg = screen.getByLabelText("Nov · Groceries: $412.00 (total $1,384.00)");
    act(() => seg.focus());
    expect(await screen.findByRole("tooltip")).toBeInTheDocument();
    act(() => seg.blur());
    expect(screen.queryByRole("tooltip")).not.toBeInTheDocument();
  });

  it("has a legend and a hidden table with a row per series", () => {
    const { series } = setup();
    expect(screen.getAllByRole("listitem").length).toBe(series.length);
    const table = screen.getByRole("table");
    expect(table.querySelectorAll("tbody tr").length).toBe(series.length);
  });
});
