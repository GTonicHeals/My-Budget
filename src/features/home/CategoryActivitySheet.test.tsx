import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { describe, expect, it, vi } from "vitest";
import { server } from "../../test/server";
import { renderWithProviders } from "../../test/render";
import type { TransactionPage } from "../../api/types";
import { CategoryActivitySheet } from "./CategoryActivitySheet";

const page = (items: TransactionPage["items"]): TransactionPage => ({
  items,
  totalItems: items.length,
  page: 1,
  pageSize: 100,
  canEdit: true,
});
const tx = (id: number, date: string, description: string, amountMinor: number) => ({
  id,
  date,
  description,
  amountMinor,
  categoryId: 5,
  categoryName: "Dining",
  kind: "Expense" as const,
  type: "Standard" as const,
  merchant: null,
  loggedBy: null,
});

function setup(onClose = vi.fn()) {
  renderWithProviders(
    <CategoryActivitySheet categoryId={5} categoryName="Dining" year={2026} month={11} ownerId={null} onClose={onClose} />,
  );
  return onClose;
}

describe("CategoryActivitySheet", () => {
  it("requests the month range and lists rows with a total and footer link", async () => {
    let url = "";
    server.use(
      http.get("/api/transactions", ({ request }) => {
        url = request.url;
        return HttpResponse.json(page([tx(1, "2026-11-03", "Tacos", 1250), tx(2, "2026-11-10T09:00:00", "Pizza", 2000)]));
      }),
    );
    setup();
    expect(screen.getByRole("dialog", { name: "Dining" })).toBeInTheDocument();
    expect(await screen.findByText("Tacos")).toBeInTheDocument();
    expect(url).toContain("categoryId=5");
    expect(url).toContain("dateFrom=2026-11-01");
    expect(url).toContain("dateTo=2026-11-30");
    expect(screen.getByText("Nov 10")).toBeInTheDocument();
    expect(screen.getByText("$32.50", { selector: "p" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Open in Activity" })).toHaveAttribute(
      "href",
      "/money/activity?categoryId=5&m=2026-11",
    );
  });

  it("adds owner to the Activity link only when ownerId is set", async () => {
    server.use(http.get("/api/transactions", () => HttpResponse.json(page([tx(1, "2026-11-03", "Tacos", 1250)]))));
    const { unmount } = renderWithProviders(
      <CategoryActivitySheet categoryId={5} categoryName="Dining" year={2026} month={11} ownerId="u2" onClose={vi.fn()} />,
    );
    expect(await screen.findByRole("link", { name: "Open in Activity" })).toHaveAttribute("href", expect.stringContaining("owner=u2"));
    unmount();
    setup();
    expect(await screen.findByRole("link", { name: "Open in Activity" })).not.toHaveAttribute("href", expect.stringContaining("owner="));
  });

  it("shows the empty copy", async () => {
    server.use(http.get("/api/transactions", () => HttpResponse.json(page([]))));
    setup();
    expect(await screen.findByText("No activity in November.")).toBeInTheDocument();
  });

  it("shows the error copy on 500", async () => {
    server.use(http.get("/api/transactions", () => new HttpResponse(null, { status: 500 })));
    setup();
    expect(await screen.findByText("Couldn't load this category's activity. Please try again.")).toBeInTheDocument();
  });

  it("Escape calls onClose", async () => {
    server.use(http.get("/api/transactions", () => HttpResponse.json(page([]))));
    const onClose = setup();
    await userEvent.keyboard("{Escape}");
    expect(onClose).toHaveBeenCalled();
  });
});
