import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { categoriesFixture, recurringFixture, settingsFixture } from "../../../test/fixtures";
import { renderWithProviders } from "../../../test/render";
import { server } from "../../../test/server";
import { RecurringTab } from "./RecurringTab";

let toggles: { id: string; body: unknown }[];
let deletes: string[];
let toggleStatus: number;

function setup() {
  return renderWithProviders(<RecurringTab />, { route: "/money/activity/recurring" });
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
  toggles = [];
  deletes = [];
  toggleStatus = 204;
  server.use(
    http.get("/api/settings", () => HttpResponse.json(settingsFixture())),
    http.get("/api/recurring", () => HttpResponse.json(recurringFixture())),
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.post("/api/recurring/:id/toggle", async ({ params, request }) => {
      toggles.push({ id: String(params.id), body: await request.json() });
      if (toggleStatus !== 204) return HttpResponse.json({ detail: "That schedule doesn't exist." }, { status: toggleStatus });
      return new HttpResponse(null, { status: 204 });
    }),
    http.delete("/api/recurring/:id", ({ params }) => {
      deletes.push(String(params.id));
      return new HttpResponse(null, { status: 204 });
    }),
  );
});
afterEach(() => vi.useRealTimers());

describe("RecurringTab", () => {
  test("KPIs", async () => {
    setup();
    expect(await screen.findByText("$5,416.67")).toBeInTheDocument();
    expect(screen.getByText("$380.00")).toBeInTheDocument();
    expect(screen.getByText("schedules running")).toBeInTheDocument();
    expect(screen.getByText("Nov 19")).toBeInTheDocument();
    expect(screen.getAllByText("overdue")).toHaveLength(2);
    expect(screen.getByText("4 items")).toBeInTheDocument();
  });

  test("rows", async () => {
    setup();
    await screen.findByText("Salary");
    expect(screen.getByText("Bi-weekly")).toBeInTheDocument();
    expect(screen.getByText("+$2,500.00")).toBeInTheDocument();
    expect(screen.getByText("Rainy day: 10%")).toBeInTheDocument();
    expect(screen.getByText("Car loan: $50.00")).toBeInTheDocument();
    const row = screen.getByText("Streaming").closest("li")!;
    expect(within(row).getByText("Dec 5, 2026")).toBeInTheDocument();
    expect(row).toHaveAttribute("data-inactive", "true");
    expect(within(row).queryByText(/in \d+ days|overdue|today|tomorrow/)).toBeNull();
  });

  test("toggle posts isActive false for Internet and refetches", async () => {
    const user = userEvent.setup();
    setup();
    const sw = await screen.findByRole("switch", { name: "Active: Internet" });
    expect(sw).toHaveAttribute("aria-checked", "true");
    await user.click(sw);
    await waitFor(() => expect(toggles).toEqual([{ id: "2", body: { isActive: false } }]));
  });

  test("toggle 400 toasts verbatim", async () => {
    toggleStatus = 400;
    const user = userEvent.setup();
    setup();
    await user.click(await screen.findByRole("switch", { name: "Active: Internet" }));
    expect(await screen.findByText("That schedule doesn't exist.")).toBeInTheDocument();
  });

  test("delete confirms, sends DELETE, toasts", async () => {
    const user = userEvent.setup();
    setup();
    await user.click(await screen.findByRole("button", { name: "Delete Internet" }));
    expect(screen.getByText("Remove recurring item?")).toBeInTheDocument();
    expect(screen.getByText("Already-posted transactions stay in your ledger.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Remove" }));
    await waitFor(() => expect(deletes).toEqual(["2"]));
    expect(await screen.findByText("Recurring item removed")).toBeInTheDocument();
  });

  test("empty list shows copy and no count", async () => {
    server.use(http.get("/api/recurring", () => HttpResponse.json({ ...recurringFixture(), items: [] })));
    setup();
    expect(await screen.findByText(/Nothing scheduled yet/)).toBeInTheDocument();
    expect(screen.queryByText(/\d+ items?$/)).toBeNull();
  });

  test("load error shows retry", async () => {
    server.use(http.get("/api/recurring", () => HttpResponse.json({ error: "x" }, { status: 500 })));
    setup();
    expect(await screen.findByText("Couldn't load recurring items.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Retry" })).toBeInTheDocument();
  });

  test("Add opens an empty sheet; Edit opens it with the item", async () => {
    const u = userEvent.setup();
    server.use(http.get("/api/categories", () => HttpResponse.json(categoriesFixture())));
    setup();
    await u.click(await screen.findByRole("button", { name: "Add recurring item" }));
    expect(await screen.findByRole("dialog", { name: "Add recurring item" })).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
    await u.click(screen.getByRole("button", { name: "Edit Internet" }));
    expect(await screen.findByRole("dialog", { name: "Edit recurring item" })).toBeInTheDocument();
    expect(screen.getByLabelText("Description (optional)")).toHaveValue("Fibre");
  });

  test("?add=1 opens the add sheet", async () => {
    server.use(http.get("/api/categories", () => HttpResponse.json(categoriesFixture())));
    renderWithProviders(<RecurringTab />, { route: "/money/activity/recurring?add=1" });
    expect(await screen.findByRole("dialog", { name: "Add recurring item" })).toBeInTheDocument();
  });
});
