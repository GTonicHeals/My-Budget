import { Coffee, Repeat } from "lucide-react";
import type { MerchantSpend, ReportHabit, ReportSubscription } from "../../api/types";
import { formatMoney, formatMoneyCompact } from "../../ui/format";
import { weekdayModel } from "./analysis";
import styles from "./ListCards.module.css";

const EMPTY_SPEND = "No spending in this window yet.";
const EMPTY_MERCHANTS = "Add a merchant or note to your transactions to see who you pay most.";
const MAX_SUBSCRIPTIONS = 6;

function Head({ title, hint, count }: { title: string; hint: string; count?: number }) {
  return (
    <header className={styles.head}>
      <div className={styles.titleRow}>
        <h2>{title}</h2>
        {count !== undefined && <span className={styles.count}>{count}</span>}
      </div>
      <p className={styles.hint}>{hint}</p>
    </header>
  );
}

export function MerchantsCard({ merchants }: { merchants: MerchantSpend[] }) {
  return (
    <section className={styles.card}>
      <Head title="Top merchants" hint="Who gets the most" />
      {merchants.length === 0 ? (
        <p className={styles.muted}>{EMPTY_MERCHANTS}</p>
      ) : (
        <ol className={styles.rows}>
          {merchants.map((m, i) => (
            <li key={m.name} className={styles.merchant}>
              <span className={styles.rank}>{i + 1}</span>
              <span className={styles.name}>{m.name}</span>
              <span className={styles.sub}>
                {m.topCategory} · {m.count}× · avg {formatMoney(m.avgMinor)}
              </span>
              <span className={styles.total}>{formatMoney(m.totalMinor)}</span>
            </li>
          ))}
        </ol>
      )}
    </section>
  );
}

export function WeekdayCard({ avg }: { avg: number[] }) {
  const model = weekdayModel(avg);
  return (
    <section className={styles.card}>
      <Head title="By weekday" hint="Average spend per day" />
      {model.empty ? (
        <p className={styles.muted}>{EMPTY_SPEND}</p>
      ) : (
        <>
          <ol className={styles.weekdays} aria-label="Average spend by weekday">
            {model.bars.map((b) => (
              <li key={b.full} className={styles.day}>
                <span className={styles.srOnly}>
                  {`${b.full} ${formatMoney(b.valueMinor)}${b.top ? " (highest)" : ""}`}
                </span>
                <span className={styles.dayValue} aria-hidden="true">
                  {formatMoneyCompact(b.valueMinor)}
                </span>
                <span className={styles.barTrack} aria-hidden="true">
                  <span
                    className={`${styles.bar} ${b.top ? styles.barTop : ""}`}
                    style={{ height: `${b.heightPct}%` }}
                  />
                </span>
                <span className={styles.dayLabel} aria-hidden="true">
                  {b.short}
                </span>
              </li>
            ))}
          </ol>
          <p className={styles.note}>
            You spend the most on <strong>{model.topFull}</strong> — about {formatMoney(model.topMinor)} a day.
          </p>
        </>
      )}
    </section>
  );
}

export function SubscriptionsCard({
  subscriptions,
  monthlyMinor,
}: {
  subscriptions: ReportSubscription[];
  monthlyMinor: number;
}) {
  return (
    <section className={styles.card}>
      <Head
        title="Subscriptions"
        count={subscriptions.length}
        hint={`Recurring bills · ${formatMoney(monthlyMinor)}/mo`}
      />
      {subscriptions.length === 0 ? (
        <p className={styles.muted}>No active recurring expenses.</p>
      ) : (
        <ul className={styles.rows}>
          {subscriptions.slice(0, MAX_SUBSCRIPTIONS).map((s, i) => (
            <li key={`${s.name}-${i}`} className={styles.item}>
              <span className={styles.badge} aria-hidden="true">
                <Repeat size={16} />
              </span>
              <span className={styles.name}>{s.name}</span>
              <span className={styles.sub}>{s.frequencyLabel}</span>
              <span className={styles.total}>
                {formatMoney(s.monthlyCostMinor)}
                <span className={styles.per}>/mo</span>
              </span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}

export function HabitsCard({ habits, monthlyMinor }: { habits: ReportHabit[]; monthlyMinor: number }) {
  return (
    <section className={styles.card}>
      <Head
        title="Habits"
        count={habits.length}
        hint={`Repeat buys · last 90 days · ${formatMoney(monthlyMinor)}/mo`}
      />
      {habits.length === 0 ? (
        <p className={styles.muted}>No repeat-purchase habits detected.</p>
      ) : (
        <ul className={styles.rows}>
          {habits.map((h, i) => (
            <li key={`${h.description}-${i}`} className={styles.item}>
              <span className={styles.badge} aria-hidden="true">
                <Coffee size={16} />
              </span>
              <span className={styles.name}>{h.description}</span>
              <span className={styles.sub}>
                {h.occurrences}× · {formatMoney(h.annualCostMinor)}/yr
              </span>
              <span className={styles.total}>
                {formatMoney(h.monthlyCostMinor)}
                <span className={styles.per}>/mo</span>
              </span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
