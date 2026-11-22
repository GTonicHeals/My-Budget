import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { reportsFixture } from "../test/fixtures";
import { Sparkline } from "./Sparkline";

describe("Sparkline", () => {
  it("draws one bar per month with month titles", () => {
    const r = reportsFixture(6);
    const { container } = render(
      <Sparkline values={r.categories[0].monthlyMinor} labels={r.trend.map((t) => t.label)} color="var(--series-1)" />,
    );
    expect(container.querySelectorAll("rect").length).toBe(6);
    expect(container.querySelector("title")?.textContent).toBe("Jun $379.00");
    expect(container.querySelector("svg")).toHaveAttribute("aria-hidden", "true");
    expect(container.querySelector("svg")).toHaveAttribute("preserveAspectRatio", "none");
  });

  it("with all zeros draws 1-unit bars and no NaN", () => {
    const { container } = render(<Sparkline values={[0, 0, 0]} labels={["A", "B", "C"]} color="red" />);
    container.querySelectorAll("rect").forEach((r) => expect(r.getAttribute("height")).toBe("1"));
    expect(container.innerHTML).not.toMatch(/NaN|Infinity/);
  });
});
