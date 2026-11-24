import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { FamilyJoint, JointCandidate } from "../../api/types";
import { jointFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { JointBudgetCard } from "./JointBudgetCard";

interface Rec {
  path: string;
  body: unknown;
}

const CANDIDATES: JointCandidate[] = [
  { userId: "u2", name: "Sam" },
  { userId: "u4", name: "Jo" },
];

function setup(opts: { status?: Record<string, number>; detail?: string } = {}) {
  const calls: Rec[] = [];
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/family", () => HttpResponse.json({})),
    http.post("/api/family/joint/:action", async ({ params, request }) => {
      const action = String(params.action);
      let body: unknown = null;
      try {
        body = await request.clone().json();
      } catch {
        body = null;
      }
      calls.push({ path: action, body });
      const status = opts.status?.[action];
      if (status) return HttpResponse.json({ detail: opts.detail ?? "Nope" }, { status });
      if (action.startsWith("import")) return HttpResponse.json({ count: 3 });
      return new HttpResponse(null, { status: 204 });
    }),
  );
  return calls;
}

function renderCard(joint: FamilyJoint | null, candidates: JointCandidate[] | null = CANDIDATES) {
  return renderWithProviders(<JointBudgetCard joint={joint} candidates={candidates} />, { route: "/money/family" });
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 22, 12));
});
afterEach(() => vi.useRealTimers());

describe("JointBudgetCard", () => {
  test("proposes with the chosen partner and whose-budget choice", async () => {
    const calls = setup();
    const user = userEvent.setup();
    renderCard(null);
    expect(screen.getByText("Run one budget together: shared caps, everyone's income and spending in one place.")).toBeInTheDocument();
    expect(screen.getByText("The other person's current budget is set aside (not deleted) while you share.")).toBeInTheDocument();
    await user.selectOptions(screen.getByLabelText("Partner"), "u2");
    const group = screen.getByRole("radiogroup", { name: "Whose budget becomes the joint one" });
    await user.click(within(group).getByRole("radio", { name: "Sam's" }));
    await user.click(screen.getByRole("button", { name: "Propose joint budget" }));
    await waitFor(() => expect(calls).toHaveLength(1));
    expect(calls[0]).toEqual({ path: "propose", body: { partnerUserId: "u2", useMyBudget: false } });
    expect(await screen.findByText("Joint budget proposed.")).toBeInTheDocument();
  });

  test("shows invite-first copy when there are no candidates", () => {
    setup();
    renderCard(null, []);
    expect(screen.getByText("Invite a partner first, then you can share one budget.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Propose joint budget" })).not.toBeInTheDocument();
  });

  test("shows waiting + cancel when I proposed", async () => {
    const calls = setup();
    const user = userEvent.setup();
    renderCard(jointFixture({ status: "Proposed", proposedByMe: true, partnerName: "Sam" }));
    expect(screen.getByText("Waiting for Sam to accept.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Cancel request" }));
    await waitFor(() => expect(calls.map((c) => c.path)).toEqual(["cancel"]));
    expect(await screen.findByText("Request cancelled.")).toBeInTheDocument();
  });

  test("shows accept/decline to the recipient and accept posts /joint/accept", async () => {
    const calls = setup();
    const user = userEvent.setup();
    renderCard(jointFixture({ status: "Proposed", proposedByMe: false, partnerName: "Sam" }));
    expect(screen.getByText("Sam wants to share one budget.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Decline" })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Accept" }));
    await waitFor(() => expect(calls.map((c) => c.path)).toEqual(["accept"]));
    expect(await screen.findByText("You now share one budget.")).toBeInTheDocument();
  });

  test("declines", async () => {
    const calls = setup();
    const user = userEvent.setup();
    renderCard(jointFixture({ status: "Proposed", proposedByMe: false }));
    await user.click(screen.getByRole("button", { name: "Decline" }));
    await waitFor(() => expect(calls.map((c) => c.path)).toEqual(["decline"]));
    expect(await screen.findByText("Declined.")).toBeInTheDocument();
  });

  test("active: shows partner, import button with count, and leave confirm copy", async () => {
    const calls = setup();
    const user = userEvent.setup();
    renderCard(jointFixture({ personalRecurringCount: 2, partnerName: "Sam" }));
    expect(screen.getByText("Joint budget · with Sam")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Bring my 2 recurring items" }));
    await waitFor(() => expect(calls.map((c) => c.path)).toEqual(["import-recurring"]));
    expect(await screen.findByText("Brought 3 recurring items in.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Leave" }));
    expect(
      screen.getByText(
        "Leave the joint budget? You'll go back to your own budget. Anything you brought in goes back with you; everything you added while joint stays in the joint budget.",
      ),
    ).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Leave budget" }));
    await waitFor(() => expect(calls.map((c) => c.path)).toContain("leave"));
    expect(await screen.findByText("You left the joint budget.")).toBeInTheDocument();
  });

  test("ledger owner's leave confirm says the partner keeps edit access", async () => {
    setup();
    const user = userEvent.setup();
    renderCard(jointFixture({ ledgerIsMine: true, partnerName: "Sam" }));
    await user.click(screen.getByRole("button", { name: "Leave" }));
    expect(
      screen.getByText(
        "End the joint budget with Sam? Anything Sam brought in goes back to them. Sam keeps edit access to your budget — remove it under Members.",
      ),
    ).toBeInTheDocument();
  });

  test("hides the import button for the ledger owner", () => {
    setup();
    renderCard(jointFixture({ ledgerIsMine: true, personalRecurringCount: 2 }));
    expect(screen.queryByRole("button", { name: /Bring my/ })).not.toBeInTheDocument();
  });

  test("hides the import button when there is nothing to bring", () => {
    setup();
    renderCard(jointFixture({ personalRecurringCount: 0 }));
    expect(screen.queryByRole("button", { name: /Bring my .* recurring/ })).not.toBeInTheDocument();
  });

  test("bring transactions posts the chosen date, defaults to the 1st of this month", async () => {
    const calls = setup();
    const user = userEvent.setup();
    renderCard(jointFixture({ personalTransactionCountThisMonth: 4 }));
    const date = screen.getByLabelText("Bring transactions since");
    expect(date).toHaveValue("2026-11-01");
    expect(date).toHaveAttribute("max", "2026-11-22");
    expect(screen.getByText("4 since Nov 1")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Bring them in" }));
    await waitFor(() => expect(calls).toHaveLength(1));
    expect(calls[0]).toEqual({ path: "import-transactions", body: { since: "2026-11-01" } });
    expect(await screen.findByText("Brought 3 transactions in.")).toBeInTheDocument();
    await user.clear(date);
    await user.type(date, "2026-11-10");
    await user.click(screen.getByRole("button", { name: "Bring them in" }));
    await waitFor(() => expect(calls).toHaveLength(2));
    expect(calls[1].body).toEqual({ since: "2026-11-10" });
  });

  test("hides bring-transactions for the ledger owner", () => {
    setup();
    renderCard(jointFixture({ ledgerIsMine: true }));
    expect(screen.queryByRole("button", { name: "Bring them in" })).not.toBeInTheDocument();
  });

  test("shows the server's message on 409", async () => {
    setup({ status: { propose: 409 }, detail: "One of you is already in a joint budget." });
    const user = userEvent.setup();
    renderCard(null);
    await user.click(screen.getByRole("button", { name: "Propose joint budget" }));
    expect(await screen.findByText("One of you is already in a joint budget.")).toBeInTheDocument();
  });
});
