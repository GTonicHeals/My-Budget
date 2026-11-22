import { Link } from "react-router";
import type { SpendingAnalysis } from "../../api/types";
import { useMonth } from "../../shell/MonthContext";
import { formatMoney } from "../../ui/format";
import { seriesColorMap } from "../../ui/series";
import { Sparkline } from "../../ui/Sparkline";
import { SplitBar } from "../../ui/SplitBar";
import { StackedColumns } from "../../ui/StackedColumns";
import { stackCategories } from "../home/stack";
import { asOfMonthName, categoryHref, changeChip, splitModel } from "./analysis";
import { CashflowChart } from "./CashflowChart";
import styles from "./Breakdown.module.css";

export type BreakdownView = "category" | "month";

interface BreakdownProps {
  data: SpendingAnalysis;
  view: BreakdownView;
  onView: (v: BreakdownView) => void;
}

const EMPTY = "No spending in this window yet.";
const CHIP_CLASS = { up: styles.up, down: styles.down, flat: styles.flat, none: styles.flat } as const;

function ByCategory({ data }: { data: SpendingAnalysis }) {
  const { href } = useMonth();
  const { categories, trend } = data;
  if (categories.length === 0) return <p className={styles.muted}>{EMPTY}</p>;
  const labels = trend.map((p) => p.label);
  const colors = seriesColorMap(categories);
  const split = splitModel(categories);
  const month = asOfMonthName(data.asOf);
  const maxShare = Math.max(...categories.map((c) => c.sharePct), 1);
  return (
    <>
      {split.segments.length > 0 && (
        <div className={styles.split}>
          <div className={styles.splitHead}>
            <span>{month} so far</span>
            <strong>{formatMoney(split.totalMinor)}</strong>
          </div>
          <SplitBar segments={split.segments} ariaLabel={`${month} spending by category`} />
        </div>
      )}
      <p className={styles.hint}>Last {data.months} months · change is last month vs your average</p>
      <ul className={styles.rows}>
        {categories.map((c) => {
          const color = colors.get(c.categoryId) ?? "var(--series-other)";
          const chip = changeChip(c, data.baselineReady);
          const total = formatMoney(c.totalMinor);
          return (
            <li key={c.categoryId}>
              <Link
                className={`${styles.row} pm-tap`}
                to={href(categoryHref(c.categoryId, trend))}
                aria-label={`${c.name}, ${total}, ${chip.plainText}`}
              >
                <span className={styles.swatch} style={{ background: color }} aria-hidden="true" />
                <span className={styles.name}>{c.name}</span>
                <span className={styles.sub}>
                  {c.group} · {c.sharePct}%
                </span>
                <span className={styles.shareBar} aria-hidden="true">
                  <span style={{ width: `${(c.sharePct / maxShare) * 100}%`, background: color }} />
                </span>
                <span className={styles.spark}>
                  <Sparkline values={c.monthlyMinor} labels={labels} color={color} />
                </span>
                <span className={styles.total}>{total}</span>
                <span className={`${styles.chip} ${CHIP_CLASS[chip.tone]}`} title={chip.title ?? undefined}>
                  {chip.text}
                </span>
              </Link>
            </li>
          );
        })}
      </ul>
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
      <p className={styles.hint}>Money in vs. out, month by month</p>
      <CashflowChart trend={trend} />
    </>
  );
}

export function Breakdown({ data, view, onView }: BreakdownProps) {
  return (
    <section className={styles.card}>
      <div className={styles.head}>
        <h2>Where it goes</h2>
        <div role="group" aria-label="Breakdown" className={styles.toggle}>
          {(["category", "month"] as const).map((v) => (
            <button
              key={v}
              type="button"
              className={`${styles.toggleBtn} pm-tap`}
              aria-pressed={view === v}
              onClick={() => onView(v)}
            >
              {v === "category" ? "By category" : "By month"}
            </button>
          ))}
        </div>
      </div>
      {view === "category" ? <ByCategory data={data} /> : <ByMonth data={data} />}
    </section>
  );
}
