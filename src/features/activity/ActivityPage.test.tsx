import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it } from "vitest";
import App from "../../App";
import { renderWithProviders } from "../../test/render";

describe("ActivityPage", () => {
  it("shows the heading with Transactions current, and Recurring navigates keeping the month", async () => {
    renderWithProviders(<App />, { route: "/money/activity?m=2026-11" });
    expect(screen.getByRole("heading", { name: "Activity", level: 1 })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Transactions" })).toHaveAttribute("aria-current", "page");
    expect(screen.getByRole("link", { name: "Recurring" })).not.toHaveAttribute("aria-current");
    await userEvent.click(screen.getByRole("link", { name: "Recurring" }));
    expect(screen.getByRole("link", { name: "Recurring" })).toHaveAttribute("aria-current", "page");
    expect(screen.getByRole("link", { name: "Recurring" })).toHaveAttribute("href", "/money/activity/recurring?m=2026-11");
    expect(screen.getByRole("link", { name: "Transactions" })).not.toHaveAttribute("aria-current");
  });
});
