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
