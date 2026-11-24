import { fireEvent, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { FamilyState } from "../../api/types";
import { emptyFamilyFixture, familyFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { FamilyPage } from "./FamilyPage";

interface Rec {
  method: string;
  path: string;
  body: unknown;
}

interface Opts {
  state?: FamilyState;
  famStatus?: number;
  inviteStatus?: string;
  fail?: string[];
  status?: Record<string, string>;
}

function setup(opts: Opts = {}) {
  const calls: Rec[] = [];
  let gets = 0;
  const fail = opts.fail ?? [];
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/family", () => {
      gets++;
      return opts.famStatus && gets === 1
        ? HttpResponse.json({ title: "Boom" }, { status: opts.famStatus })
        : HttpResponse.json(opts.state ?? familyFixture());
    }),
    http.post("/api/family/:action", async ({ params }) => {
      const action = String(params.action);
      if (fail.includes(action)) return HttpResponse.json({ title: "Nope" }, { status: action.endsWith("revoke") ? 500 : 400 });
      if (action === "invite") return HttpResponse.json({ status: opts.inviteStatus ?? "Sent" });
      if (opts.status?.[action]) return HttpResponse.json({ status: opts.status[action] });
      return new HttpResponse(null, { status: 204 });
    }),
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

const renderPage = () => renderWithProviders(<FamilyPage />, { route: "/money/family" });
const card = (name: string) => screen.getByRole("article", { name });
const posts = (calls: Rec[], path: string) => calls.filter((c) => c.method === "POST" && c.path === path);

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => {
  server.events.removeAllListeners();
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe("FamilyPage", () => {
  test("renders members, counts and pending", async () => {
    setup();
    renderPage();
    expect(await screen.findAllByRole("article")).toHaveLength(2);
    expect(screen.getByRole("heading", { name: "Family", level: 1 })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Members" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Invite" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Pending" })).toBeInTheDocument();
    expect(screen.queryByText(/one-time link/)).toBeNull();
    expect(screen.getByText("pat@example.test")).toBeInTheDocument();
    expect(screen.getByText("Expires in 3d")).toBeInTheDocument();
    expect(screen.getByText("lee@example.test")).toBeInTheDocument();
    expect(screen.getByText("Expired")).toBeInTheDocument();
  });

  test("invite sends and clears on Sent", async () => {
    const { calls, gets } = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    const input = screen.getByRole("textbox", { name: "Partner's email" });
    await u.type(input, "pat@example.test{Enter}");
    expect(await screen.findByText("Invitation sent to pat@example.test.")).toBeInTheDocument();
    expect(posts(calls, "/api/family/invite")[0].body).toEqual({ email: "pat@example.test" });
    expect(input).toHaveValue("");
    await waitFor(() => expect(gets()).toBe(2));
  });

  test("invite keeps the input on AlreadyInvited", async () => {
    setup({ inviteStatus: "AlreadyInvited" });
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    const input = screen.getByRole("textbox", { name: "Partner's email" });
    await u.type(input, "pat@example.test{Enter}");
    expect(await screen.findByText("There's already an active invitation to that email.")).toBeInTheDocument();
    expect(input).toHaveValue("pat@example.test");
  });

  test("blank invite never posts", async () => {
    const { calls } = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.type(screen.getByRole("textbox", { name: "Partner's email" }), "  ");
    await u.click(screen.getByRole("button", { name: "Send" }));
    expect(await screen.findByText("Enter an email address.")).toBeInTheDocument();
    expect(posts(calls, "/api/family/invite")).toHaveLength(0);
  });

  test("role change toasts; failure refetches", async () => {
    const { calls, gets } = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.selectOptions(within(card("Sam Lee")).getByRole("combobox", { name: "Budget role for Sam Lee" }), "Viewer");
    expect(await screen.findByText("Sam Lee is now Viewer.")).toBeInTheDocument();
    expect(posts(calls, "/api/family/budget-role")[0].body).toEqual({ memberUserId: "u2", role: "Viewer" });
    await waitFor(() => expect(gets()).toBe(2));
  });

  test("role change failure shows an error and refetches", async () => {
    const { gets } = setup({ fail: ["budget-role"] });
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.selectOptions(within(card("Sam Lee")).getByRole("combobox", { name: "Budget role for Sam Lee" }), "Viewer");
    expect(await screen.findByText("Nope")).toBeInTheDocument();
    expect(screen.queryByText("Sam Lee is now Viewer.")).not.toBeInTheDocument();
    await waitFor(() => expect(gets()).toBe(2));
  });

  test("grant goal uses the status toast", async () => {
    const { calls } = setup({ status: { "savings-grant": "NotAPartner" } });
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.selectOptions(within(card("Jo")).getByRole("combobox", { name: "Add goal access for Jo" }), "Holiday");
    expect(await screen.findByText("They need to accept an invitation first.")).toBeInTheDocument();
    expect(posts(calls, "/api/family/savings-grant")[0].body).toEqual({ savingsAccountId: 2, memberUserId: "u4", role: "Editor" });
  });

  test("revoke debt", async () => {
    const { calls } = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Remove Car loan access for Sam Lee" }));
    expect(await screen.findByText("Removed debt access.")).toBeInTheDocument();
    expect(posts(calls, "/api/family/debt-revoke")[0].body).toEqual({ debtId: 1, memberUserId: "u2" });
  });

  test("remove all confirms and reports partial failure", async () => {
    const { calls, gets } = setup({ fail: ["savings-revoke"] });
    const u = userEvent.setup();
    const errSpy = vi.spyOn(console, "error").mockImplementation(() => {});
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Remove all access for Sam Lee" }));
    expect(await screen.findByText(/Remove all access for Sam Lee\? This revokes/)).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Cancel" }));
    expect(calls.filter((c) => c.method === "POST" && c.path.includes("revoke"))).toHaveLength(0);
    await u.click(screen.getByRole("button", { name: "Remove all access for Sam Lee" }));
    await u.click(screen.getByRole("button", { name: "Remove" }));
    expect(await screen.findByText("Some access couldn't be removed. Please try again.")).toBeInTheDocument();
    expect(posts(calls, "/api/family/budget-revoke")).toHaveLength(1);
    expect(posts(calls, "/api/family/savings-revoke")).toHaveLength(1);
    expect(posts(calls, "/api/family/debt-revoke")).toHaveLength(1);
    expect(screen.queryByText("Removed Sam Lee.")).not.toBeInTheDocument();
    await waitFor(() => expect(gets()).toBe(2));
    expect(errSpy.mock.calls.filter((c) => c[0] === "Failed to remove partner access")).toEqual([["Failed to remove partner access"]]);
  });

  test("remove all success", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Remove all access for Sam Lee" }));
    await u.click(screen.getByRole("button", { name: "Remove" }));
    expect(await screen.findByText("Removed Sam Lee.")).toBeInTheDocument();
  });

  test("cancel invitation", async () => {
    const { calls } = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Cancel invitation to pat@example.test" }));
    expect(await screen.findByText("Invitation cancelled.")).toBeInTheDocument();
    expect(posts(calls, "/api/family/invite-cancel")[0].body).toEqual({
      invitationId: "7d1c2f9e-0000-4000-8000-000000000001",
      resourceType: "Budget",
    });
  });

  test("double click on cancel invitation posts once", async () => {
    const { calls } = setup();
    renderPage();
    await screen.findAllByRole("article");
    const btn = screen.getByRole("button", { name: "Cancel invitation to pat@example.test" });
    fireEvent.click(btn);
    fireEvent.click(btn);
    expect(await screen.findByText("Invitation cancelled.")).toBeInTheDocument();
    expect(posts(calls, "/api/family/invite-cancel")).toHaveLength(1);
  });

  test("empty family", async () => {
    setup({ state: emptyFamilyFixture() });
    renderPage();
    expect(await screen.findByText("No partners yet")).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Pending" })).toBeNull();
    expect(screen.queryByText("No invitations waiting.")).toBeNull();
    expect(screen.getByRole("button", { name: "Send" })).toBeInTheDocument();
  });

  test("500 shows the error and Retry refetches", async () => {
    const { gets } = setup({ famStatus: 500 });
    const u = userEvent.setup();
    renderPage();
    expect(await screen.findByText("Couldn't load your family sharing.")).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Retry" }));
    expect(await screen.findAllByRole("article")).toHaveLength(2);
    expect(gets()).toBe(2);
  });

  test("only calls family endpoints", async () => {
    const { calls } = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Cancel invitation to pat@example.test" }));
    await screen.findByText("Invitation cancelled.");
    expect(calls.length).toBeGreaterThan(0);
    // /api/settings is the harness ThemeProvider, not the page (same allowance as VaultPage.test).
    for (const c of calls) expect(c.path, c.path).toMatch(/^\/api\/(family|antiforgery|settings$)/);
    for (const c of calls) expect(c.path).not.toMatch(/^\/api\/(me|friends)/);
  });
});
