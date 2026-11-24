import type { RecurringItem } from "../../../api/types";
import { formatShortDate } from "../../../ui/dates";
import { formatMoney } from "../../../ui/format";
import { ListRow, Swatch } from "../../../ui/ListRow";
import { categoryColor } from "../../../ui/series";
import { allocLabel, FREQ_LABEL, relativeDue } from "./recurring";
import styles from "./Recurring.module.css";

export interface RecurringListProps {
  items: RecurringItem[];
  colorOf(categoryId: number): string | null | undefined;
  onEdit(item: RecurringItem): void;
  onToggle(item: RecurringItem, isActive: boolean): void;
}

function allocations(item: RecurringItem): string[] {
  const out: string[] = [];
  if (item.savingsAccountName) {
    const alloc = allocLabel(item);
    out.push(alloc ? `${item.savingsAccountName}: ${alloc}` : item.savingsAccountName);
  }
  if (item.debtName && item.debtAllocationAmountMinor != null) {
    out.push(`${item.debtName}: ${formatMoney(item.debtAllocationAmountMinor)}`);
  }
  return out;
}

export function RecurringList({ items, colorOf, onEdit, onToggle }: RecurringListProps) {
  const today = new Date();
  return (
    <div>
      {items.map((item) => {
        const overdue = item.isActive && relativeDue(item.nextDueDate, today) === "overdue";
        const income = item.kind === "Income";
        const secondary = (
          <>
            {[item.description, FREQ_LABEL[item.frequency], formatShortDate(item.nextDueDate)].filter(Boolean).join(" · ")}
            {overdue ? <span className={styles.overdue}>{" · overdue"}</span> : null}
            {allocations(item).map((a) => ` · ${a}`).join("")}
          </>
        );
        return (
          <div key={item.id} className={styles.row} data-inactive={item.isActive ? undefined : "true"}>
            <div className={styles.rowMain}>
              <ListRow
                leading={<Swatch color={categoryColor(item.categoryId, colorOf(item.categoryId))} />}
                title={item.categoryName}
                secondary={secondary}
                trailing={formatMoney(income ? item.amountMinor : -item.amountMinor, { sign: true })}
                trailingTone={income ? "pos" : "ink"}
                onClick={() => onEdit(item)}
                aria-label={`Edit ${item.categoryName}`}
              />
            </div>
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
          </div>
        );
      })}
    </div>
  );
}
