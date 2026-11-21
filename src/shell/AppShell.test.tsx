import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import App from "../App";
import { renderWithProviders } from "../test/render";

function mockPhone(matches: boolean) {
  vi.spyOn(window, "matchMedia").mockImplementation(
    (query: string) =>
      ({
        matches,
        media: query,
        addEventListener: () => {},
        removeEventListener: () => {},
      }) as unknown as MediaQueryList,
  );
}

afterEach(() => vi.restoreAllMocks());

describe("AppShell desktop", () => {
  it("renders the primary tabs in order", () => {
    renderWithProviders(<App />);
    const nav = screen.getByRole("navigation", { name: "Primary" });
    const links = within(nav).getAllByRole("link").map((a) => a.textContent);
    expect(links).toEqual(["Home", "Activity", "Budgets", "Analyze", "Goals"]);
  });

  it("opens the More menu", async () => {
    renderWithProviders(<App />);
    await userEvent.click(screen.getByRole("button", { name: /More/ }));
    const items = (await screen.findAllByRole("menuitem")).map((i) => i.textContent);
    expect(items).toEqual(["Debts", "Accounts", "Vault", "Family", "Settings", "What's new", "Report a bug", "Sign out"]);
  });

  it("shows a placeholder with a classic link", () => {
    renderWithProviders(<App />, { route: "/money/activity" });
    expect(screen.getByText("Coming soon in the new app.")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Open in the classic app" })).toHaveAttribute("href", "/app#txns");
  });

  it("shows not found for unknown routes", () => {
    renderWithProviders(<App />, { route: "/money/nope" });
    expect(screen.getByText("Page not found")).toBeInTheDocument();
  });
});

describe("AppShell phone", () => {
  it("renders the bottom bar and add button", () => {
    mockPhone(true);
    renderWithProviders(<App />);
    const nav = screen.getByRole("navigation", { name: "Primary" });
    const labels = Array.from(nav.children).map((e) => e.textContent);
    expect(labels).toEqual(["Home", "Activity", "Budgets", "Analyze", "More"]);
    expect(screen.getByRole("button", { name: "Add transaction" })).toBeInTheDocument();
  });
});
