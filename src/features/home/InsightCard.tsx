import { Check, Clock, TriangleAlert } from "lucide-react";
import type { Insight } from "./insight";
import styles from "./InsightCard.module.css";

interface InsightCardProps {
  insight: Insight;
  readOnly: boolean;
  /** A cap save is in flight: the raise button is disabled. */
  raising?: boolean;
  onRaise(categoryId: number, amountDollars: number): void;
  onView(categoryId: number): void;
  onSetUp(): void;
}

export function InsightCard({ insight, readOnly, raising = false, onRaise, onView, onSetUp }: InsightCardProps) {
  const calm = insight.kind === "start" || insight.kind === "ok";
  const Icon = insight.kind === "pace" ? Clock : calm ? Check : TriangleAlert;
  const { raise, viewCategoryId } = insight;
  return (
    <section className={`${styles.card} ${calm ? styles.ok : ""}`} aria-label="Insight">
      <h3 className={styles.head}>
        <Icon size={18} aria-hidden="true" />
        {insight.title}
      </h3>
      <p className={styles.body}>
        {insight.body.map((p, i) => (typeof p === "string" ? p : <strong key={i}>{p.bold}</strong>))}
      </p>
      {!readOnly && (raise || viewCategoryId !== undefined || insight.kind === "start") && (
        <div className={styles.actions}>
          {raise && (
            <button
              type="button"
              className={styles.primary}
              disabled={raising}
              onClick={() => onRaise(raise.categoryId, raise.amountDollars)}
            >
              {raise.label}
            </button>
          )}
          {viewCategoryId !== undefined && (
            <button type="button" className={styles.ghost} onClick={() => onView(viewCategoryId)}>
              View transactions
            </button>
          )}
          {insight.kind === "start" && (
            <button type="button" className={styles.primary} onClick={onSetUp}>
              Set up budgets
            </button>
          )}
        </div>
      )}
    </section>
  );
}
