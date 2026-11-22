import type { BugReport, BugStatus } from "../../api/types";
import { formatMediumDate, isoDate } from "../../ui/dates";
import { plural } from "../../ui/format";

/** Reports from this app are stamped with its base path. */
export const BUG_PAGE = "/money";
export const TITLE_MAX = 140;
export const DESCRIPTION_MAX = 4000;

export function statusLabel(s: BugStatus): string {
  if (s === "InProgress") return "In progress";
  if (s === "WontFix") return "Won't fix";
  return s;
}

export function reportCount(n: number): string {
  return n === 0 ? "" : `${n} ${plural(n, "report", "reports")}`;
}

export function reportMeta(r: BugReport): string {
  const parts: string[] = [];
  if (r.page) parts.push(`Page: ${r.page}`);
  if (r.appVersion) parts.push(`v${r.appVersion}`);
  return parts.join(" · ");
}

export function reportDate(r: BugReport): string {
  return formatMediumDate(isoDate(new Date(r.createdAt)));
}
