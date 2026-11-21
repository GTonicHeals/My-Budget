import { act, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { renderWithProviders } from "../test/render";
import { useMonth } from "./MonthContext";

function Probe() {
  const { year, month, label, prev } = useMonth();
  return (
    <div>
      <span data-testid="v">{year}-{month}</span>
      <span data-testid="l">{label}</span>
      <button onClick={prev}>prev</button>
    </div>
  );
}

describe("MonthContext", () => {
  it("reads ?m= initially", () => {
    renderWithProviders(<Probe />, { route: "/money?m=2026-03" });
    expect(screen.getByTestId("v")).toHaveTextContent("2026-3");
    expect(screen.getByTestId("l")).toHaveTextContent("March 2026");
  });

  it("prev() from January rolls to December of the previous year", () => {
    renderWithProviders(<Probe />, { route: "/money?m=2026-01" });
    act(() => screen.getByText("prev").click());
    expect(screen.getByTestId("v")).toHaveTextContent("2025-12");
  });

  it("falls back to today for an invalid value", () => {
    renderWithProviders(<Probe />, { route: "/money?m=abc" });
    const now = new Date();
    expect(screen.getByTestId("v")).toHaveTextContent(`${now.getFullYear()}-${now.getMonth() + 1}`);
  });
});
