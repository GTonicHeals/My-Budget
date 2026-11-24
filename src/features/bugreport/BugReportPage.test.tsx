import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { BugReport } from "../../api/types";
import { bugReportsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { BugReportPage } from "./BugReportPage";

interface Rec {
  method: string;
  path: string;
  body: unknown;
}

interface Opts {
  reports?: BugReport[];
  listStatus?: number;
  postStatus?: number;
}

function setup(opts: Opts = {}) {
  const calls: Rec[] = [];
  let gets = 0;
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/bugreports", () => {
      gets++;
      return opts.listStatus && gets === 1
        ? HttpResponse.json({ title: "Boom" }, { status: opts.listStatus })
        : HttpResponse.json(opts.reports ?? bugReportsFixture());
    }),
    http.post("/api/bugreports", async () => {
      await new Promise((r) => setTimeout(r, 50));
      if (opts.postStatus) return HttpResponse.json({ detail: "Title and description are required." }, { status: opts.postStatus });
      return new HttpResponse(null, { status: 204 });
    }),
    http.delete("/api/bugreports/:id", () => new HttpResponse(null, { status: 204 })),
  );
  server.events.on("request:start", async ({ request }) => {
    let body: unknown = null;
    try {
      body = await request.clone().json();
    } catch {
      body = null;
    }
    calls.push({ method: request.method, path: new URL(request.url).pathname, body });
  });
  return { calls, gets: () => gets };
}

const renderPage = () => renderWithProviders(<BugReportPage />, { route: "/money/report-bug" });
const posts = (calls: Rec[]) => calls.filter((c) => c.method === "POST" && c.path === "/api/bugreports");

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => {
  server.events.removeAllListeners();
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe("BugReportPage", () => {
  test("lists reports", async () => {
    setup();
    renderPage();
    const art = await screen.findByRole("article", { name: "Savings total looks wrong" });
    expect(screen.getByRole("heading", { name: "Report a bug", level: 1 })).toBeInTheDocument();
    const reportsHeading = screen.getByRole("heading", { level: 2, name: "Your reports" });
    expect(reportsHeading.parentElement).toHaveTextContent("2");
    expect(screen.queryByText(/Found something off/)).not.toBeInTheDocument();
    expect(within(art).getByText("High")).toBeInTheDocument();
    expect(within(art).getByText("In progress")).toBeInTheDocument();
    expect(within(art).getByText("Nov 3, 2026")).toBeInTheDocument();
    expect(within(art).getByText("Page: /money/goals · v4.2.0")).toBeInTheDocument();
    const desc = within(art).getByText(/The total on Goals/);
    expect(desc.textContent).toBe("The total on Goals\nis off by $5.");
  });

  test("files a report and clears the form", async () => {
    const { calls, gets } = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.type(screen.getByRole("textbox", { name: "Title" }), " Totals wrong ");
    await u.click(screen.getByRole("button", { name: "High" }));
    await u.type(screen.getByRole("textbox", { name: "What happened?" }), "Steps");
    await u.click(screen.getByRole("button", { name: "Submit report" }));
    expect(await screen.findByText("Report filed")).toBeInTheDocument();
    expect(posts(calls)[0].body).toEqual({ title: "Totals wrong", description: "Steps", severity: "High", page: "/money" });
    expect(screen.getByRole("textbox", { name: "Title" })).toHaveValue("");
    expect(screen.getByRole("textbox", { name: "What happened?" })).toHaveValue("");
    expect(screen.getByRole("button", { name: "Medium" })).toHaveAttribute("aria-pressed", "true");
    await waitFor(() => expect(gets()).toBe(2));
  });

  test.each([
    ["", "x", "Give the report a title."],
    ["t", "  ", "Describe what went wrong."],
  ])("validation %j", async (title, description, message) => {
    const { calls } = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    if (title) await u.type(screen.getByRole("textbox", { name: "Title" }), title);
    await u.type(screen.getByRole("textbox", { name: "What happened?" }), description);
    await u.click(screen.getByRole("button", { name: "Submit report" }));
    expect(await screen.findByText(message)).toBeInTheDocument();
    expect(posts(calls)).toHaveLength(0);
  });

  test("limits match the server", async () => {
    setup();
    renderPage();
    await screen.findAllByRole("article");
    expect(screen.getByRole("textbox", { name: "Title" })).toHaveAttribute("maxLength", "140");
    expect(screen.getByRole("textbox", { name: "What happened?" })).toHaveAttribute("maxLength", "4000");
  });

  test("delete confirms", async () => {
    const { calls } = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Delete report Chart labels overlap" }));
    expect(await screen.findByText("Delete this report? This cannot be undone.")).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Delete" }));
    expect(await screen.findByText("Report deleted")).toBeInTheDocument();
    expect(calls.some((c) => c.method === "DELETE" && c.path === "/api/bugreports/2")).toBe(true);
  });

  test("empty list", async () => {
    setup({ reports: [] });
    renderPage();
    expect(await screen.findByText("No reports yet")).toBeInTheDocument();
  });

  test("500 shows the error and Retry refetches", async () => {
    const { gets } = setup({ listStatus: 500 });
    const u = userEvent.setup();
    renderPage();
    expect(await screen.findByText("Couldn't load your reports.")).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Retry" }));
    expect(await screen.findAllByRole("article")).toHaveLength(2);
    expect(gets()).toBe(2);
  });

  test("the form stays usable while the list failed to load", async () => {
    const { calls } = setup({ listStatus: 500 });
    const u = userEvent.setup();
    renderPage();
    expect(await screen.findByText("Couldn't load your reports.")).toBeInTheDocument();
    await u.type(screen.getByRole("textbox", { name: "Title" }), "T");
    await u.type(screen.getByRole("textbox", { name: "What happened?" }), "D");
    await u.click(screen.getByRole("button", { name: "Submit report" }));
    expect(await screen.findByText("Report filed")).toBeInTheDocument();
    expect(posts(calls)).toHaveLength(1);
  });

  test("server message verbatim; double submit posts once", async () => {
    const { calls } = setup({ postStatus: 400 });
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.type(screen.getByRole("textbox", { name: "Title" }), "T");
    await u.type(screen.getByRole("textbox", { name: "What happened?" }), "D");
    await u.dblClick(screen.getByRole("button", { name: "Submit report" }));
    expect(await screen.findByText("Title and description are required.")).toBeInTheDocument();
    expect(posts(calls)).toHaveLength(1);
    expect(screen.getByRole("textbox", { name: "Title" })).toHaveValue("T");
  });

  test("only calls bug report endpoints", async () => {
    const { calls } = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Delete report Chart labels overlap" }));
    await u.click(await screen.findByRole("button", { name: "Delete" }));
    await screen.findByText("Report deleted");
    expect(calls.length).toBeGreaterThan(0);
    // /api/settings is the harness ThemeProvider, not the page.
    for (const c of calls) expect(c.path, c.path).toMatch(/^\/api\/(bugreports|antiforgery|settings$)/);
  });
});
