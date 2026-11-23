import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { useLocation } from "react-router";
import App from "../../App";
import {
  budgetReportFixture,
  categoriesAllFixture,
  JOINT_OWNER,
  lockFixture,
  OTHER_OWNER,
  SELF_OWNER,
  settingsFixture,
} from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";

let reportRequests: URLSearchParams[];

function Probe() {
  const l = useLocation();
  return <output data-testid="loc">{l.pathname + l.search}</output>;
}

function setup(
  route: string,
  owners = [SELF_OWNER],
  reportOver: Parameters<typeof budgetReportFixture>[0] = {},
  settingsOver: Parameters<typeof settingsFixture>[0] = {},
) {
  server.use(
    http.get("/api/settings", () => HttpResponse.json(settingsFixture({ owners, ...settingsOver }))),
    http.get("/api/budget/report", ({ request }) => {
      reportRequests.push(new URL(request.url).searchParams);
      const ownerId = new URL(request.url).searchParams.get("ownerId");
      return HttpResponse.json(budgetReportFixture({ canEdit: ownerId !== "u2", ...reportOver }));
    }),
    http.get("/api/budget/lock", () => HttpResponse.json(lockFixture())),
    http.get("/api/categories/all", () => HttpResponse.json(categoriesAllFixture())),
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
  );
  return renderWithProviders(
    <>
      <App />
      <Probe />
    </>,
    { route },
  );
}
const loc = () => screen.getByTestId("loc").textContent;

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
  reportRequests = [];
});
afterEach(() => vi.useRealTimers());

describe("BudgetsPage", () => {
  test("/money/budgets?m=2026-11 shows heading, subtitle, Plan tab current and the cap table", async () => {
    setup("/money/budgets?m=2026-11");
    expect(await screen.findByRole("heading", { level: 1, name: "Budgets" })).toBeInTheDocument();
    expect(await screen.findByText("November 2026 · Monthly budgets · spending vs. plan, with optional roll-over")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Plan" })).toHaveAttribute("aria-current", "page");
    expect(await screen.findByLabelText("Groceries budget")).toBeInTheDocument();
  });

  test("joint user sees the joint label (spec 11)", async () => {
    setup("/money/budgets?m=2026-11", [SELF_OWNER], {}, {
      joint: { status: "Active", ledgerIsMine: false, partnerName: "Alex" },
    });
    expect(await screen.findByText("Joint budget · with Alex")).toBeInTheDocument();
  });

  test("Categories tab navigates to /budgets/categories?m=2026-11 and shows the board", async () => {
    setup("/money/budgets?m=2026-11");
    await userEvent.click(await screen.findByRole("link", { name: "Categories" }));
    expect(loc()).toBe("/budgets/categories?m=2026-11");
    expect(await screen.findByTitle("Groceries")).toBeInTheDocument();
    expect(screen.getByText("Manage categories · group, create, recolour & archive")).toBeInTheDocument();
  });

  test("search writes ?q=gro and filters; Clear search removes q", async () => {
    setup("/money/budgets?m=2026-11");
    await screen.findByLabelText("Groceries budget");
    await userEvent.type(screen.getByRole("searchbox", { name: "Search categories" }), "gro");
    expect(loc()).toContain("q=gro");
    await waitFor(() => expect(screen.queryByLabelText("Dining budget")).not.toBeInTheDocument());
    expect(screen.getByLabelText("Groceries budget")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Clear search" }));
    expect(loc()).not.toContain("q=");
    expect(await screen.findByLabelText("Dining budget")).toBeInTheDocument();
  });

  test("owners [SELF, JOINT]: chips show; picking Jo requests ownerId=u3 and shows no read-only note", async () => {
    setup("/money/budgets?m=2026-11", [SELF_OWNER, JOINT_OWNER]);
    await screen.findByLabelText("Groceries budget");
    await userEvent.click(screen.getByRole("button", { name: "Jo" }));
    await waitFor(() => expect(reportRequests.some((p) => p.get("ownerId") === "u3")).toBe(true));
    expect(loc()).toContain("owner=u3");
    expect(screen.queryByText("Viewing a shared budget · read-only.")).not.toBeInTheDocument();
  });

  test("non-self owner hides the sub-tabs; /budgets/categories?owner=u2 lands on /budgets?owner=u2", async () => {
    setup("/money/budgets/categories?owner=u2&m=2026-11", [SELF_OWNER, OTHER_OWNER]);
    await screen.findByLabelText("Groceries budget");
    expect(loc()).toContain("/budgets?");
    expect(loc()).not.toContain("/categories");
    expect(loc()).toContain("owner=u2");
    expect(screen.queryByRole("link", { name: "Categories" })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: "Plan" })).not.toBeInTheDocument();
    expect(screen.getByLabelText("Groceries budget")).toBeDisabled();
  });

  test("non-self owner on Categories keeps ?q= when redirecting to Plan", async () => {
    setup("/money/budgets/categories?owner=u2&q=gro&m=2026-11", [SELF_OWNER, OTHER_OWNER]);
    await screen.findByLabelText("Groceries budget");
    expect(loc()).not.toContain("/categories");
    expect(loc()).toContain("owner=u2");
    expect(loc()).toContain("q=gro");
  });

  test("plan empty state 'New category' opens the create sheet on the Categories tab", async () => {
    setup("/money/budgets?m=2026-11", [SELF_OWNER], { rows: [] });
    await userEvent.click(await screen.findByRole("button", { name: "New category" }));
    expect(loc()).toContain("/budgets/categories");
    expect(loc()).toContain("new=1");
    expect(await screen.findByRole("dialog")).toBeInTheDocument();
  });
});
