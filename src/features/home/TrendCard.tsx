import { useState } from "react";
import { isAuthRedirect } from "../../api/client";
import { useReports } from "../../api/queries";
import { Section } from "../../ui/Section";
import { StackedColumns } from "../../ui/StackedColumns";
import { stackCategories } from "./stack";
import styles from "./TrendCard.module.css";

const RANGES = [
  { label: "3M", months: 3 },
  { label: "6M", months: 6 },
  { label: "1Y", months: 12 },
] as const;

/** Spending by month. Renders nothing when there is no trend to show (own data only, 2+ months with spend). */
export function TrendCard({ isSelf }: { isSelf: boolean }) {
  const [months, setMonths] = useState<3 | 6 | 12>(6);
  const { data, isError, error } = useReports(months);
  if (!isSelf) return null;
  if (isError && !isAuthRedirect(error)) return <p className={styles.note}>Could not load spending.</p>;
  if (!data) return null;

  const series = stackCategories(data.categories);
  const monthsWithSpend = data.trend.filter((_, i) => series.some((s) => (s.values[i] ?? 0) > 0)).length;
  if (monthsWithSpend < 2) return null;

  return (
    <Section
      title="Spending by month"
      action={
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
      }
    >
      <StackedColumns labels={data.trend.map((t) => t.label)} series={series} ariaLabel="Spending by month, stacked by category" />
    </Section>
  );
}
