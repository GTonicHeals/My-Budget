import type { ChangeKind, ChangelogRelease, ChangelogResponse } from "../../api/types";
import { formatMediumDate } from "../../ui/dates";

export type KindFilter = "" | "Added" | "Changed" | "Fixed";

export const FILTERS: { value: KindFilter; label: string }[] = [
  { value: "", label: "All" },
  { value: "Added", label: "Added" },
  { value: "Changed", label: "Changed" },
  { value: "Fixed", label: "Fixed" },
];

export const KIND_LABEL: Record<ChangeKind, string> = {
  Added: "New",
  Changed: "Changed",
  Fixed: "Fixed",
  Removed: "Removed",
};

/** The Fixed filter also covers Removed. */
export function kindVisible(kind: ChangeKind, f: KindFilter): boolean {
  if (f === "") return true;
  if (f === "Fixed") return kind === "Fixed" || kind === "Removed";
  return kind === f;
}

export function financeReleases(d: ChangelogResponse, f: KindFilter): ChangelogRelease[] {
  return d.releases
    .map((r) => ({ ...r, changes: r.changes.filter((c) => c.finance && kindVisible(c.kind, f)) }))
    .filter((r) => r.changes.length > 0);
}

export function hasFinance(d: ChangelogResponse): boolean {
  return d.releases.some((r) => r.changes.some((c) => c.finance));
}

/** Budget releases read as their Budget version ("1.0"); older finance releases keep their 6.x label. */
export function releaseTitle(r: ChangelogRelease): string {
  return r.moneyVersion ?? r.version;
}

export function releaseWhen(r: ChangelogRelease): string {
  return r.isUnreleased || !r.date ? "In progress" : formatMediumDate(r.date);
}
