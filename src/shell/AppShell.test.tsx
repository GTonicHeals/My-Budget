import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { http, HttpResponse } from "msw";
import { useLocation } from "react-router";
import App from "../App";
import { categoriesFixture, changelogFixture, emptyAccountsFixture, emptyDebtsFixture, emptyFamilyFixture, emptyReportsFixture, emptySavingsFixture, JOINT_OWNER, SELF_OWNER, settingsFixture, txnPageFixture } from "../test/fixtures";
import { renderWithProviders } from "../test/render";
import { server } from "../test/server";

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

  it("renders Add as a primary Button with a Plus icon", () => {
    renderWithProviders(<App />);
    const add = screen.getByRole("button", { name: "Add" });
    expect(add.className).toMatch(/primary/);
    expect(add.className).toMatch(/md/);
    expect(add.querySelector("svg")).not.toBeNull();
  });

  it("opens the More menu", async () => {
    renderWithProviders(<App />);
    await userEvent.click(screen.getByRole("button", { name: /More/ }));
    const items = (await screen.findAllByRole("menuitem")).map((i) => i.textContent);
    expect(items).toEqual(["Debts", "Accounts", "Vault", "Family", "Settings", "What's new", "Report a bug", "Sign out"]);
  });

  it.each([
    ["/money/vault", "Vault"],
    ["/money/family", "Family"],
    ["/money/settings", "Settings"],
    ["/money/whats-new", "What's new"],
    ["/money/report-bug", "Report a bug"],
  ])("%s is a real page", async (route, label) => {
    server.use(
      http.get("/api/vault", () => HttpResponse.json([])),
      http.get("/api/family", () => HttpResponse.json(emptyFamilyFixture())),
      http.get("/api/settings", () => HttpResponse.json(settingsFixture())),
      http.get("/api/changelog", () => HttpResponse.json(changelogFixture())),
      http.get("/api/bugreports", () => HttpResponse.json([])),
    );
    renderWithProviders(<App />, { route });
    expect(await screen.findByRole("heading", { level: 1, name: label })).toBeInTheDocument();
    expect(screen.queryByText("Coming soon in the new app.")).not.toBeInTheDocument();
  });

  it("hides the month picker on Analyze", () => {
    server.use(http.get("/api/reports", () => HttpResponse.json(emptyReportsFixture())));
    renderWithProviders(<App />, { route: "/money/analyze" });
    expect(screen.queryByRole("button", { name: "Previous month" })).not.toBeInTheDocument();
  });

  it.each(["/money/goals", "/money/debts", "/money/accounts", "/money/vault", "/money/family", "/money/settings", "/money/whats-new", "/money/report-bug"])("hides the month picker on %s", (route) => {
    server.use(
      http.get("/api/savings", () => HttpResponse.json(emptySavingsFixture())),
      http.get("/api/debts", () => HttpResponse.json(emptyDebtsFixture())),
      http.get("/api/accounts", () => HttpResponse.json(emptyAccountsFixture())),
      http.get("/api/vault", () => HttpResponse.json([])),
      http.get("/api/family", () => HttpResponse.json(emptyFamilyFixture())),
      http.get("/api/changelog", () => HttpResponse.json(changelogFixture())),
      http.get("/api/bugreports", () => HttpResponse.json([])),
    );
    renderWithProviders(<App />, { route });
    expect(screen.queryByRole("button", { name: "Previous month" })).not.toBeInTheDocument();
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

  it("puts Add in the header, not a floating button", () => {
    mockPhone(true);
    const { container } = renderWithProviders(<App />);
    const add = screen.getByRole("button", { name: "Add transaction" });
    expect(add.closest("header")).not.toBeNull();
    expect(add).toHaveClass("pm-tap");
    expect(container.querySelector('[class*="fab"]')).toBeNull();
  });

  it("header Add opens the add sheet", async () => {
    mockPhone(true);
    renderWithProviders(<App />);
    await userEvent.click(screen.getByRole("button", { name: "Add transaction" }));
    expect(screen.getByRole("link", { name: "Activity" })).toHaveAttribute("aria-current", "page");
  });

  it.each(["/money/debts", "/money/goals", "/money/settings"])("marks More active on %s", (route) => {
    server.use(
      http.get("/api/savings", () => HttpResponse.json(emptySavingsFixture())),
      http.get("/api/debts", () => HttpResponse.json(emptyDebtsFixture())),
      http.get("/api/settings", () => HttpResponse.json(settingsFixture())),
    );
    mockPhone(true);
    renderWithProviders(<App />, { route });
    expect(screen.getByRole("button", { name: "More" })).toHaveAttribute("aria-current", "page");
  });

  it("does not mark More active on a bottom-bar route", () => {
    mockPhone(true);
    renderWithProviders(<App />, { route: "/money/activity" });
    expect(screen.getByRole("button", { name: "More" })).not.toHaveAttribute("aria-current");
  });

  it("returns focus to More when the More sheet closes", async () => {
    mockPhone(true);
    renderWithProviders(<App />);
    const more = screen.getByRole("button", { name: "More" });
    await userEvent.click(more);
    await screen.findByRole("dialog");
    await userEvent.keyboard("{Escape}");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(more).toHaveFocus();
  });
});

describe("AppShell month", () => {
  it("hides the month picker on Recurring and Budgets categories only", () => {
    const { unmount } = renderWithProviders(<App />, { route: "/money/activity/recurring" });
    expect(screen.queryByRole("button", { name: "Previous month" })).not.toBeInTheDocument();
    unmount();
    renderWithProviders(<App />, { route: "/money/activity" });
    expect(screen.getByRole("button", { name: "Previous month" })).toBeInTheDocument();
  });

  it("hides the month picker on /budgets/categories but not /budgets", () => {
    const { unmount } = renderWithProviders(<App />, { route: "/money/budgets/categories" });
    expect(screen.queryByRole("button", { name: "Previous month" })).not.toBeInTheDocument();
    unmount();
    renderWithProviders(<App />, { route: "/money/budgets" });
    expect(screen.getByRole("button", { name: "Previous month" })).toBeInTheDocument();
  });


  it("keeps the month when navigating via tabs and Add", async () => {
    renderWithProviders(<App />, { route: "/money?m=2026-03" });
    expect(screen.getByText("March 2026")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("link", { name: "Budgets" }));
    expect(screen.getByText("March 2026")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Budgets" })).toHaveAttribute("href", "/money/budgets?m=2026-03");
    await userEvent.click(screen.getByRole("button", { name: "Add" }));
    expect(screen.getByText("March 2026")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Activity" })).toHaveAttribute("aria-current", "page");
  });

  it("prev/next buttons change the month", async () => {
    renderWithProviders(<App />, { route: "/money?m=2026-03" });
    await userEvent.click(screen.getByRole("button", { name: "Previous month" }));
    expect(screen.getByText("February 2026")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Next month" }));
    await userEvent.click(screen.getByRole("button", { name: "Next month" }));
    expect(screen.getByText("April 2026")).toBeInTheDocument();
  });

  it("+ Add on the Transactions tab keeps the owner and filters and defaults the budget to the viewed joint ledger", async () => {
    const owners = [SELF_OWNER, JOINT_OWNER];
    server.use(
      http.get("/api/settings", () => HttpResponse.json(settingsFixture({ owners, jointBudgets: [JOINT_OWNER] }))),
      http.get("/api/categories", () => HttpResponse.json(categoriesFixture())),
      http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
      http.get("/api/transactions", () => HttpResponse.json(txnPageFixture())),
    );
    function Probe() {
      return <output data-testid="loc">{useLocation().search}</output>;
    }
    renderWithProviders(
      <>
        <App />
        <Probe />
      </>,
      { route: "/money/activity?owner=u3&m=2026-11&kind=Income" },
    );
    await screen.findByText("Weekly shop");
    await userEvent.click(screen.getByRole("button", { name: "Add" }));
    const dialog = await screen.findByRole("dialog", { name: "Add transaction" });
    expect(within(dialog).getByLabelText("Budget")).toHaveValue("u3");
    const loc = screen.getByTestId("loc").textContent ?? "";
    expect(loc).toContain("owner=u3");
    expect(loc).toContain("kind=Income");
  });
});
