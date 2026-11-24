import { useSearchParams } from "react-router";
import { isAuthRedirect } from "../../api/client";
import { useReports } from "../../api/queries";
import { Button } from "../../ui/Button";
import { PageHeader } from "../../ui/PageHeader";
import { Segmented } from "../../ui/Segmented";
import { parseMonths, parseView } from "./analysis";
import { Breakdown } from "./Breakdown";
import { HabitsCard, MerchantsCard, SubscriptionsCard, WeekdayCard } from "./ListCards";
import { InsightsCard, KpiRow, PaceCard } from "./SummaryCards";
import styles from "./AnalyzePage.module.css";

const RANGES = [
  { value: 3, label: "3M", ariaLabel: "3 months" },
  { value: 6, label: "6M", ariaLabel: "6 months" },
  { value: 12, label: "1Y", ariaLabel: "12 months" },
] as const;

export function AnalyzePage() {
  const [params, setParams] = useSearchParams();
  const months = parseMonths(params.get("months"));
  const view = parseView(params.get("view"));
  const q = useReports(months);

  function setMonths(n: number) {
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
      <PageHeader title="Analyze">
        <Segmented label="Range" options={RANGES} value={months} onChange={setMonths} />
      </PageHeader>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your analysis.</p>
          <Button variant="secondary" onClick={() => void q.refetch()}>
            Retry
          </Button>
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
          <PaceCard pace={data.pace} trend={data.trend} />
          <InsightsCard insights={data.insights} trend={data.trend} />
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
