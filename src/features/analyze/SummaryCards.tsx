import { ChevronRight, Info, TrendingDown, TrendingUp, TriangleAlert } from "lucide-react";
import type { ComponentType } from "react";
import { Link } from "react-router";
import type { CategorySpend, InsightSeverity, MonthPace, ReportTrendPoint, SpendingAnalysis, SpendingInsight } from "../../api/types";
import { useMonth } from "../../shell/MonthContext";
import { formatMoney } from "../../ui/format";
import { seriesColorMap } from "../../ui/series";
import { PACE_LABEL, PACE_TONE, categoryHref, kpiTiles, paceRows, paceView } from "./analysis";
import styles from "./SummaryCards.module.css";

export function KpiRow({ data }: { data: SpendingAnalysis }) {
  return (
    <section className={styles.kpis} aria-label="Totals">
      {kpiTiles(data).map((t) => (
        <div key={t.label} className={styles.tile}>
          <span className={styles.tileLabel}>{t.label}</span>
          <span className={styles.tileValue}>{t.value}</span>
          <span className={`${styles.tileMeta} ${t.tone ? styles[t.tone] : ""}`}>{t.meta}</span>
        </div>
      ))}
    </section>
  );
}

export function PaceCard({
  pace,
  trend,
  categories,
}: {
  pace: MonthPace;
  trend: ReportTrendPoint[];
  categories: CategorySpend[];
}) {
  const { href } = useMonth();
  const v = paceView(pace);
  const rows = paceRows(pace, seriesColorMap(categories));
  return (
    <section className={styles.card}>
      <div className={styles.head}>
        <h2>This month</h2>
        <span className={styles.hint}>{v.hint}</span>
      </div>
      {v.empty ? (
        <p className={styles.muted}>No spending yet this month.</p>
      ) : (
        <>
          <div className={styles.big}>
            <span className={styles.bigLabel}>{v.label}</span>
            <span className={styles.bigValue}>{formatMoney(v.bigMinor)}</span>
            <span className={styles.sub}>
              {v.sub}
              {v.notes.map((n) => (
                <span key={n.text}>
                  {" · "}
                  <span className={n.tone === "bad" ? styles.bad : styles.ok}>{n.text}</span>
                </span>
              ))}
            </span>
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
            {v.usualPct !== null && (
              <span
                className={styles.usualTick}
                style={{ left: `${v.usualPct}%` }}
                title={`Usual ${formatMoney(pace.usualMinor ?? 0)}`}
              />
            )}
          </div>
          <ul className={styles.legend}>
            <li>
              <span className={styles.swatchSpent} aria-hidden="true" />
              Spent
            </li>
            <li>
              <span className={styles.swatchProjected} aria-hidden="true" />
              Projected
            </li>
            {v.budgetPct !== null && <li>Budget {formatMoney(pace.budgetedMinor)}</li>}
            {v.usualPct !== null && <li>Usual {formatMoney(pace.usualMinor ?? 0)}</li>}
          </ul>
          {rows.length === 0 ? (
            <p className={styles.muted}>Set budgets to see each category’s pace here.</p>
          ) : (
            <ul className={styles.rows}>
              {rows.map((r) => (
                <li key={r.categoryId}>
                  <Link className={`${styles.row} pm-tap`} to={href(categoryHref(r.categoryId, trend))}>
                    <span className={styles.rowName}>
                      <span className={styles.dot} style={{ background: r.color }} aria-hidden="true" />
                      {r.name}
                    </span>
                    <span className={styles.rowBar} aria-hidden="true">
                      <span className={styles.rowProjected} style={{ width: `${r.projectedPct}%`, background: r.color }} />
                      <span className={styles.rowSpent} style={{ width: `${r.spentPct}%`, background: r.color }} />
                      <span className={styles.rowCap} style={{ left: `${Math.min(r.capPct, 100)}%` }} />
                    </span>
                    <span className={styles.rowAmt}>
                      {r.spentText} <span className={styles.muted}>{r.budgetText}</span>
                    </span>
                    <span className={`${styles.pill} ${styles[PACE_TONE[r.status]]}`}>{PACE_LABEL[r.status]}</span>
                  </Link>
                </li>
              ))}
            </ul>
          )}
        </>
      )}
    </section>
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
  return (
    <section className={styles.card}>
      <div className={styles.head}>
        <h2>Insights</h2>
        <span className={styles.hint}>What stands out in your spending</span>
      </div>
      {insights.length === 0 ? (
        <p className={styles.muted}>Nothing stands out right now — your spending looks steady.</p>
      ) : (
        <ul className={styles.rows}>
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
              <li key={`${i.kind}-${i.title}`}>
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
      )}
    </section>
  );
}
