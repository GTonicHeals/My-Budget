import { useId, useState } from "react";
import { isAuthRedirect } from "../../api/client";
import { useCarryHistory } from "../../api/queries";
import type { CarryHistory, CarryHistoryMonth, CarryMode, CarryPick, CarryTreatment, YearMonth } from "../../api/types";
import { Button } from "../../ui/Button";
import { formatMoney } from "../../ui/format";
import { Segmented } from "../../ui/Segmented";
import { Sheet } from "../../ui/Sheet";
import { NoBudgetPrompt, type NoBudgetChoice } from "./NoBudgetPrompt";
import styles from "./RolloverSheet.module.css";
import { broughtIn, monthKey, monthLabel, monthsBetween, needsPrompt, parseKey, toPayload, type Picks } from "./rollover";

export interface RolloverChoice {
  mode: CarryMode;
  keepStart: boolean;
  months: CarryPick[];
  rangeFrom: YearMonth | null;
  rangeTo: YearMonth | null;
}

interface Props {
  open: boolean;
  categoryId: number;
  categoryName: string;
  year: number;
  month: number;
  ownerId: string | null;
  busy: boolean;
  /** Roll-over is already on for this month (e.g. an older category): the button says Save, not Turn on. */
  carryOn?: boolean;
  onCancel(): void;
  onConfirm(choice: RolloverChoice): void;
}

type Range = { from: YearMonth; to: YearMonth };
type Shared = Omit<Props, "open" | "categoryName">;

const MODES = [
  { value: "Fresh", label: "Start fresh" },
  { value: "Pick", label: "Pick months" },
  { value: "Range", label: "Month range" },
] as const;

const signed = (minor: number) => formatMoney(minor, { cents: "auto", sign: true });
const indexOf = (m: YearMonth) => m.year * 12 + m.month - 1;
const toMap = (picks: CarryPick[]): Picks => new Map(picks.map((p) => [monthKey(p), p.treatment]));

/** A month's amount as listed: its leftover, or what its treatment makes of it once selected. */
function amountText(f: CarryHistoryMonth, t: CarryTreatment | undefined): string {
  if (t === "Ignore") return `${signed(0)} · ignored`;
  if (t === "Count" && !f.hasBudget) return `${signed(f.leftoverMinor)} · counted`;
  return signed(f.leftoverMinor);
}

/** The popup behind "Roll over leftover": which past months' leftover should carry into this month. */
export function RolloverSheet({ open, categoryName, ...rest }: Props) {
  return (
    <Sheet open={open} onClose={rest.onCancel} title={`Roll over leftover · ${categoryName}`}>
      {open && <Loader {...rest} />}
    </Sheet>
  );
}

function Loader(props: Shared) {
  const { categoryId, year, month, ownerId } = props;
  const first = useCarryHistory(categoryId, year, month, ownerId, null);
  // The prefill depends on the month's roll-over flag, which may have changed since the cached copy:
  // start only from history fetched since the sheet opened. Once started, later refetches don't reset it.
  const [ready, setReady] = useState(false);
  if (!ready && first.data && first.isFetchedAfterMount && !first.isError) setReady(true);
  if (ready && first.data) return <Picker key={`${categoryId}-${year}-${month}`} history={first.data} {...props} />;
  const failed = first.isError && !isAuthRedirect(first.error);
  return (
    <div className={styles.rolloverBody}>
      {failed ? (
        <div className={styles.rolloverError} role="alert">
          <p>Couldn't load past months.</p>
          <Button variant="secondary" size="sm" onClick={() => void first.refetch()}>
            Retry
          </Button>
        </div>
      ) : (
        <div aria-busy="true">
          <div className={styles.rolloverSkeleton} style={{ height: 40 }} aria-hidden="true" />
          <div className={styles.rolloverSkeleton} style={{ height: 200 }} aria-hidden="true" />
        </div>
      )}
      <Footer total={null} confirmLabel="Turn on" disabled onCancel={props.onCancel} onConfirm={() => {}} />
    </div>
  );
}

interface OlderPage {
  before: string;
  months: CarryHistoryMonth[];
  hasOlder: boolean;
}

function Picker({ history, categoryId, year, month, ownerId, busy, carryOn = false, onCancel, onConfirm }: Shared & { history: CarryHistory }) {
  // One prefill for the whole session, so keepStart, auto months and the label match the picks.
  const [prefill] = useState(() => history.prefill);
  const auto = prefill.keepStart ? prefill.autoMonths : [];

  const [mode, setMode] = useState<CarryMode>(prefill.mode);
  const [pickSel, setPickSel] = useState<Picks>(() => (prefill.mode === "Pick" ? toMap(prefill.picks) : new Map()));
  const [rangeSel, setRangeSel] = useState<Picks>(() => (prefill.mode === "Range" ? toMap(prefill.picks) : new Map()));
  const [range, setRange] = useState<Range | null>(() =>
    prefill.mode === "Range" && prefill.rangeFrom && prefill.rangeTo ? { from: prefill.rangeFrom, to: prefill.rangeTo } : null,
  );
  // An "All negative" / "All ignore" answer holds for the rest of this popup session.
  const [remembered, setRemembered] = useState<CarryTreatment | null>(null);
  // No-budget months waiting for an answer, asked one at a time.
  const [queue, setQueue] = useState<string[]>([]);

  // "Show older": each page is fetched with before = the oldest month loaded so far, and kept.
  const [pages, setPages] = useState<OlderPage[]>([]);
  const [before, setBefore] = useState<string | null>(null);
  const older = useCarryHistory(before ? categoryId : null, year, month, ownerId, before);
  if (before && older.data && !pages.some((p) => p.before === before)) {
    setPages([...pages, { before, months: older.data.months, hasOlder: older.data.hasOlder }]);
  }
  const loadingOlder = before !== null && !pages.some((p) => p.before === before) && !older.isError;

  const loaded: CarryHistoryMonth[] = [];
  const seen = new Set<string>();
  for (const m of [...history.months, ...pages.flatMap((p) => p.months)]) {
    const k = monthKey(m);
    if (!seen.has(k)) {
      seen.add(k);
      loaded.push(m);
    }
  }
  const hasOlder = pages.length ? pages[pages.length - 1].hasOlder : history.hasOlder;
  // Saved picks that aren't loaded still count and are sent back on save.
  const facts = new Map<string, CarryHistoryMonth>(prefill.pickFacts.map((f) => [monthKey(f), f]));
  for (const m of loaded) facts.set(monthKey(m), m);

  const sel = mode === "Range" ? rangeSel : pickSel;
  const setSel = mode === "Range" ? setRangeSel : setPickSel;
  const total = broughtIn(mode === "Fresh" ? new Map() : sel, facts, auto);
  const asking = queue.length ? (facts.get(queue[0]) ?? null) : null;

  /** The treatment a newly selected month gets without asking; null when the user must choose. */
  function treatmentOf(f: CarryHistoryMonth): CarryTreatment | null {
    if (needsPrompt(f)) return remembered;
    return f.hasBudget ? "Count" : "Ignore";
  }

  function togglePick(key: string) {
    const next = new Map(pickSel);
    if (next.delete(key)) return setPickSel(next);
    const f = facts.get(key);
    if (!f) return;
    const t = treatmentOf(f);
    if (t === null) return setQueue([key]);
    next.set(key, t);
    setPickSel(next);
  }

  function applyRange(a: YearMonth, b: YearMonth) {
    const [lo, hi] = indexOf(a) <= indexOf(b) ? [a, b] : [b, a];
    // Loaded months are passed in whole; keep only the year and month.
    const from = { year: lo.year, month: lo.month };
    const to = { year: hi.year, month: hi.month };
    const next = new Map<string, CarryTreatment>();
    const pending: string[] = [];
    // Newest first, the order the months are listed in.
    for (const m of monthsBetween(from, to).reverse()) {
      const k = monthKey(m);
      const prev = rangeSel.get(k);
      const f = facts.get(k);
      // Range ends are limited to months with facts (see RangeSelects), so a month without either is skipped.
      if (!prev && !f) continue;
      const t = prev ?? treatmentOf(f!);
      if (t === null) {
        // Held as Ignore until answered; dismissing the prompt leaves it that way.
        next.set(k, "Ignore");
        pending.push(k);
      } else next.set(k, t);
    }
    setRange({ from, to });
    setRangeSel(next);
    setQueue(pending);
  }

  function changeMode(v: CarryMode) {
    setMode(v);
    if (v === "Range" && !range && loaded.length) applyRange(loaded[0], loaded[0]);
  }

  function answer(choice: NoBudgetChoice) {
    const key = queue[0];
    const t: CarryTreatment = choice === "negative" || choice === "allNegative" ? "Count" : "Ignore";
    const next = new Map(sel);
    next.set(key, t);
    if (choice === "allNegative" || choice === "allIgnore") {
      setRemembered(t);
      for (const k of next.keys()) {
        const f = facts.get(k);
        if (f && needsPrompt(f)) next.set(k, t);
      }
      setQueue([]);
    } else setQueue(queue.slice(1));
    setSel(next);
  }

  function dismiss() {
    // Pick: the month was never ticked. Range: it stays in as Ignore.
    setQueue(queue.slice(1));
  }

  function showOlder() {
    const next = monthKey(loaded[loaded.length - 1]);
    if (next === before) void older.refetch();
    else setBefore(next);
  }

  function confirm() {
    onConfirm({ mode, keepStart: prefill.keepStart, ...toPayload(mode, sel, range) });
  }

  // Every month the range covers that we know about, loaded or from the saved picks, so the rows add up to Brings in.
  const inRange = range
    ? [...facts.values()]
        .filter((m) => indexOf(m) >= indexOf(range.from) && indexOf(m) <= indexOf(range.to))
        .sort((a, b) => indexOf(b) - indexOf(a))
    : [];

  return (
    <div className={styles.rolloverBody}>
      <p className={styles.rolloverHeading}>How much history should count?</p>
      <Segmented label="History" options={MODES} value={mode} onChange={changeMode} fullWidth />

      {mode === "Fresh" && <p className={styles.rolloverDetail}>Only this month onward. Leftover starts at $0.</p>}

      {mode === "Pick" && (
        <ul className={styles.rolloverList}>
          {loaded.map((m) => (
            <PickRow key={monthKey(m)} m={m} t={pickSel.get(monthKey(m))} onToggle={() => togglePick(monthKey(m))} />
          ))}
        </ul>
      )}

      {mode === "Range" && (
        <>
          {range && <RangeSelects range={range} facts={facts} onChange={applyRange} />}
          <ul className={styles.rolloverList}>
            {inRange.map((m) => (
              <ReadRow key={monthKey(m)} m={m} text={amountText(m, rangeSel.get(monthKey(m)))} tag={m.hasBudget ? null : "No budget"} />
            ))}
          </ul>
        </>
      )}

      {mode !== "Fresh" && hasOlder && (
        <Button variant="ghost" size="sm" className={styles.rolloverOlder} disabled={loadingOlder} onClick={showOlder}>
          Show older
        </Button>
      )}

      {auto.length > 0 && (
        <ul className={styles.rolloverList}>
          {auto.map((m) => (
            <ReadRow
              key={monthKey(m)}
              m={m}
              text={signed(m.hasBudget && m.carryOn ? m.leftoverMinor : 0)}
              tag="Counting automatically"
            />
          ))}
        </ul>
      )}

      <Footer
        total={total}
        confirmLabel={prefill.keepStart || carryOn ? "Save" : "Turn on"}
        // A range needs both ends; with nothing loaded there is none to pick.
        disabled={busy || (mode === "Range" && !range)}
        onCancel={onCancel}
        onConfirm={confirm}
      />
      <NoBudgetPrompt month={asking} onChoose={answer} onDismiss={dismiss} />
    </div>
  );
}

function PickRow({ m, t, onToggle }: { m: CarryHistoryMonth; t: CarryTreatment | undefined; onToggle(): void }) {
  const detailId = useId();
  const checked = t !== undefined;
  return (
    <li>
      <button
        type="button"
        role="checkbox"
        aria-checked={checked}
        aria-label={monthLabel(m)}
        aria-describedby={detailId}
        className={`${styles.rolloverRow} ${styles.rolloverPick} pm-tap`}
        onClick={onToggle}
      >
        <span className={`${styles.rolloverBox} ${checked ? styles.rolloverChecked : ""}`} aria-hidden="true" />
        <span className={styles.rolloverMonth}>{monthLabel(m)}</span>
        <span id={detailId} className={styles.rolloverRight}>
          {!m.hasBudget && <span className={styles.rolloverTag}>No budget</span>}
          <span className={`${styles.rolloverAmount} num`}>{amountText(m, t)}</span>
        </span>
      </button>
    </li>
  );
}

function ReadRow({ m, text, tag }: { m: CarryHistoryMonth; text: string; tag: string | null }) {
  return (
    <li className={styles.rolloverRow}>
      <span className={styles.rolloverMonth}>{monthLabel(m)}</span>
      <span className={styles.rolloverRight}>
        {tag && <span className={styles.rolloverTag}>{tag}</span>}
        <span className={`${styles.rolloverAmount} num`}>{text}</span>
      </span>
    </li>
  );
}

function RangeSelects({
  range,
  facts,
  onChange,
}: {
  range: Range;
  facts: ReadonlyMap<string, CarryHistoryMonth>;
  onChange(a: YearMonth, b: YearMonth): void;
}) {
  const fromId = useId();
  const toId = useId();
  // Each end may only move to a month whose range with the other end is all known months (loaded or
  // saved), so every month saved was shown and, if it had no budget, asked about.
  const covered = (a: YearMonth, b: YearMonth) => {
    const [lo, hi] = indexOf(a) <= indexOf(b) ? [a, b] : [b, a];
    return monthsBetween(lo, hi).every((m) => facts.has(monthKey(m)));
  };
  const optionsFor = (other: YearMonth, self: YearMonth) => {
    const keys = new Set([...facts.values()].filter((m) => covered(m, other)).map(monthKey));
    keys.add(monthKey(self));
    return [...keys]
      .sort()
      .reverse()
      .map((k) => (
        <option key={k} value={k}>
          {monthLabel(parseKey(k))}
        </option>
      ));
  };
  return (
    <div className={styles.rolloverRange}>
      <label className={styles.rolloverField} htmlFor={fromId}>
        <span>From</span>
        <select id={fromId} value={monthKey(range.from)} onChange={(e) => onChange(parseKey(e.target.value), range.to)}>
          {optionsFor(range.to, range.from)}
        </select>
      </label>
      <label className={styles.rolloverField} htmlFor={toId}>
        <span>To</span>
        <select id={toId} value={monthKey(range.to)} onChange={(e) => onChange(range.from, parseKey(e.target.value))}>
          {optionsFor(range.from, range.to)}
        </select>
      </label>
    </div>
  );
}

function Footer({
  total,
  confirmLabel,
  disabled,
  onCancel,
  onConfirm,
}: {
  total: number | null;
  confirmLabel: string;
  disabled: boolean;
  onCancel(): void;
  onConfirm(): void;
}) {
  return (
    <div className={styles.rolloverFoot}>
      <p className={`${styles.rolloverTotal} num`} aria-live="polite">
        {total === null ? "" : `Brings in: ${signed(total)}`}
      </p>
      <div className={styles.rolloverActions}>
        <Button variant="secondary" onClick={onCancel}>
          Cancel
        </Button>
        <Button disabled={disabled} onClick={onConfirm}>
          {confirmLabel}
        </Button>
      </div>
    </div>
  );
}
