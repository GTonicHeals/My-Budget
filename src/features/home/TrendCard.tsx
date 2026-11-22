import { useState } from "react";
import { isAuthRedirect } from "../../api/client";
import { useReports } from "../../api/queries";
import { StackedColumns } from "../../ui/StackedColumns";
import { stackCategories } from "./stack";
import styles from "./TrendCard.module.css";

const RANGES = [
  { label: "3M", months: 3 },
  { label: "6M", months: 6 },
  { label: "1Y", months: 12 },
] as const;

export function TrendCard({ isSelf }: { isSelf: boolean }) {
  const [months, setMonths] = useState<3 | 6 | 12>(6);
  const { data, isError, error } = useReports(months);
  const series = data ? stackCategories(data.categories) : [];

  return (
    <section className={styles.card} aria-labelledby="trend-title">
      <div className={styles.head}>
        <h2 id="trend-title" className={styles.title}>Spending by month</h2>
        <div className={styles.chips} role="group" aria-label="Range">
          {RANGES.map((r) => (
            <button
              key={r.label}
              type="button"
              className={`pm-tap ${styles.chip} ${r.months === months ? styles.active : ""}`}
              aria-pressed={r.months === months}
              onClick={() => setMonths(r.months)}
            >
              {r.label}
            </button>
          ))}
        </div>
      </div>
      {!isSelf && <p className={styles.note}>Trends show your own spending.</p>}
      {isError && !isAuthRedirect(error) && <p className={styles.note}>Could not load spending.</p>}
      {data && series.length === 0 && <p className={styles.note}>No spending yet in this period.</p>}
      {data && series.length > 0 && (
        <StackedColumns labels={data.trend.map((t) => t.label)} series={series} ariaLabel="Spending by month, stacked by category" />
      )}
    </section>
  );
}
