import { Clock, TriangleAlert } from "lucide-react";
import { Button } from "../../ui/Button";
import type { Insight } from "./insight";
import styles from "./InsightCard.module.css";

interface InsightCardProps {
  insight: Insight;
  readOnly: boolean;
  /** A cap save is in flight: the raise button is disabled. */
  raising?: boolean;
  onRaise(categoryId: number, amountDollars: number): void;
  onView(categoryId: number): void;
}

export function InsightCard({ insight, readOnly, raising = false, onRaise, onView }: InsightCardProps) {
  const Icon = insight.kind === "pace" ? Clock : TriangleAlert;
  const { raise, viewCategoryId } = insight;
  return (
    <section className={styles.card} aria-label="Insight">
      <h3 className={styles.head}>
        <Icon size={18} aria-hidden="true" />
        {insight.title}
      </h3>
      <p className={styles.body}>
        {insight.body.map((p, i) => (typeof p === "string" ? p : <strong key={i}>{p.bold}</strong>))}
      </p>
      {!readOnly && (raise || viewCategoryId !== undefined) && (
        <div className={styles.actions}>
          {raise && (
            <Button size="sm" disabled={raising} onClick={() => onRaise(raise.categoryId, raise.amountDollars)}>
              {raise.label}
            </Button>
          )}
          {viewCategoryId !== undefined && (
            <Button size="sm" variant="ghost" onClick={() => onView(viewCategoryId)}>
              View transactions
            </Button>
          )}
        </div>
      )}
    </section>
  );
}
