import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { monthFixture } from "../../test/fixtures";
import { InsightCard } from "./InsightCard";
import { pickInsight } from "./insight";
import { monthTiming } from "./timing";

const insight = pickInsight(monthFixture(), monthTiming(2026, 11, new Date(2026, 10, 21)));
const handlers = () => ({ onRaise: vi.fn(), onView: vi.fn(), onSetUp: vi.fn() });

describe("InsightCard", () => {
  it("renders title, bold parts and calls onRaise / onView", async () => {
    const h = handlers();
    const { container } = render(<InsightCard insight={insight} readOnly={false} {...h} />);
    expect(screen.getByText("Over budget")).toBeInTheDocument();
    expect(container.querySelector("strong")?.textContent).toBe("Dining");
    await userEvent.click(screen.getByRole("button", { name: /Raise budget to \$320/ }));
    expect(h.onRaise).toHaveBeenCalledWith(5, 320);
    await userEvent.click(screen.getByRole("button", { name: "View transactions" }));
    expect(h.onView).toHaveBeenCalledWith(5);
  });

  it("readOnly hides raise and view buttons", () => {
    render(<InsightCard insight={insight} readOnly {...handlers()} />);
    expect(screen.queryByRole("button")).toBeNull();
  });

  it("start insight offers Set up budgets, hidden when readOnly", async () => {
    const start = { kind: "start" as const, title: "Start your budget", body: ["x"] };
    const h = handlers();
    const { unmount } = render(<InsightCard insight={start} readOnly={false} {...h} />);
    await userEvent.click(screen.getByRole("button", { name: "Set up budgets" }));
    expect(h.onSetUp).toHaveBeenCalled();
    unmount();
    render(<InsightCard insight={start} readOnly {...handlers()} />);
    expect(screen.queryByRole("button")).toBeNull();
  });
});
