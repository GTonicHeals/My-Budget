import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { describe, expect, test } from "vitest";
import type { CategoryAdmin } from "../../api/types";
import { categoriesAllFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { CategoriesTab } from "./CategoriesTab";

interface Sent {
  url: string;
  body: unknown;
}

function setup(opts: { groupStatus?: number; gateRefetch?: Promise<void>; gatePost?: Promise<void> } = {}) {
  const sent: Sent[] = [];
  let gets = 0;
  const data = categoriesAllFixture();
  const record = async (request: Request) => {
    const text = await request.text();
    sent.push({ url: new URL(request.url).pathname, body: text ? JSON.parse(text) : null });
  };
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/categories/all", async () => {
      gets += 1;
      if (gets > 1 && opts.gateRefetch) await opts.gateRefetch;
      return HttpResponse.json(data);
    }),
    http.post("/api/categories/:id/group", async ({ request, params }) => {
      await record(request);
      const body = sent[sent.length - 1].body as { group: CategoryAdmin["group"] };
      const ok = !opts.groupStatus || opts.groupStatus === 200;
      const row = data.find((c) => c.id === Number(params.id));
      if (ok && row) row.group = body.group;
      if (opts.gatePost) await opts.gatePost;
      return opts.groupStatus && opts.groupStatus !== 200
        ? HttpResponse.json({ title: "Missing" }, { status: opts.groupStatus })
        : new HttpResponse(null, { status: 204 });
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

const tray = (name: string) => screen.getByRole("region", { name });

describe("CategoriesTab", () => {
  test("legend counts and trays: Essentials 2, Lifestyle 1, Goals 1; Income lane lists Salary", async () => {
    setup();
    renderTab();
    await screen.findByTitle("Groceries");
    const legend = screen.getByRole("list", { name: "Groups" });
    expect(within(legend).getByText("Essentials").closest("li")).toHaveTextContent(/Essentials\s*2/);
    expect(within(legend).getByText("Lifestyle").closest("li")).toHaveTextContent(/Lifestyle\s*1/);
    expect(within(legend).getByText("Goals").closest("li")).toHaveTextContent(/Goals\s*1/);
    expect(within(tray("Essentials")).getByTitle("Groceries")).toBeInTheDocument();
    expect(within(tray("Essentials")).getByTitle("Transport")).toBeInTheDocument();
    expect(within(tray("Lifestyle")).getByTitle("Dining")).toBeInTheDocument();
    expect(within(tray("Goals")).getByTitle("Vacation")).toBeInTheDocument();
    expect(within(tray("Income")).getByTitle("Salary")).toBeInTheDocument();
    expect(screen.getByText("Money in counts as income — no group needed")).toBeInTheDocument();
  });

  test("moving Dining to Goals posts { group: 'Goals' }, shows it in Goals at once and toasts 'Dining → Goals'", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderTab();
    await screen.findByTitle("Dining");
    await u.selectOptions(screen.getByLabelText("Move Dining to another group"), "Goals");
    await waitFor(() => expect(within(tray("Goals")).getByTitle("Dining")).toBeInTheDocument());
    expect(await screen.findByText("Dining → Goals")).toBeInTheDocument();
    expect(sent).toEqual([{ url: "/api/categories/5/group", body: { group: "Goals" } }]);
  });

  test("a 404 on the move snaps Dining back to Lifestyle (from onError, before any refetch) and toasts the generic error", async () => {
    let release!: () => void;
    const gate = new Promise<void>((r) => (release = r));
    let fail!: () => void;
    const postGate = new Promise<void>((r) => (fail = r));
    const sent = setup({ groupStatus: 404, gateRefetch: gate, gatePost: postGate });
    const u = userEvent.setup();
    renderTab();
    await screen.findByTitle("Dining");
    await u.selectOptions(screen.getByLabelText("Move Dining to another group"), "Goals");
    // The card moved at once, while the request is still in flight.
    await waitFor(() => expect(within(tray("Goals")).getByTitle("Dining")).toBeInTheDocument());
    await waitFor(() => expect(sent).toHaveLength(1));
    fail();
    // The post-error refetch is held, so only the onError rollback can put it back.
    await waitFor(() => expect(within(tray("Lifestyle")).getByTitle("Dining")).toBeInTheDocument());
    expect(within(tray("Goals")).queryByTitle("Dining")).not.toBeInTheDocument();
    release();
    expect(await screen.findByText("Something went wrong. Please try again.")).toBeInTheDocument();
    expect(within(tray("Lifestyle")).getByTitle("Dining")).toBeInTheDocument();
  });

  test("archive asks first, then posts /api/categories/5/archive and toasts 'Archived Dining'", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderTab();
    await screen.findByTitle("Dining");
    await u.click(screen.getByRole("button", { name: "Archive Dining" }));
    expect(screen.getByText("Archive “Dining”?")).toBeInTheDocument();
    expect(
      screen.getByText("It's hidden from pickers and the board, but its history is kept and you can restore it anytime."),
    ).toBeInTheDocument();
    expect(sent).toHaveLength(0);
    await u.click(screen.getByRole("button", { name: "Archive" }));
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

  test("search 'xyz' shows 'No match' in each non-empty tray and the income no-match copy", async () => {
    setup();
    renderTab("xyz");
    await screen.findByText("No income category matches.");
    expect(screen.getAllByText("No match")).toHaveLength(3);
    expect(screen.queryByTitle("Groceries")).not.toBeInTheDocument();
  });

  test("Edit Groceries opens the sheet titled 'Edit category'; New category opens 'New category'", async () => {
    setup();
    const u = userEvent.setup();
    renderTab();
    await screen.findByTitle("Groceries");
    await u.click(screen.getByRole("button", { name: "Edit Groceries" }));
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
