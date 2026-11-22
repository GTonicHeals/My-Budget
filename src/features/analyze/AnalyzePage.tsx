import { useSearchParams } from "react-router";
import { isAuthRedirect } from "../../api/client";
import { useReports } from "../../api/queries";
import { useMonth } from "../../shell/MonthContext";
import { parseMonths, parseView, windowLabel } from "./analysis";
import { Breakdown } from "./Breakdown";
import { HabitsCard, MerchantsCard, SubscriptionsCard, WeekdayCard } from "./ListCards";
import { InsightsCard, KpiRow, PaceCard } from "./SummaryCards";
import styles from "./AnalyzePage.module.css";

const RANGES = [3, 6, 12] as const;

export function AnalyzePage() {
  // Anchored to today: the month picker is hidden here, but in-app links still carry ?m=.
  useMonth();
  const [params, setParams] = useSearchParams();
  const months = parseMonths(params.get("months"));
  const view = parseView(params.get("view"));
  const q = useReports(months);

  function setMonths(n: 3 | 6 | 12) {
    setParams(
      (p) => {
        const next = new URLSearchParams(p);
        if (n === 6) next.delete("months");
        else next.set("months", String(n));
        return next;
      },
      { replace: true },
    );
  }

  function setView(v: "category" | "month") {
    setParams(
      (p) => {
        const next = new URLSearchParams(p);
        if (v === "month") next.set("view", "month");
        else next.delete("view");
        return next;
      },
      { replace: true },
    );
  }

  const data = q.data;
  const failed = q.isError && !isAuthRedirect(q.error) && !data;

  return (
    <div className={styles.page}>
      <div className={styles.head}>
        <div className={styles.titles}>
          <h1 className={styles.heading}>Analyze</h1>
          {data && windowLabel(data.trend) && <p className={styles.sub}>{windowLabel(data.trend)}</p>}
        </div>
        <div role="group" aria-label="Range" className={styles.range}>
          {RANGES.map((n) => (
            <button
              key={n}
              type="button"
              className={`${styles.rangeBtn} pm-tap`}
              aria-pressed={months === n}
              onClick={() => setMonths(n)}
            >
              {n} months
            </button>
          ))}
        </div>
      </div>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your analysis.</p>
          <button type="button" className={`${styles.retry} pm-tap`} onClick={() => void q.refetch()}>
            Retry
          </button>
        </div>
      ) : !data ? (
        <div className={styles.body} aria-busy="true">
          <div className={styles.skeleton} style={{ height: 96 }} aria-hidden="true" />
          <div className={styles.skeleton} style={{ height: 220 }} aria-hidden="true" />
          <div className={styles.skeleton} style={{ height: 320 }} aria-hidden="true" />
        </div>
      ) : (
        <div className={`${styles.body} ${q.isPlaceholderData ? styles.stale : ""}`} aria-busy={q.isPlaceholderData || undefined}>
          <KpiRow data={data} />
          <div className={styles.two}>
            <PaceCard pace={data.pace} trend={data.trend} />
            <InsightsCard insights={data.insights} trend={data.trend} />
          </div>
          <Breakdown data={data} view={view} onView={setView} />
          <div className={styles.two}>
            <MerchantsCard merchants={data.merchants} />
            <WeekdayCard avg={data.weekdayAvgMinor} />
          </div>
          <div className={styles.two}>
            <SubscriptionsCard subscriptions={data.subscriptions} monthlyMinor={data.monthlyDripMinor} />
            <HabitsCard habits={data.habits} monthlyMinor={data.monthlyHabitsMinor} />
          </div>
        </div>
      )}
    </div>
  );
}
