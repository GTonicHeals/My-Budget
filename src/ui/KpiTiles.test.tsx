import { render, screen, within } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { KpiTiles } from "./KpiTiles";

describe("KpiTiles", () => {
  it("renders tiles with tone classes", () => {
    render(
      <KpiTiles
        label="Goal totals"
        tiles={[
          { label: "Saved", value: "52%", meta: "all goals met", tone: "up" },
          { label: "Owed", value: "$10.00", meta: "behind", tone: "down" },
          { label: "Plain", value: "3", meta: "none", tone: null },
        ]}
      />,
    );
    const region = screen.getByRole("region", { name: "Goal totals" });
    expect(within(region).getByText("52%")).toBeInTheDocument();
    expect(within(region).getByText("all goals met").className).toMatch(/up/);
    expect(within(region).getByText("behind").className).toMatch(/down/);
    expect(within(region).getByText("none").className).not.toMatch(/up|down/);
  });
});
