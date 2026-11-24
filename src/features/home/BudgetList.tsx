import type { BudgetMonth, BudgetMonthRow } from "../../api/types";
import { formatMoney } from "../../ui/format";
import { ListRow, Swatch } from "../../ui/ListRow";
import { ProgressBar } from "../../ui/ProgressBar";
import { Section } from "../../ui/Section";
import { categoryColor } from "../../ui/series";
import type { WeekHint } from "./weekHint";
import styles from "./BudgetList.module.css";

interface Props {
  month: BudgetMonth;
  onOpenCategory(categoryId: number): void;
  /** This week's line per category id (Show weekly categories, current month). */
  weekHints?: Map<number, WeekHint>;
}

const GROUP_ORDER = ["Essentials", "Lifestyle", "Goals"] as const;
const money = (minor: number) => formatMoney(minor, { cents: "auto" });

function Row({ row, week, onOpen }: { row: BudgetMonthRow; week?: WeekHint; onOpen(id: number): void }) {
  const over = row.status === "Over";
  const warn = row.status === "Warn";
  const tone = over ? "over" : warn ? "warn" : "ink";
  const pct = row.budgetMinor > 0 ? (row.spentMinor / row.budgetMinor) * 100 : 0;
  return (
    <ListRow
      leading={<Swatch color={categoryColor(row.categoryId, row.colorHex)} />}
      title={row.name}
      secondary={row.hasBudget ? `${money(row.spentMinor)} of ${money(row.budgetMinor)}` : "No budget"}
      trailing={row.hasBudget ? (over ? `${money(-row.leftMinor)} over` : `${money(row.leftMinor)} left`) : money(row.spentMinor)}
      trailingTone={row.hasBudget ? tone : "ink"}
      progress={
        row.hasBudget || week ? (
          <>
            {row.hasBudget && <ProgressBar pct={pct} tone={over ? "over" : warn ? "warn" : "ink"} label={`${row.name} spent`} />}
            {week && <p className={`${styles.week} ${styles[week.tone]} num`}>{week.text}</p>}
          </>
        ) : undefined
      }
      onClick={() => onOpen(row.categoryId)}
    />
  );
}

export function BudgetList({ month, onOpenCategory, weekHints }: Props) {
  return (
    <>
      {GROUP_ORDER.map((name) => {
        const g = month.groups.find((x) => x.group === name);
        if (!g) return null;
        const rows = g.categories.filter((c) => c.hasBudget || c.spentMinor > 0);
        if (rows.length === 0) return null;
        return (
          <Section key={name} title={name} action={<span className={`${styles.total} num`}>{`${money(g.spentMinor)} of ${money(g.budgetMinor)}`}</span>}>
            <div className={styles.rows}>
              {rows.map((row) => (
                <Row key={row.categoryId} row={row} week={weekHints?.get(row.categoryId)} onOpen={onOpenCategory} />
              ))}
            </div>
          </Section>
        );
      })}
    </>
  );
}
