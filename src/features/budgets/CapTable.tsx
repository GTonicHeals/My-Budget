import type { BudgetReportRow } from "../../api/types";
import { formatMoney } from "../../ui/format";
import { ListRow, Swatch } from "../../ui/ListRow";
import { ProgressBar } from "../../ui/ProgressBar";
import { categoryColor } from "../../ui/series";
import styles from "./CapTable.module.css";
import { draftOf, planSummary, rolledOverText, rowView, weeklyLine, type CapDraft } from "./plan";

interface Props {
  /** Rows shown (after filtering). */
  rows: BudgetReportRow[];
  /** All rows; the total uses these so it does not change with the filter. */
  allRows: BudgetReportRow[];
  drafts: Record<number, CapDraft>;
  onOpen: (id: number) => void;
}

const money = (minor: number) => formatMoney(minor, { cents: "auto" });

function CapRow({ row: r, draft: d, onOpen }: { row: BudgetReportRow; draft: CapDraft; onOpen: (id: number) => void }) {
  const v = rowView(r, d);
  const rolled = rolledOverText(r, d);
  const wk = weeklyLine(r);
  const progress =
    v.hasBudget || wk ? (
      <>
        {v.hasBudget && <ProgressBar pct={v.pct} tone={v.tone} label={`${r.categoryName} spent`} />}
        {wk && (
          <p className={`${styles.weekly} ${wk.tone === "over" ? styles.over : ""}`}>This week {wk.leftText}</p>
        )}
      </>
    ) : undefined;
  return (
    <ListRow
      leading={<Swatch color={categoryColor(r.categoryId, r.colorHex)} />}
      title={r.categoryName}
      secondary={rolled ? `${v.spentOf} · ${rolled}` : v.spentOf}
      trailing={v.remaining}
      trailingTone={v.hasBudget ? v.tone : "muted"}
      progress={progress}
      onClick={() => onOpen(r.categoryId)}
    />
  );
}

export function CapTable({ rows, allRows, drafts, onOpen }: Props) {
  const total = planSummary(allRows, drafts);
  return (
    <div className={styles.list}>
      <div className={styles.rows}>
        {rows.map((r) => (
          <CapRow key={r.categoryId} row={r} draft={drafts[r.categoryId] ?? draftOf(r)} onOpen={onOpen} />
        ))}
      </div>
      {total.budgetMinor > 0 && (
        <p data-testid="cap-total" className={styles.total}>
          <span>Total</span>
          <span className="num">{`${money(total.spentMinor)} of ${money(total.budgetMinor)}`}</span>
        </p>
      )}
    </div>
  );
}
