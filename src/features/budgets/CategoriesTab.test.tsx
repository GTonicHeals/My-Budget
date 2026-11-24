import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { describe, expect, test } from "vitest";
import { categoriesAllFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { CategoriesTab } from "./CategoriesTab";

interface Sent {
  url: string;
  body: unknown;
}

function setup() {
  const sent: Sent[] = [];
  const data = categoriesAllFixture();
  const record = async (request: Request) => {
    const text = await request.text();
    sent.push({ url: new URL(request.url).pathname, body: text ? JSON.parse(text) : null });
  };
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/categories/all", () => {
      return HttpResponse.json(data);
    }),
    http.post("/api/categories/:id/group", async ({ request, params }) => {
      await record(request);
      const body = sent[sent.length - 1].body as { group: string };
      const r = data.find((c) => c.id === Number(params.id));
      if (r) r.group = body.group as typeof r.group;
      return new HttpResponse(null, { status: 204 });
    }),
    http.put("/api/categories/:id", async ({ request }) => {
      await record(request);
      return new HttpResponse(null, { status: 204 });
    }),
    http.post("/api/categories/:id/archive", async ({ request }) => {
      await record(request);
      return new HttpResponse(null, { status: 204 });
    }),
    http.post("/api/categories/:id/restore", async ({ request }) => {
      await record(request);
      return new HttpResponse(null, { status: 204 });
    }),
  );
  return sent;
}

function renderTab(search = "") {
  return renderWithProviders(<CategoriesTab search={search} newOpen={false} onNewClose={() => {}} />);
}

const section = (name: string) => screen.getByRole("heading", { name }).closest("section") as HTMLElement;

describe("CategoriesTab", () => {
  test("group sections with counts, plain rows, no legend, no inline controls, no income sentence", async () => {
    setup();
    renderTab();
    await screen.findByRole("button", { name: "Groceries" });
    expect(screen.queryByRole("list", { name: "Groups" })).not.toBeInTheDocument();
    for (const [name, count] of [["Essentials", "2"], ["Lifestyle", "1"], ["Goals", "1"], ["Income", "1"]] as const) {
      const h = screen.getByRole("heading", { name });
      expect(h.parentElement).toHaveTextContent(new RegExp(String.raw`^${name}\s*${count}$`));
    }
    expect(within(section("Essentials")).getByRole("button", { name: "Groceries" })).toBeInTheDocument();
    expect(within(section("Essentials")).getByRole("button", { name: "Transport" })).toBeInTheDocument();
    expect(within(section("Lifestyle")).getByRole("button", { name: "Dining" })).toBeInTheDocument();
    expect(within(section("Goals")).getByRole("button", { name: "Vacation" })).toBeInTheDocument();
    expect(within(section("Income")).getByRole("button", { name: "Salary" })).toBeInTheDocument();
    expect(screen.queryByRole("combobox")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^(Edit|Archive|Move) / })).not.toBeInTheDocument();
    expect(screen.queryByText(/counts as income/)).not.toBeInTheDocument();
  });

  test("moving Dining to Goals from the sheet posts { group: 'Goals' } and toasts 'Saved changes'", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderTab();
    await u.click(await screen.findByRole("button", { name: "Dining" }));
    await u.click(await screen.findByRole("button", { name: "Goals" }));
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Saved changes")).toBeInTheDocument();
    expect(sent.filter((s) => s.url.endsWith("/group"))).toEqual([{ url: "/api/categories/5/group", body: { group: "Goals" } }]);
    await waitFor(() => expect(within(section("Goals")).getByRole("button", { name: "Dining" })).toBeInTheDocument());
  });

  test("archive from the sheet asks first, then posts /api/categories/5/archive and toasts 'Archived Dining'", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderTab();
    await u.click(await screen.findByRole("button", { name: "Dining" }));
    await u.click(await screen.findByRole("button", { name: "Archive" }));
    expect(await screen.findByText("Archive “Dining”?")).toBeInTheDocument();
    expect(sent).toHaveLength(0);
    const dialog = screen.getByRole("alertdialog");
    await u.click(within(dialog).getByRole("button", { name: "Archive" }));
    expect(await screen.findByText("Archived Dining")).toBeInTheDocument();
    expect(sent).toEqual([{ url: "/api/categories/5/archive", body: null }]);
  });

  test("archived drawer: collapsed with count 1; Restore Takeout posts /restore, toasts 'Restored Takeout' and stays open", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderTab();
    const toggle = await screen.findByRole("button", { name: "Archived 1" });
    expect(toggle).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByText("Takeout")).not.toBeInTheDocument();
    await u.click(toggle);
    expect(toggle).toHaveAttribute("aria-expanded", "true");
    await u.click(screen.getByRole("button", { name: "Restore Takeout" }));
    expect(await screen.findByText("Restored Takeout")).toBeInTheDocument();
    expect(sent).toEqual([{ url: "/api/categories/20/restore", body: null }]);
    expect(screen.getByRole("button", { name: /^Archived/ })).toHaveAttribute("aria-expanded", "true");
  });

  test("search 'xyz' shows 'No matches' and no rows", async () => {
    setup();
    renderTab("xyz");
    await screen.findByText("No matches");
    expect(screen.queryByRole("button", { name: "Groceries" })).not.toBeInTheDocument();
  });

  test("tapping Groceries opens the sheet titled 'Edit category'; New category opens 'New category'", async () => {
    setup();
    const u = userEvent.setup();
    renderTab();
    await u.click(await screen.findByRole("button", { name: "Groceries" }));
    expect(await screen.findByRole("heading", { name: "Edit category" })).toBeInTheDocument();
    expect(screen.getByLabelText("Name")).toHaveValue("Groceries");
    await u.click(screen.getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("heading", { name: "Edit category" })).not.toBeInTheDocument());
    await u.click(screen.getByRole("button", { name: "New category" }));
    expect(await screen.findByRole("heading", { name: "New category" })).toBeInTheDocument();
  });

  test("shows the error state with Retry", async () => {
    server.use(http.get("/api/categories/all", () => HttpResponse.json({ title: "x" }, { status: 500 })));
    renderTab();
    expect(await screen.findByText("Couldn't load categories.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Retry" })).toBeInTheDocument();
  });

  test("a 401 keeps the skeleton (no error card)", async () => {
    server.use(http.get("/api/categories/all", () => HttpResponse.json({ title: "x" }, { status: 401 })));
    renderTab();
    await new Promise((r) => setTimeout(r, 100));
    expect(screen.queryByText("Couldn't load categories.")).not.toBeInTheDocument();
    expect(document.querySelector('[aria-busy="true"]')).toBeInTheDocument();
  });
});
