import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { billsFixture } from "../../test/fixtures";
import { UpcomingBills } from "./UpcomingBills";

describe("UpcomingBills", () => {
  it("renders bills in received order with local dates, category and amount", () => {
    render(<UpcomingBills bills={billsFixture()} />);
    expect(screen.getByText("Upcoming bills")).toBeInTheDocument();
    const rows = screen.getAllByRole("listitem");
    expect(rows).toHaveLength(3);
    expect(rows[0]).toHaveTextContent("Internet");
    expect(rows[1]).toHaveTextContent("Streaming");
    expect(rows[2]).toHaveTextContent("Dec 1 · Rent");
    expect(rows[2]).toHaveTextContent("$1,500.00");
  });

  it("shows the empty message", () => {
    render(<UpcomingBills bills={[]} />);
    expect(screen.getByText("No bills in the next 45 days.")).toBeInTheDocument();
  });
});
