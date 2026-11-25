import { useId, type ReactNode } from "react";
import type { BudgetReportRow } from "../../api/types";
import { formatMoney } from "../../ui/format";
import { MoneyField } from "../../ui/MoneyField";
import { ProgressBar } from "../../ui/ProgressBar";
import { Sheet } from "../../ui/Sheet";
import styles from "./CapSheet.module.css";
import { changeRowText, isPinned, limitMinorOf, rowView, weeklyLine, type CapDraft } from "./plan";

interface Props {
  /** The row being edited; null keeps the sheet closed. */
  row: BudgetReportRow | null;
  draft: CapDraft | null;
  canEdit: boolean;
  pinBusy: boolean;
  /** The weekly switch writes the category itself, so only the signed-in user's own categories qualify. */
  weeklyEditable: boolean;
  /** The plan's save status line, shown at the foot of the sheet. */
  status?: ReactNode;
  onDraft: (id: number, d: CapDraft) => void;
  onCommit: (id: number) => void;
  /** Turning roll-over off. */
  onCarry: (id: number, carry: boolean) => void;
  /** Turning roll-over on: opens the history picker rather than saving. */
  onCarryOn: (id: number) => void;
  /** Re-opens the history picker for a category whose roll-over is already on. */
  onCarryChange: (id: number) => void;
  onPin: (id: number) => void;
  onWeekly: (id: number, showWeekly: boolean) => void;
  onClose: () => void;
}

const CHANGE = "Change";
const money = (minor: number) => formatMoney(minor, { cents: "auto" });

function Switch({
  label,
  detail,
  checked,
  disabled,
  onToggle,
}: {
  label: string;
  detail?: string | null;
  checked: boolean;
  disabled: boolean;
  onToggle: () => void;
}) {
  const detailId = useId();
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={label}
      aria-describedby={detail ? detailId : undefined}
      className={`${styles.switch} ${checked ? styles.on : ""}`}
      disabled={disabled}
      onClick={onToggle}
    >
      <span className={styles.switchText}>
        <span className={styles.switchLabel}>{label}</span>
        {detail && (
          <span id={detailId} className={styles.switchDetail}>
            {detail}
          </span>
        )}
      </span>
      <span className={styles.track} aria-hidden="true">
        <span className={styles.knob} />
      </span>
    </button>
  );
}

/** Edits one category's budget for the month: amount, repeat (pin), roll-over (carry) and the weekly line. */
export function CapSheet({ row, draft, onClose, ...rest }: Props) {
  const { canEdit, onCommit } = rest;
  function close() {
    // Leaving the sheet saves a typed amount, as leaving the field would.
    if (row && canEdit) onCommit(row.categoryId);
    onClose();
  }
  return (
    <Sheet open={row !== null} onClose={close} title={row?.categoryName ?? ""}>
      {row && draft && <Body row={row} d={draft} {...rest} />}
    </Sheet>
  );
}

function Body({
  row: r,
  d,
  canEdit,
  pinBusy,
  weeklyEditable,
  status,
  onDraft,
  onCommit,
  onCarry,
  onCarryOn,
  onCarryChange,
  onPin,
  onWeekly,
}: Omit<Props, "row" | "draft" | "onClose"> & { row: BudgetReportRow; d: CapDraft }) {
  const id = r.categoryId;
  const v = rowView(r, d);
  const wk = weeklyLine(r);
  const pinned = isPinned(r, d);
  const amount = limitMinorOf(d);
  return (
    <div className={styles.body}>
      <MoneyField
        id={`pm-cap-${id}`}
        label="Budget"
        aria-label={`${r.categoryName} budget`}
        value={d.limit}
        disabled={!canEdit}
        onChange={(limit) => onDraft(id, { ...d, limit })}
        onBlur={() => onCommit(id)}
        onKeyDown={(e) => {
          if (e.key === "Enter") onCommit(id);
        }}
      />
      <div className={styles.spent}>
        <p className={`${styles.spentLine} num`}>
          <span>{v.spentOf}</span>
          {v.hasBudget && <span className={v.tone === "ink" ? undefined : styles[v.tone]}>{v.remaining}</span>}
        </p>
        {v.hasBudget && <ProgressBar pct={v.pct} tone={v.tone} label={`${r.categoryName} spent`} />}
      </div>
      <div className={styles.switches}>
        <Switch
          label="Repeat every month"
          detail={!pinned && r.defaultBudgetMinor > 0 ? `Default ${money(r.defaultBudgetMinor)}` : null}
          checked={pinned}
          // There is nothing to repeat without an amount (as with roll-over below).
          disabled={!canEdit || pinBusy || amount === 0}
          onToggle={() => onPin(id)}
        />
        <Switch
          label="Roll over leftover"
          checked={d.carry}
          disabled={!canEdit || amount === 0}
          onToggle={() => (d.carry ? onCarry(id, false) : onCarryOn(id))}
        />
        {d.carry && (
          <button
            type="button"
            className={styles.rolloverChange}
            disabled={!canEdit}
            onClick={() => onCarryChange(id)}
          >
            {changeRowText(r, d).slice(0, -CHANGE.length)}
            <span className={styles.rolloverChangeLink}>{CHANGE}</span>
          </button>
        )}
        <Switch
          label="Show weekly"
          // The weekly line needs a monthly cap to split; say so rather than silently showing nothing.
          detail={r.showWeekly && amount === 0 ? "Shows once there's a budget" : null}
          checked={r.showWeekly}
          disabled={!weeklyEditable}
          onToggle={() => onWeekly(id, !r.showWeekly)}
        />
      </div>
      {wk && (
        <div className={styles.weekly} role="group" aria-label="This week">
          <p className={styles.weeklyHead}>
            <span>This week</span>
            <span className={`num ${wk.tone === "over" ? styles.over : ""}`}>{wk.leftText}</span>
          </p>
          <p className={`${styles.weeklyDetail} num`}>
            {`${wk.ofText} · ${wk.basis}${wk.pace ? ` · ${wk.pace === "ahead" ? "ahead of pace" : "on pace"}` : ""}`}
          </p>
        </div>
      )}
      {status}
    </div>
  );
}
