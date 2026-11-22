import { Pencil, Trash2 } from "lucide-react";
import type { RecurringItem } from "../../../api/types";
import { formatMediumDate } from "../../../ui/dates";
import { formatMoney } from "../../../ui/format";
import { allocLabel, FREQ_LABEL, relativeDue } from "./recurring";
import styles from "./Recurring.module.css";

export interface RecurringListProps {
  items: RecurringItem[];
  onEdit(item: RecurringItem): void;
  onDelete(item: RecurringItem): void;
  onToggle(item: RecurringItem, isActive: boolean): void;
}

function Chips({ item }: { item: RecurringItem }) {
  const chips: string[] = [];
  if (item.savingsAccountName) {
    const alloc = allocLabel(item);
    chips.push(alloc ? `${item.savingsAccountName}: ${alloc}` : item.savingsAccountName);
  }
  if (item.debtName && item.debtAllocationAmountMinor != null) {
    chips.push(`${item.debtName}: ${formatMoney(item.debtAllocationAmountMinor)}`);
  }
  if (chips.length === 0) return <span className={styles.muted}>—</span>;
  return (
    <span className={styles.chips}>
      {chips.map((c) => (
        <span key={c} className={styles.chip}>
          {c}
        </span>
      ))}
    </span>
  );
}

export function RecurringList({ items, onEdit, onDelete, onToggle }: RecurringListProps) {
  const today = new Date();
  return (
    <ul className={styles.list}>
      <li className={styles.header} aria-hidden="true">
        <span>Category</span>
        <span>Frequency</span>
        <span className={styles.amountHead}>Amount</span>
        <span>Auto</span>
        <span>Next due</span>
        <span>Active</span>
      </li>
      {items.map((item) => {
        const rel = item.isActive ? relativeDue(item.nextDueDate, today) : null;
        const income = item.kind === "Income";
        return (
          <li key={item.id} className={styles.row} data-inactive={item.isActive ? undefined : "true"}>
            <span className={styles.name}>
              <strong>{item.categoryName}</strong>
              {item.description ? <span className={styles.desc}>{item.description}</span> : null}
            </span>
            <span className={styles.freq}>{FREQ_LABEL[item.frequency]}</span>
            <span className={`${styles.amount} ${income ? styles.pos : ""}`}>
              {formatMoney(income ? item.amountMinor : -item.amountMinor, { sign: true })}
            </span>
            <span className={styles.auto}>
              <Chips item={item} />
            </span>
            <span className={styles.due}>
              <span>{formatMediumDate(item.nextDueDate)}</span>
              {rel ? <span className={`${styles.rel} ${rel === "overdue" ? styles.overdue : ""}`}>{rel}</span> : null}
            </span>
            <span className={styles.controls}>
              <button
                type="button"
                role="switch"
                aria-checked={item.isActive}
                aria-label={`Active: ${item.categoryName}`}
                className={styles.switchHit}
                onClick={() => onToggle(item, !item.isActive)}
              >
                <span className={styles.track} aria-hidden="true">
                  <span className={styles.thumb} />
                </span>
              </button>
              <button type="button" className={styles.iconBtn} aria-label={`Edit ${item.categoryName}`} onClick={() => onEdit(item)}>
                <Pencil size={16} aria-hidden="true" />
              </button>
              <button type="button" className={styles.iconBtn} aria-label={`Delete ${item.categoryName}`} onClick={() => onDelete(item)}>
                <Trash2 size={16} aria-hidden="true" />
              </button>
            </span>
          </li>
        );
      })}
    </ul>
  );
}
