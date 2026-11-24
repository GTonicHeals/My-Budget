import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useState } from "react";
import { describe, expect, test, vi } from "vitest";
import type { CategoryAdmin } from "../../api/types";
import { categoriesAllFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { boardModel, SWATCHES, swatchesFor } from "./categories";
import { CategorySheet } from "./CategorySheet";

interface Sent {
  method: string;
  url: string;
  body: Record<string, unknown>;
}

function setup(status = 200, message = "") {
  const sent: Sent[] = [];
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/categories", () => HttpResponse.json([])),
    http.post("/api/categories", async ({ request }) => {
      sent.push({ method: "POST", url: new URL(request.url).pathname, body: (await request.json()) as Record<string, unknown> });
      await new Promise((r) => setTimeout(r, 30));
      return status === 200 ? HttpResponse.json({ id: 99 }) : HttpResponse.json({ title: "Bad", detail: message }, { status });
    }),
    http.put("/api/categories/:id", async ({ request }) => {
      sent.push({ method: "PUT", url: new URL(request.url).pathname, body: (await request.json()) as Record<string, unknown> });
      return status === 200 ? new HttpResponse(null, { status: 204 }) : HttpResponse.json({ title: "Bad", detail: message }, { status });
    }),
  );
  return sent;
}

function Harness({ editing = null, onClosed }: { editing?: CategoryAdmin | null; onClosed?: () => void }) {
  const [open, setOpen] = useState(true);
  return (
    <CategorySheet
      open={open}
      editing={editing}
      onArchive={() => {}}
      onClose={() => {
        setOpen(false);
        onClosed?.();
      }}
    />
  );
}

describe("categories model", () => {
  test("boardModel groups active expense, income and archived, and filters by search", () => {
    const b = boardModel(categoriesAllFixture(), "din");
    expect(b.groups.map((g) => g.group)).toEqual(["Essentials", "Lifestyle", "Goals"]);
    expect(b.groups[0].all.map((c) => c.name)).toEqual(["Groceries", "Transport"]);
    expect(b.groups[0].shown).toEqual([]);
    expect(b.groups[1].all.map((c) => c.name)).toEqual(["Dining"]);
    expect(b.groups[1].shown.map((c) => c.name)).toEqual(["Dining"]);
    expect(b.income.all.map((c) => c.name)).toEqual(["Salary"]);
    expect(b.income.shown).toEqual([]);
    expect(b.archived.map((c) => c.name)).toEqual(["Takeout"]);
  });

  test("swatchesFor prepends a valid unknown colour only", () => {
    expect(swatchesFor("#123456")[0]).toBe("#123456");
    expect(swatchesFor("#c2502c")).toEqual(SWATCHES);
    expect(swatchesFor("red")).toEqual(SWATCHES);
    expect(swatchesFor(null)).toEqual(SWATCHES);
  });
});

describe("CategorySheet", () => {
  test("create posts the chosen values and toasts 'Created Pets'", async () => {
    const sent = setup();
    const u = userEvent.setup();
    const onClosed = vi.fn();
    renderWithProviders(<Harness onClosed={onClosed} />);
    expect(screen.getByLabelText("Name")).toHaveFocus();
    await u.type(screen.getByLabelText("Name"), "Pets");
    await u.click(screen.getByRole("button", { name: /Lifestyle/ }));
    await u.click(screen.getByRole("button", { name: "Colour #3f7a52" }));
    await u.click(screen.getByRole("switch"));
    await u.click(screen.getByRole("button", { name: "Create category" }));
    expect(await screen.findByText("Created Pets")).toBeInTheDocument();
    expect(sent).toHaveLength(1);
    expect(sent[0].body).toEqual({ name: "Pets", kind: "Expense", group: "Lifestyle", colorHex: "#3f7a52", showWeekly: true });
    expect(onClosed).toHaveBeenCalled();
  });

  test("Income hides Group and Show weekly and posts showWeekly false", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness />);
    await u.click(screen.getByRole("switch"));
    await u.click(screen.getByRole("button", { name: "Income" }));
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
    expect(screen.queryByText("Group")).not.toBeInTheDocument();
    await u.type(screen.getByLabelText("Name"), "Bonus");
    await u.click(screen.getByRole("button", { name: "Create category" }));
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0].body).toMatchObject({ name: "Bonus", kind: "Income", showWeekly: false });
  });

  test("empty name toasts 'Enter a name.' and posts nothing", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness />);
    await u.type(screen.getByLabelText("Name"), "   ");
    await u.click(screen.getByRole("button", { name: "Create category" }));
    expect(await screen.findByText("Enter a name.")).toBeInTheDocument();
    expect(sent).toHaveLength(0);
  });

  test("Enter twice creates once", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness />);
    await u.type(screen.getByLabelText("Name"), "Pets{Enter}{Enter}");
    await screen.findByText("Created Pets");
    expect(sent).toHaveLength(1);
  });

  test("edit Groceries: no Type, Group preselected, Archive reachable, prefilled, PUT /api/categories/3, toast 'Saved changes'", async () => {
    const sent = setup();
    const u = userEvent.setup();
    const groceries = categoriesAllFixture()[0];
    renderWithProviders(<Harness editing={groceries} />);
    expect(screen.getByRole("heading", { name: "Edit category" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Income" })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Essentials" })).toHaveAttribute("aria-pressed", "true");
    const archive = screen.getByRole("button", { name: "Archive" });
    expect(archive.className).toMatch(/\bdanger\b/);
    expect(archive.className).toMatch(/\barchive\b/);
    expect(screen.getByLabelText("Name")).toHaveValue("Groceries");
    expect(screen.getByRole("button", { name: "Colour #2a78d6" })).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByRole("switch")).toHaveAttribute("aria-checked", "true");
    await u.clear(screen.getByLabelText("Name"));
    await u.type(screen.getByLabelText("Name"), "Food");
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Saved changes")).toBeInTheDocument();
    expect(sent[0]).toMatchObject({ method: "PUT", url: "/api/categories/3" });
    expect(sent[0].body).toEqual({ name: "Food", colorHex: "#2a78d6", showWeekly: true });
  });

  test("editing an Income category hides Show weekly and Group", () => {
    setup();
    renderWithProviders(<Harness editing={categoriesAllFixture()[4]} />);
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Essentials" })).not.toBeInTheDocument();
  });

  test("a 400 message is toasted verbatim and the sheet stays open", async () => {
    setup(400, "Category name is too long (50 characters max).");
    const u = userEvent.setup();
    const onClosed = vi.fn();
    renderWithProviders(<Harness onClosed={onClosed} />);
    await u.type(screen.getByLabelText("Name"), "Pets");
    await u.click(screen.getByRole("button", { name: "Create category" }));
    expect(await screen.findByText("Category name is too long (50 characters max).")).toBeInTheDocument();
    expect(onClosed).not.toHaveBeenCalled();
    expect(screen.getByLabelText("Name")).toBeInTheDocument();
  });
});
