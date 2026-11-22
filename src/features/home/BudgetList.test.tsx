import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { describe, expect, it, vi } from "vitest";
import { monthFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { BudgetList } from "./BudgetList";

function setup(opts: { readOnly?: boolean; onOpenCategory?: (id: number) => void } = {}) {
  const posts: unknown[] = [];
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.post("/api/budget/cap", async ({ request }) => {
      posts.push(await request.json());
      return new HttpResponse(null, { status: 204 });
    }),
  );
  renderWithProviders(
    <BudgetList
      month={monthFixture()}
      ownerId={null}
      readOnly={opts.readOnly ?? false}
      onOpenCategory={opts.onOpenCategory ?? (() => {})}
    />,
  );
  return posts;
}

describe("BudgetList", () => {
  it("renders groups in order with headers", () => {
    setup();
    const heads = screen.getAllByRole("heading", { level: 3 }).map((h) => h.textContent);
    expect(heads).toEqual(["Essentials", "Lifestyle", "Goals"]);
    expect(screen.getByText("no budget")).toBeInTheDocument();
  });

  it("asks phones for the decimal keypad when editing a cap", async () => {
    setup();
    await userEvent.click(screen.getByRole("button", { name: "$600.00" }));
    expect(screen.getByRole("spinbutton")).toHaveAttribute("inputmode", "decimal");
  });

  it("edits a cap with Enter and posts once", async () => {
    const posts = setup();
    await userEvent.click(screen.getByRole("button", { name: "$600.00" }));
    const input = screen.getByRole("spinbutton");
    await userEvent.clear(input);
    await userEvent.type(input, "650{Enter}");
    expect((await screen.findAllByText("Groceries budget set to $650.00")).length).toBeGreaterThan(0);
    expect(posts).toHaveLength(1);
    expect(posts[0]).toMatchObject({ categoryId: 3, limit: 650, enableCarryOver: false });
  });

  it("Escape cancels without a request", async () => {
    const posts = setup();
    await userEvent.click(screen.getByRole("button", { name: "$600.00" }));
    await userEvent.type(screen.getByRole("spinbutton"), "9{Escape}");
    expect(screen.queryByRole("spinbutton")).not.toBeInTheDocument();
    expect(posts).toHaveLength(0);
  });

  it("unchanged value sends nothing", async () => {
    const posts = setup();
    await userEvent.click(screen.getByRole("button", { name: "$600.00" }));
    await userEvent.type(screen.getByRole("spinbutton"), "{Enter}");
    expect(posts).toHaveLength(0);
  });

  it("refuses to remove a pinned default", async () => {
    const posts = setup();
    await userEvent.click(screen.getByRole("button", { name: "$200.00" }));
    const input = screen.getByRole("spinbutton");
    await userEvent.clear(input);
    await userEvent.type(input, "0{Enter}");
    expect((await screen.findAllByText(/Transport uses its pinned \$200\.00 monthly default/)).length).toBeGreaterThan(0);
    expect(posts).toHaveLength(0);
  });

  it("shows an API 400 message verbatim", async () => {
    server.use(
      http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
      http.post("/api/budget/cap", () => HttpResponse.json("Budget can't be negative.", { status: 400 })),
    );
    renderWithProviders(
      <BudgetList month={monthFixture()} ownerId={null} readOnly={false} onOpenCategory={() => {}} />,
    );
    await userEvent.click(screen.getByRole("button", { name: "$600.00" }));
    const input = screen.getByRole("spinbutton");
    await userEvent.clear(input);
    await userEvent.type(input, "5{Enter}");
    expect((await screen.findAllByText("Budget can't be negative.")).length).toBeGreaterThan(0);
  });

  it("readOnly renders amounts as plain text", () => {
    setup({ readOnly: true });
    expect(screen.queryByRole("button", { name: "$600.00" })).not.toBeInTheDocument();
    expect(screen.getByText("$600.00")).toBeInTheDocument();
  });

  it("category name opens the category", async () => {
    const onOpen = vi.fn();
    setup({ onOpenCategory: onOpen });
    await userEvent.click(screen.getByRole("button", { name: "Groceries" }));
    await waitFor(() => expect(onOpen).toHaveBeenCalledWith(3));
  });
});
