import { useQueryClient } from "@tanstack/react-query";
import { Check, Copy, Info, Loader2, Plus } from "lucide-react";
import { useEffect, useRef, useState } from "react";
import { ApiError, isAuthRedirect } from "../../api/client";
import {
  budgetReportKey,
  useBudgetLock,
  useBudgetReport,
  useCopyPrevious,
  useSetBudgetLock,
  useSaveCarryPlan,
  useSetCap,
  useSetCategoryWeekly,
  useSetDefault,
} from "../../api/queries";
import type { BudgetOwner, BudgetReport, BudgetReportRow } from "../../api/types";
import { useMonth } from "../../shell/MonthContext";
import { Button } from "../../ui/Button";
import { monthName } from "../../ui/dates";
import { EmptyState } from "../../ui/EmptyState";
import { formatMoney, plural } from "../../ui/format";
import { Section } from "../../ui/Section";
import { useToast } from "../../ui/Toast";
import { monthTiming } from "../home/timing";
import { CapSheet } from "./CapSheet";
import { CapSummary } from "./CapSummary";
import { CapTable } from "./CapTable";
import { LockBanner } from "./LockBanner";
import { RolloverSheet, type RolloverChoice } from "./RolloverSheet";
import {
  draftOf,
  effectiveMinor,
  isChanged,
  isPinned,
  limitMinorOf,
  parseLimit,
  planSummary,
  prevMonthName,
  type CapDraft,
} from "./plan";
import styles from "./PlanTab.module.css";

const GENERIC_ERROR = "Something went wrong. Please try again.";
const SAVED_MS = 2200;

type SaveStatus = "idle" | "saving" | "saved" | "error";

interface Props {
  owner: BudgetOwner | undefined;
  search: string;
  onNewCategory(): void;
}

function sameDraft(a: CapDraft, b: CapDraft): boolean {
  return a.limit === b.limit && a.carry === b.carry;
}

function SaveLine({ status }: { status: SaveStatus }) {
  return (
    <p role="status" aria-live="polite" className={`${styles.status} ${status === "error" ? styles.statusError : ""}`}>
      {status === "saving" && (
        <>
          <Loader2 size={14} aria-hidden="true" className={styles.spin} />
          Saving…
        </>
      )}
      {status === "saved" && (
        <>
          <Check size={14} aria-hidden="true" />
          All changes saved
        </>
      )}
      {status === "error" && "Couldn't save. Edit to retry."}
    </p>
  );
}

export function PlanTab({ owner, search, onNewCategory }: Props) {
  const { year, month } = useMonth();
  const toast = useToast();
  const qc = useQueryClient();
  const isSelf = !owner || owner.isSelf;
  const ownerId = isSelf ? null : owner.ownerId;

  const reportQ = useBudgetReport(year, month, ownerId);
  const report = reportQ.data;
  const canEdit = report?.canEdit ?? false;

  const setCap = useSetCap();
  const saveCarryPlan = useSaveCarryPlan();
  const setDefault = useSetDefault();
  const setWeekly = useSetCategoryWeekly();
  const copyPrev = useCopyPrevious();
  const lockQ = useBudgetLock(isSelf && canEdit);
  const setLock = useSetBudgetLock();

  // Only rows the user has touched; reset whenever the shown budget changes.
  const scope = `${year}-${month}-${ownerId ?? "self"}`;
  const [drafts, setDrafts] = useState<Record<number, CapDraft>>({});
  /** Rows edited while their save was in flight: saved again (in the scope shown then) once it finishes. */
  const requeued = useRef(new Set<number>());
  // Mirrors `drafts` synchronously so a save finishing later sees the newest edits.
  const draftsRef = useRef(drafts);
  // The scope shown now; async work started in another scope must not touch these drafts.
  const scopeRef = useRef(scope);
  scopeRef.current = scope;
  const [draftScope, setDraftScope] = useState(scope);
  const [status, setStatus] = useState<SaveStatus>("idle");
  /** The category whose budget sheet is open. */
  const [openId, setOpenId] = useState<number | null>(null);
  /** The category whose roll-over history picker is open. */
  const [rolloverFor, setRolloverFor] = useState<number | null>(null);
  const savedTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  if (draftScope !== scope) {
    setDraftScope(scope);
    setOpenId(null);
    setRolloverFor(null);
    setDrafts({});
    draftsRef.current = {};
    requeued.current.clear();
    setStatus("idle");
    clearTimeout(savedTimer.current);
  }
  function updateDrafts(fn: (prev: Record<number, CapDraft>) => Record<number, CapDraft>) {
    draftsRef.current = fn(draftsRef.current);
    setDrafts(draftsRef.current);
  }

  useEffect(() => () => clearTimeout(savedTimer.current), []);

  const inFlight = useRef(new Set<number>());
  const pinning = useRef(false);
  const copying = useRef(false);
  const locking = useRef(false);
  const rolling = useRef(false);

  function reportError(err: unknown, what: string) {
    if (err instanceof ApiError) {
      if (err.status !== 401) toast.error(err.userMessage);
    } else {
      console.error(`Failed to ${what}`, err);
      toast.error(GENERIC_ERROR);
    }
  }

  const reportKey = budgetReportKey(year, month, ownerId);
  const rowById = (id: number) =>
    qc.getQueryData<BudgetReport>(reportKey)?.rows.find((r) => r.categoryId === id);
  const draftFor = (r: BudgetReportRow) => draftsRef.current[r.categoryId] ?? draftOf(r);

  /** Drop a row's draft, unless the user has typed something else since `sent` or moved to another scope. */
  function dropDraft(id: number, sent?: CapDraft, startedIn: string = scope) {
    if (startedIn !== scopeRef.current) return;
    updateDrafts((prev) => {
      if (!(id in prev) || (sent && !sameDraft(prev[id], sent))) return prev;
      const next = { ...prev };
      delete next[id];
      return next;
    });
  }

  async function commit(id: number, override?: CapDraft) {
    const r = rowById(id);
    if (!r || !canEdit) return;
    if (inFlight.current.has(id)) {
      requeued.current.add(id);
      return;
    }
    const d = override ?? draftFor(r);
    const limit = parseLimit(d.limit);
    if (limit === null || !isChanged(r, d)) {
      dropDraft(id);
      return;
    }
    inFlight.current.add(id);
    clearTimeout(savedTimer.current);
    setStatus("saving");
    const key = reportKey;
    const startedIn = scope;
    let ok = false;
    try {
      await setCap.mutateAsync({ categoryId: id, year, month, limitDollars: limit, enableCarryOver: d.carry, ownerId });
      qc.setQueryData<BudgetReport>(key, (old) =>
        old && {
          ...old,
          rows: old.rows.map((x) =>
            x.categoryId === id
              ? {
                  ...x,
                  templateLimitMinor: limitMinorOf(d) || null,
                  carryOverEnabled: d.carry,
                  isFromDefault: false,
                  limitMinor: effectiveMinor(x, d),
                }
              : x,
          ),
        },
      );
      dropDraft(id, d, startedIn);
      ok = true;
    } catch (err) {
      if (startedIn === scopeRef.current) setStatus("error");
      reportError(err, "save budget");
    } finally {
      inFlight.current.delete(id);
      if (ok && startedIn === scopeRef.current && inFlight.current.size === 0) {
        setStatus("saved");
        clearTimeout(savedTimer.current);
        savedTimer.current = setTimeout(() => setStatus((s) => (s === "saved" ? "idle" : s)), SAVED_MS);
      }
      // Re-save through the latest render's commit so it uses the month and owner shown now.
      if (requeued.current.delete(id)) void commitRef.current(id);
    }
  }

  const commitRef = useRef(commit);
  commitRef.current = commit;

  function onCarry(id: number, carry: boolean) {
    const r = rowById(id);
    if (!r || !canEdit) return;
    const d = { ...draftFor(r), carry };
    updateDrafts((prev) => ({ ...prev, [id]: d }));
    void commit(id, d);
  }

  async function confirmRollover(id: number, choice: RolloverChoice) {
    const r = rowById(id);
    if (!r || !canEdit || rolling.current) return;
    const d = draftFor(r);
    const limit = parseLimit(d.limit);
    if (!limit) {
      toast.error("Set a budget before turning on roll-over.");
      return;
    }
    if (inFlight.current.has(id)) {
      toast.error("Saving your budget, try again in a moment.");
      return;
    }
    rolling.current = true;
    const startedIn = scope;
    const key = reportKey;
    clearTimeout(savedTimer.current);
    setStatus("saving");
    try {
      await saveCarryPlan.mutateAsync({
        categoryId: id,
        year,
        month,
        mode: choice.mode,
        rangeFrom: choice.rangeFrom,
        rangeTo: choice.rangeTo,
        months: choice.months,
        limitDollars: limit,
        keepStart: choice.keepStart,
        ownerId,
      });
      // The refetch after the save brings the exact carried amount; show the switch on meanwhile.
      qc.setQueryData<BudgetReport>(key, (old) =>
        old && { ...old, rows: old.rows.map((x) => (x.categoryId === id ? { ...x, carryOverEnabled: true } : x)) },
      );
      dropDraft(id, undefined, startedIn);
      if (startedIn === scopeRef.current) {
        setRolloverFor(null);
        setStatus("saved");
        savedTimer.current = setTimeout(() => setStatus((s) => (s === "saved" ? "idle" : s)), SAVED_MS);
      }
    } catch (err) {
      if (startedIn === scopeRef.current) setStatus("error");
      reportError(err, "turn on roll-over");
    } finally {
      rolling.current = false;
    }
  }

  async function pin(id: number) {
    const r = rowById(id);
    if (!r || !canEdit || pinning.current) return;
    pinning.current = true;
    const d = draftFor(r);
    const amountMinor = limitMinorOf(d);
    const clearing = isPinned(r, d);
    try {
      await setDefault.mutateAsync({
        categoryId: id,
        amountDollars: clearing ? 0 : amountMinor / 100,
        enableCarryOver: d.carry,
        ownerId,
      });
      toast.success(clearing ? "Cleared the default" : `Pinned ${formatMoney(amountMinor)} as the default`);
      dropDraft(id, d, scope);
    } catch (err) {
      reportError(err, "set default budget");
    } finally {
      pinning.current = false;
    }
  }

  async function toggleWeekly(id: number, showWeekly: boolean) {
    if (!isSelf || !canEdit) return;
    try {
      await setWeekly.mutateAsync({ id, showWeekly });
    } catch (err) {
      reportError(err, "change the weekly view");
    }
  }

  async function copyPrevious() {
    if (copying.current) return;
    copying.current = true;
    const prev = prevMonthName(month);
    try {
      const { copied } = await copyPrev.mutateAsync({ year, month, ownerId });
      toast.success(
        copied > 0
          ? `Copied ${copied} ${plural(copied, "budget", "budgets")} from ${prev}`
          : `Nothing new to copy from ${prev}`,
      );
    } catch (err) {
      reportError(err, "copy budgets");
    } finally {
      copying.current = false;
    }
  }

  async function toggleLock(lock: boolean) {
    if (locking.current) return;
    locking.current = true;
    try {
      const res = await setLock.mutateAsync(lock);
      toast.success(`${lock ? "Locked in" : "Unlocked"} ${monthName(res.month)}`);
    } catch (err) {
      reportError(err, "change the month lock");
    } finally {
      locking.current = false;
    }
  }

  if (!report) {
    if (reportQ.isError && !isAuthRedirect(reportQ.error)) {
      return (
        <div className={styles.error} role="alert">
          <p>Couldn't load budgets.</p>
          <Button variant="secondary" size="sm" onClick={() => void reportQ.refetch()}>
            Retry
          </Button>
        </div>
      );
    }
    return (
      <div aria-busy="true">
        <div className={styles.skeleton} style={{ height: 112 }} aria-hidden="true" />
        <div className={styles.skeleton} style={{ height: 320 }} aria-hidden="true" />
      </div>
    );
  }

  const allRows = report.rows;
  const needle = search.trim().toLowerCase();
  const rows = allRows.filter((r) => r.categoryName.toLowerCase().includes(needle));
  const lock = lockQ.data;
  const showLock = isSelf && canEdit && lock && lock.year === year && lock.month === month;
  const prev = prevMonthName(month);
  const openRow = openId === null ? null : (allRows.find((r) => r.categoryId === openId) ?? null);

  return (
    <div>
      {!canEdit && (
        <p className={styles.notice}>
          <Info size={16} aria-hidden="true" className={styles.noticeIcon} />
          <span>
            Viewing <strong>{owner?.label ?? "this budget"}</strong> · read-only
          </span>
        </p>
      )}
      {showLock && <LockBanner lock={lock} busy={setLock.isPending} onToggle={(l) => void toggleLock(l)} />}
      {allRows.length === 0 ? (
        <EmptyState
          title="No categories yet"
          action={
            isSelf && canEdit ? (
              <Button icon={<Plus size={16} />} onClick={onNewCategory}>
                New category
              </Button>
            ) : undefined
          }
        />
      ) : (
        <>
          <CapSummary summary={planSummary(allRows, drafts)} timing={monthTiming(year, month, new Date())} />
          <Section
            title="Monthly budget"
            action={
              canEdit ? (
                <Button
                  variant="ghost"
                  size="sm"
                  icon={<Copy size={16} />}
                  disabled={copyPrev.isPending}
                  onClick={() => void copyPrevious()}
                >
                  Copy {prev}
                </Button>
              ) : undefined
            }
          >
            {rows.length === 0 ? (
              <p className={styles.noMatch}>No categories match "{search.trim()}".</p>
            ) : (
              <CapTable rows={rows} allRows={allRows} drafts={drafts} onOpen={setOpenId} />
            )}
            {canEdit && <SaveLine status={status} />}
          </Section>
        </>
      )}
      <CapSheet
        row={openRow}
        draft={openRow ? (drafts[openRow.categoryId] ?? draftOf(openRow)) : null}
        canEdit={canEdit}
        pinBusy={setDefault.isPending}
        weeklyEditable={isSelf && canEdit}
        status={canEdit ? <SaveLine status={status} /> : undefined}
        onDraft={(id, d) => updateDrafts((p) => ({ ...p, [id]: d }))}
        onCommit={(id) => void commit(id)}
        onCarry={onCarry}
        onCarryOn={setRolloverFor}
        onCarryChange={setRolloverFor}
        onPin={(id) => void pin(id)}
        onWeekly={(id, on) => void toggleWeekly(id, on)}
        onClose={() => setOpenId(null)}
      />
      {openRow && (
        <RolloverSheet
          open={rolloverFor === openRow.categoryId}
          categoryId={openRow.categoryId}
          categoryName={openRow.categoryName}
          year={year}
          month={month}
          ownerId={ownerId}
          busy={saveCarryPlan.isPending}
          carryOn={draftFor(openRow).carry}
          onCancel={() => setRolloverFor(null)}
          onConfirm={(choice) => void confirmRollover(openRow.categoryId, choice)}
        />
      )}
    </div>
  );
}
