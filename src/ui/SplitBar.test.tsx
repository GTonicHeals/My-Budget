import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import { splitModel } from "../features/analyze/analysis";
import { reportsFixture } from "../test/fixtures";
import { SplitBar } from "./SplitBar";

function setup() {
  const { segments } = splitModel(reportsFixture(6).categories);
  render(<SplitBar segments={segments} ariaLabel="This month by category" />);
  return segments;
}

describe("SplitBar", () => {
  it("renders segments and legend", () => {
    const segments = setup();
    expect(screen.getByRole("img", { name: "This month by category" })).toBeInTheDocument();
    expect(segments.length).toBe(6);
    expect(screen.getAllByLabelText(/\(\d+%\)$/).length).toBe(6);
    const legend = within(screen.getByRole("list", { name: "Legend" }));
    expect(legend.getByText("Groceries")).toBeInTheDocument();
    expect(legend.getByText("$412.00")).toBeInTheDocument();
    expect(legend.getByText("30%")).toBeInTheDocument();
    expect(legend.getByText("Other")).toBeInTheDocument();
    expect(legend.getByText("$215.00")).toBeInTheDocument();
    expect(legend.getByText("16%")).toBeInTheDocument();
  });

  it("focus on a segment shows its tooltip", async () => {
    setup();
    await userEvent.tab();
    expect(screen.getByRole("tooltip")).toHaveTextContent("Groceries: $412.00 (30%)");
  });

  it("renders nothing for empty segments", () => {
    const { container } = render(<SplitBar segments={[]} ariaLabel="x" />);
    expect(container).toBeEmptyDOMElement();
  });
});
