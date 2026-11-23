import type { FamilyResource } from "../../api/types";
import { formatMediumDate, isoDate } from "../../ui/dates";
import { plural } from "../../ui/format";

export type Toast = { tone: "success" | "error"; text: string };

export function partnerCount(n: number): string {
  return n === 0 ? "" : `${n} ${plural(n, "partner", "partners")}`;
}

export function partnerSince(iso: string): string {
  return "Partner since " + formatMediumDate(isoDate(new Date(iso)));
}

/** "in 3d" / "in 5h" / "in 12m" (floored, minimum 1m) or "expired". */
export function relExpiry(iso: string, now: Date = new Date()): string {
  const ms = new Date(iso).getTime() - now.getTime();
  if (ms <= 0) return "expired";
  const d = Math.floor(ms / 86_400_000);
  if (d >= 1) return `in ${d}d`;
  const h = Math.floor(ms / 3_600_000);
  if (h >= 1) return `in ${h}h`;
  return `in ${Math.max(1, Math.floor(ms / 60_000))}m`;
}

/** Owned resources the member does not already have. */
export function unshared(owned: FamilyResource[], haveIds: number[]): FamilyResource[] {
  return owned.filter((r) => !haveIds.includes(r.resourceId));
}

const INVITE_ERRORS: Record<string, string> = {
  EmailDeliveryFailed: "Invitation saved, but the email couldn't be sent (check SMTP).",
  InvalidEmail: "That doesn't look like a valid email address.",
  CannotInviteSelf: "You can't invite yourself.",
  AlreadyMember: "That person is already a partner.",
  AlreadyInvited: "There's already an active invitation to that email.",
};

export function inviteToast(status: string, email: string): Toast {
  if (status === "Sent") return { tone: "success", text: `Invitation sent to ${email}.` };
  return { tone: "error", text: INVITE_ERRORS[status] ?? "Couldn't send the invitation." };
}

export function inviteClears(status: string): boolean {
  return status === "Sent" || status === "EmailDeliveryFailed";
}

export function grantToast(status: string, name: string, what: "goal" | "debt"): Toast {
  switch (status) {
    case "Granted":
      return { tone: "success", text: `${name} now has access to that ${what}.` };
    case "AlreadyHasAccess":
      return { tone: "success", text: `They already have access to that ${what}.` };
    case "NotAPartner":
      return { tone: "error", text: "They need to accept an invitation first." };
    default:
      return { tone: "error", text: "Couldn't grant access." };
  }
}

export function roleToast(name: string, role: string, on: "budget" | "goal"): string {
  return on === "goal" ? `${name} is now ${role} on that goal.` : `${name} is now ${role}.`;
}

export const REVOKE_TOAST = {
  budget: (name: string) => `Removed budget access for ${name}.`,
  goal: "Removed goal access.",
  debt: "Removed debt access.",
};

export function removeAllMessage(name: string): string {
  return `Remove all access for ${name}? This revokes their budget share and every goal and debt they can see.`;
}

export const REMOVE_ALL_FAILED = "Some access couldn't be removed. Please try again.";

/** "1 recurring item" / "3 recurring items". */
export function recurringItems(n: number): string {
  return `${n} recurring ${plural(n, "item", "items")}`;
}

/** The 1st of d's month as local "yyyy-MM-dd". */
export function firstOfMonth(d: Date): string {
  return isoDate(new Date(d.getFullYear(), d.getMonth(), 1));
}

export const JOINT_COPY = {
  title: "Joint budget",
  intro: "Run one budget together: shared caps, everyone's income and spending in one place.",
  setAside: "The other person's current budget is set aside (not deleted) while you share.",
  inviteFirst: "Invite a partner first, then you can share one budget.",
  waiting: (name: string) => `Waiting for ${name} to accept.`,
  wants: (name: string) => `${name} wants to share one budget.`,
  active: (name: string) => `Joint budget · with ${name}`,
  /** Partner side: they go back to their own budget. Ledger side: the partner keeps their edit share (spec Decision 9). */
  leaveConfirm: (ledgerIsMine: boolean, name: string) =>
    ledgerIsMine
      ? `End the joint budget with ${name}? Anything ${name} brought in goes back to them. ${name} keeps edit access to your budget — remove it under Members.`
      : "Leave the joint budget? You'll go back to your own budget. Anything you brought in goes back with you; everything you added while joint stays in the joint budget.",
  proposed: "Joint budget proposed.",
  accepted: "You now share one budget.",
  declined: "Declined.",
  cancelled: "Request cancelled.",
  left: "You left the joint budget.",
  broughtRecurring: (n: number) => `Brought ${recurringItems(n)} in.`,
  broughtTransactions: (n: number) => `Brought ${n} ${plural(n, "transaction", "transactions")} in.`,
};
