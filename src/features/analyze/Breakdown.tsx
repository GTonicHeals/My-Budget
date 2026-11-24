import type { SpendingAnalysis } from "../../api/types";
import { useMonth } from "../../shell/MonthContext";
import { formatMoney } from "../../ui/format";
import { ListRow, Swatch } from "../../ui/ListRow";
import { ProgressBar } from "../../ui/ProgressBar";
import { Section } from "../../ui/Section";
import { Segmented } from "../../ui/Segmented";
import { categoryColor } from "../../ui/series";
import { SplitBar } from "../../ui/SplitBar";
import { StackedColumns } from "../../ui/StackedColumns";
import { stackCategories } from "../home/stack";
import { asOfMonthName, categoryHref, changeDelta, splitModel } from "./analysis";
import { CashflowChart } from "./CashflowChart";
import styles from "./Breakdown.module.css";

export type BreakdownView = "category" | "month";

interface BreakdownProps {
  data: SpendingAnalysis;
  view: BreakdownView;
  onView: (v: BreakdownView) => void;
}

const EMPTY = "No spending in this window yet.";
const VIEWS = [
  { value: "category", label: "By category" },
  { value: "month", label: "By month" },
] as const;
const DELTA_CLASS = { up: styles.up, down: styles.down, flat: styles.flat } as const;

function ByCategory({ data }: { data: SpendingAnalysis }) {
  const { href } = useMonth();
  const { categories, trend } = data;
  if (categories.length === 0) return <p className={styles.muted}>{EMPTY}</p>;
  const split = splitModel(categories);
  const month = asOfMonthName(data.asOf);
  const maxShare = Math.max(...categories.map((c) => c.sharePct), 1);
  return (
    <>
      {split.segments.length > 0 && (
        <div className={styles.split}>
          <div className={styles.splitHead}>
            <span>{month} so far</span>
            <strong className="num">{formatMoney(split.totalMinor)}</strong>
          </div>
          <SplitBar segments={split.segments} ariaLabel={`${month} spending by category`} />
        </div>
      )}
      <div>
        {categories.map((c) => {
          const color = categoryColor(c.categoryId, c.colorHex);
          const delta = changeDelta(c, data.baselineReady);
          const total = formatMoney(c.totalMinor);
          return (
            <ListRow
              key={c.categoryId}
              href={href(categoryHref(c.categoryId, trend))}
              aria-label={`${c.name}, ${total}${delta ? `, ${delta.plainText}` : ""}`}
              leading={<Swatch color={color} />}
              title={c.name}
              secondary={
                <>
                  {c.sharePct}%
                  {delta && (
                    <>
                      {" · "}
                      <span className={DELTA_CLASS[delta.tone]} title={delta.title}>
                        {delta.text}
                      </span>
                    </>
                  )}
                </>
              }
              trailing={total}
              progress={<ProgressBar pct={(c.sharePct / maxShare) * 100} label={`${c.name} share`} color={color} />}
            />
          );
        })}
      </div>
    </>
  );
}

function ByMonth({ data }: { data: SpendingAnalysis }) {
  const { categories, trend } = data;
  return (
    <>
      <h3 className={styles.sectionTitle}>Spending by month</h3>
      {categories.length === 0 ? (
        <p className={styles.muted}>{EMPTY}</p>
      ) : (
        <StackedColumns
          labels={trend.map((p) => p.label)}
          series={stackCategories(categories)}
          ariaLabel="Spending by month, stacked by category"
        />
      )}
      <h3 className={styles.sectionTitle}>Cashflow trend</h3>
      <CashflowChart trend={trend} />
    </>
  );
}

export function Breakdown({ data, view, onView }: BreakdownProps) {
  return (
    <Section title="Where it goes" action={<Segmented label="Breakdown" options={VIEWS} value={view} onChange={onView} />}>
      <div className={styles.body}>{view === "category" ? <ByCategory data={data} /> : <ByMonth data={data} />}</div>
    </Section>
  );
}
