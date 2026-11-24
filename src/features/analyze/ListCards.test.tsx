import { describe, expect, it } from "vitest";
import { screen, within } from "@testing-library/react";
import { emptyReportsFixture, reportsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { HabitsCard, MerchantsCard, SubscriptionsCard, WeekdayCard } from "./ListCards";

const ROUTE = "/money/analyze?m=2026-11";
const data = reportsFixture(6);

describe("ListCards", () => {
  it("merchants list", () => {
    renderWithProviders(<MerchantsCard merchants={data.merchants} />, { route: ROUTE });
    expect(screen.getByRole("heading", { name: "Top merchants" })).toBeInTheDocument();
    expect(screen.queryByText("Who gets the most")).not.toBeInTheDocument();
    const items = screen.getAllByRole("listitem");
    expect(items).toHaveLength(3);
    const first = within(items[0]);
    expect(first.getByText("1")).toBeInTheDocument();
    expect(first.getByText("Fresh Market")).toBeInTheDocument();
    expect(first.getByText("Groceries · 14× · avg $70.00")).toBeInTheDocument();
    expect(first.getByText("$980.00")).toBeInTheDocument();
  });

  it("weekday bars, max highlighted, no sentence", () => {
    renderWithProviders(<WeekdayCard avg={data.weekdayAvgMinor} />, { route: ROUTE });
    expect(screen.getByRole("heading", { name: "By weekday" })).toBeInTheDocument();
    expect(screen.queryByText("Average spend per day")).not.toBeInTheDocument();
    const list = screen.getByRole("list", { name: "Average spend by weekday" });
    expect(within(list).getAllByRole("listitem")).toHaveLength(7);
    const sat = screen.getByText("Saturday $74.00 (highest)").closest("li")!;
    expect(within(sat).getByText("Sat")).toBeInTheDocument();
    expect(within(sat).getByText("$74")).toBeInTheDocument();
    expect(screen.getByText("Sunday $41.00")).toBeInTheDocument();
    expect(screen.queryByText(/You spend the most on/)).not.toBeInTheDocument();
    expect(list.querySelectorAll("[class*=barTop]")).toHaveLength(1);
    expect(sat.querySelector("[class*=barTop]")).not.toBeNull();
  });

  it("subscriptions and habits", () => {
    renderWithProviders(
      <>
        <SubscriptionsCard subscriptions={data.subscriptions} monthlyMinor={data.monthlyDripMinor} />
        <HabitsCard habits={data.habits} monthlyMinor={data.monthlyHabitsMinor} />
      </>,
      { route: ROUTE },
    );
    expect(screen.getByText("$191.99/mo")).toBeInTheDocument();
    expect(screen.queryByText(/Recurring bills/)).not.toBeInTheDocument();
    expect(screen.getByText("Streaming")).toBeInTheDocument();
    expect(screen.getAllByText("Monthly").length).toBeGreaterThan(0);
    expect(screen.getByText("$16.99")).toBeInTheDocument();
    expect(screen.getByText("$36.00/mo")).toBeInTheDocument();
    expect(screen.queryByText(/Repeat buys/)).not.toBeInTheDocument();
    expect(screen.getByText("Coffee")).toBeInTheDocument();
    expect(screen.getByText("18× · $432.00/yr")).toBeInTheDocument();
    expect(screen.getByText("$36.00")).toBeInTheDocument();
  });

  it("subscriptions shows at most 6 rows but the full count", () => {
    const subs = Array.from({ length: 8 }, (_, i) => ({
      name: `Service ${i + 1}`,
      monthlyCostMinor: 1000,
      frequencyLabel: "Monthly",
    }));
    renderWithProviders(<SubscriptionsCard subscriptions={subs} monthlyMinor={8000} />, { route: ROUTE });
    expect(screen.getAllByRole("listitem")).toHaveLength(6);
    expect(screen.getByText("8")).toBeInTheDocument();
  });

  it("empty window: subscriptions and habits render nothing, others stay short", () => {
    const e = emptyReportsFixture();
    const { unmount } = renderWithProviders(
      <>
        <SubscriptionsCard subscriptions={e.subscriptions} monthlyMinor={0} />
        <HabitsCard habits={e.habits} monthlyMinor={0} />
      </>,
      { route: ROUTE },
    );
    expect(screen.queryByRole("heading")).not.toBeInTheDocument();
    unmount();
    renderWithProviders(
      <>
        <MerchantsCard merchants={e.merchants} />
        <WeekdayCard avg={e.weekdayAvgMinor} />
      </>,
      { route: ROUTE },
    );
    expect(screen.getByText("No merchants yet")).toBeInTheDocument();
    expect(screen.getByText("No spending yet")).toBeInTheDocument();
    expect(document.body.innerHTML).not.toMatch(/NaN|Infinity/);
  });
});
