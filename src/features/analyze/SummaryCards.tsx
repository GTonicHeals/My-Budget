import { ChevronRight, Info, TrendingDown, TrendingUp, TriangleAlert } from "lucide-react";
import type { ComponentType } from "react";
import { Link } from "react-router";
import type { InsightSeverity, MonthPace, ReportTrendPoint, SpendingAnalysis, SpendingInsight } from "../../api/types";
import { useMonth } from "../../shell/MonthContext";
import { EmptyState } from "../../ui/EmptyState";
import { formatMoney } from "../../ui/format";
import { ListRow, Swatch } from "../../ui/ListRow";
import { Section } from "../../ui/Section";
import { StatRow } from "../../ui/Stat";
import { categoryHref, kpiTiles, paceRows, paceView } from "./analysis";
import styles from "./SummaryCards.module.css";

export function KpiRow({ data }: { data: SpendingAnalysis }) {
  return <StatRow label="Totals" stats={kpiTiles(data)} />;
}

export function PaceCard({ pace, trend }: { pace: MonthPace; trend: ReportTrendPoint[] }) {
  const { href } = useMonth();
  const v = paceView(pace);
  const rows = paceRows(pace);
  return (
    <Section title="This month" action={<span className={styles.hint}>{v.hint}</span>}>
      {v.empty ? (
        <EmptyState title="No spending yet" />
      ) : (
        <>
          <div className={styles.big}>
            <span className={styles.bigLabel}>{v.label}</span>
            <span className={`${styles.bigValue} num`}>{formatMoney(v.bigMinor, { cents: "auto" })}</span>
            {v.notes.length > 0 && (
              <span className={styles.sub}>
                {v.notes.map((n, i) => (
                  <span key={n.text}>
                    {i > 0 && " · "}
                    <span className={n.tone === "bad" ? styles.bad : undefined}>{n.text}</span>
                  </span>
                ))}
              </span>
            )}
          </div>
          <div
            className={styles.track}
            role="img"
            aria-label={`Spent ${formatMoney(pace.spentMinor)}, projected ${formatMoney(pace.projectedMinor)}`}
          >
            <span className={styles.projected} style={{ width: `${v.projectedPct}%` }} />
            <span className={styles.spent} style={{ width: `${v.spentPct}%` }} />
            {v.budgetPct !== null && (
              <span
                className={styles.budgetTick}
                style={{ left: `${v.budgetPct}%` }}
                title={`Budget ${formatMoney(pace.budgetedMinor)}`}
              />
            )}
          </div>
          {rows.length > 0 && (
            <div className={styles.rows}>
              {rows.map((r) => (
                <ListRow
                  key={r.categoryId}
                  href={href(categoryHref(r.categoryId, trend))}
                  leading={<Swatch color={r.color} />}
                  title={r.name}
                  secondary={r.flag?.text}
                  trailing={
                    <>
                      {r.spentText} <span className={styles.budget}>{r.budgetText}</span>
                    </>
                  }
                  trailingTone={r.flag?.tone ?? "ink"}
                  progress={
                    <span className={styles.rowBar} aria-hidden="true">
                      <span className={styles.rowProjected} style={{ width: `${r.projectedPct}%`, background: r.color }} />
                      <span className={styles.rowSpent} style={{ width: `${r.spentPct}%`, background: r.color }} />
                      <span className={styles.rowCap} style={{ left: `${Math.min(r.capPct, 100)}%` }} />
                    </span>
                  }
                />
              ))}
            </div>
          )}
        </>
      )}
    </Section>
  );
}

const SEVERITY: Record<
  InsightSeverity,
  { Icon: ComponentType<{ size?: number; "aria-hidden"?: boolean }>; label: string; tone: string }
> = {
  Alert: { Icon: TriangleAlert, label: "Alert", tone: "over" },
  Warning: { Icon: TrendingUp, label: "Warning", tone: "warn" },
  Info: { Icon: Info, label: "Note", tone: "info" },
  Good: { Icon: TrendingDown, label: "Good news", tone: "good" },
};

export function InsightsCard({ insights, trend }: { insights: SpendingInsight[]; trend: ReportTrendPoint[] }) {
  const { href } = useMonth();
  if (insights.length === 0) return null;
  return (
    <Section title="Insights">
      <ul className={styles.list}>
        {insights.map((i) => {
          const s = SEVERITY[i.severity];
          const body = (
            <>
              <span className={`${styles.iconCircle} ${styles[s.tone]}`} role="img" aria-label={s.label}>
                <s.Icon size={16} aria-hidden={true} />
              </span>
              <span className={styles.insightText}>
                <strong>{i.title}</strong>
                <span className={styles.muted}>{i.detail}</span>
              </span>
              {i.categoryId !== null && <ChevronRight size={16} aria-hidden={true} className={styles.chev} />}
            </>
          );
          return (
            <li key={`${i.kind}-${i.title}`} className={styles.item}>
              {i.categoryId !== null ? (
                <Link className={`${styles.insight} pm-tap`} to={href(categoryHref(i.categoryId, trend))}>
                  {body}
                </Link>
              ) : (
                <div className={styles.insight}>{body}</div>
              )}
            </li>
          );
        })}
      </ul>
    </Section>
  );
}
