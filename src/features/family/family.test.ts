import { describe, expect, test } from "vitest";
import { familyFixture } from "../../test/fixtures";
import {
  firstOfMonth,
  grantToast,
  inviteClears,
  inviteToast,
  partnerCount,
  partnerSince,
  recurringItems,
  relExpiry,
  REMOVE_ALL_FAILED,
  removeAllMessage,
  REVOKE_TOAST,
  roleToast,
  unshared,
} from "./family";

const now = new Date(2026, 10, 21);
const fx = familyFixture();

describe("family display model", () => {
  test("partner count", () => {
    expect(partnerCount(0)).toBe("");
    expect(partnerCount(1)).toBe("1 partner");
    expect(partnerCount(3)).toBe("3 partners");
  });

  test("partner since", () => {
    expect(partnerSince("2026-03-14T12:00:00Z")).toBe("Partner since Mar 14, 2026");
  });

  test("relExpiry", () => {
    const at = (ms: number) => new Date(now.getTime() + ms).toISOString();
    const H = 3600_000;
    expect(relExpiry(at(3 * 24 * H + 7 * H), now)).toBe("in 3d");
    expect(relExpiry(at(5 * H), now)).toBe("in 5h");
    expect(relExpiry(at(30_000), now)).toBe("in 1m");
    expect(relExpiry(at(-1), now)).toBe("expired");
    expect(relExpiry(fx.pending[1].expiresAt, now)).toBe("expired");
  });

  test("unshared", () => {
    expect(unshared(fx.ownedSavings, [1])).toEqual([{ resourceId: 2, name: "Holiday" }]);
  });

  test.each([
    ["Sent", "success", "Invitation sent to pat@example.test."],
    ["EmailDeliveryFailed", "error", "Invitation saved, but the email couldn't be sent (check SMTP)."],
    ["InvalidEmail", "error", "That doesn't look like a valid email address."],
    ["CannotInviteSelf", "error", "You can't invite yourself."],
    ["AlreadyMember", "error", "That person is already a partner."],
    ["AlreadyInvited", "error", "There's already an active invitation to that email."],
    ["NotOwner", "error", "Couldn't send the invitation."],
  ])("invite toast %s", (status, tone, text) => {
    expect(inviteToast(status, "pat@example.test")).toEqual({ tone, text });
  });

  test("invite clears only on Sent or EmailDeliveryFailed", () => {
    expect(inviteClears("Sent")).toBe(true);
    expect(inviteClears("EmailDeliveryFailed")).toBe(true);
    expect(inviteClears("InvalidEmail")).toBe(false);
    expect(inviteClears("AlreadyInvited")).toBe(false);
  });

  test.each([
    ["Granted", "success", "Sam Lee now has access to that goal."],
    ["AlreadyHasAccess", "success", "They already have access to that goal."],
    ["NotAPartner", "error", "They need to accept an invitation first."],
    ["AccountNotFound", "error", "Couldn't grant access."],
  ])("grant toast %s", (status, tone, text) => {
    expect(grantToast(status, "Sam Lee", "goal")).toEqual({ tone, text });
  });

  test("grant toast names the debt", () => {
    expect(grantToast("Granted", "Sam Lee", "debt").text).toBe("Sam Lee now has access to that debt.");
  });

  test("role and revoke copy", () => {
    expect(roleToast("Sam Lee", "Viewer", "budget")).toBe("Sam Lee is now Viewer.");
    expect(roleToast("Sam Lee", "Viewer", "goal")).toBe("Sam Lee is now Viewer on that goal.");
    expect(REVOKE_TOAST.budget("Jo")).toBe("Removed budget access for Jo.");
    expect(REVOKE_TOAST.goal).toBe("Removed goal access.");
    expect(REVOKE_TOAST.debt).toBe("Removed debt access.");
  });

  test("remove all message", () => {
    expect(removeAllMessage("Sam Lee")).toBe(
      "Remove all access for Sam Lee? This revokes their budget share and every goal and debt they can see.",
    );
    expect(REMOVE_ALL_FAILED).toBe("Some access couldn't be removed. Please try again.");
  });
});

describe("joint helpers", () => {
  test("recurringItems pluralises", () => {
    expect(recurringItems(1)).toBe("1 recurring item");
    expect(recurringItems(3)).toBe("3 recurring items");
  });
  test("firstOfMonth is the 1st as yyyy-MM-dd", () => {
    expect(firstOfMonth(new Date(2026, 10, 22))).toBe("2026-11-01");
  });
});
