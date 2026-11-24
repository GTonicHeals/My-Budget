import { Coffee, Repeat } from "lucide-react";
import type { MerchantSpend, ReportHabit, ReportSubscription } from "../../api/types";
import { EmptyState } from "../../ui/EmptyState";
import { formatMoney, formatMoneyCompact } from "../../ui/format";
import { ListRow } from "../../ui/ListRow";
import { Section } from "../../ui/Section";
import { weekdayModel } from "./analysis";
import styles from "./ListCards.module.css";

const MAX_SUBSCRIPTIONS = 6;

export function MerchantsCard({ merchants }: { merchants: MerchantSpend[] }) {
  return (
    <Section title="Top merchants">
      {merchants.length === 0 ? (
        <EmptyState title="No merchants yet" />
      ) : (
        <ol className={styles.rows}>
          {merchants.map((m, i) => (
            <li key={m.name}>
              <ListRow
                leading={<span className={`${styles.rank} num`}>{i + 1}</span>}
                title={m.name}
                secondary={`${m.topCategory} · ${m.count}× · avg ${formatMoney(m.avgMinor)}`}
                trailing={formatMoney(m.totalMinor)}
              />
            </li>
          ))}
        </ol>
      )}
    </Section>
  );
}

export function WeekdayCard({ avg }: { avg: number[] }) {
  const model = weekdayModel(avg);
  return (
    <Section title="By weekday">
      {model.empty ? (
        <EmptyState title="No spending yet" />
      ) : (
        <ol className={styles.weekdays} aria-label="Average spend by weekday">
          {model.bars.map((b) => (
            <li key={b.full} className={styles.day}>
              <span className={styles.srOnly}>
                {`${b.full} ${formatMoney(b.valueMinor)}${b.top ? " (highest)" : ""}`}
              </span>
              <span className={`${styles.dayValue} ${b.top ? styles.dayValueTop : ""} num`} aria-hidden="true">
                {formatMoneyCompact(b.valueMinor)}
              </span>
              <span className={styles.barTrack} aria-hidden="true">
                <span className={`${styles.bar} ${b.top ? styles.barTop : ""}`} style={{ height: `${b.heightPct}%` }} />
              </span>
              <span className={styles.dayLabel} aria-hidden="true">
                {b.short}
              </span>
            </li>
          ))}
        </ol>
      )}
    </Section>
  );
}

export function SubscriptionsCard({
  subscriptions,
  monthlyMinor,
}: {
  subscriptions: ReportSubscription[];
  monthlyMinor: number;
}) {
  if (subscriptions.length === 0) return null;
  return (
    <Section
      title="Subscriptions"
      count={subscriptions.length}
      action={<span className={`${styles.total} num`}>{formatMoney(monthlyMinor)}/mo</span>}
    >
      <ul className={styles.rows}>
        {subscriptions.slice(0, MAX_SUBSCRIPTIONS).map((s, i) => (
          <li key={`${s.name}-${i}`}>
            <ListRow
              leading={<Repeat size={16} aria-hidden={true} className={styles.icon} />}
              title={s.name}
              secondary={s.frequencyLabel}
              trailing={
                <>
                  {formatMoney(s.monthlyCostMinor)}
                  <span className={styles.per}>/mo</span>
                </>
              }
            />
          </li>
        ))}
      </ul>
    </Section>
  );
}

export function HabitsCard({ habits, monthlyMinor }: { habits: ReportHabit[]; monthlyMinor: number }) {
  if (habits.length === 0) return null;
  return (
    <Section
      title="Habits"
      count={habits.length}
      action={<span className={`${styles.total} num`}>{formatMoney(monthlyMinor)}/mo</span>}
    >
      <ul className={styles.rows}>
        {habits.map((h, i) => (
          <li key={`${h.description}-${i}`}>
            <ListRow
              leading={<Coffee size={16} aria-hidden={true} className={styles.icon} />}
              title={h.description}
              secondary={`${h.occurrences}× · ${formatMoney(h.annualCostMinor)}/yr`}
              trailing={
                <>
                  {formatMoney(h.monthlyCostMinor)}
                  <span className={styles.per}>/mo</span>
                </>
              }
            />
          </li>
        ))}
      </ul>
    </Section>
  );
}
