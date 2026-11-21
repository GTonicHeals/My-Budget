import type { UpcomingBill } from "../../api/types";
import { formatShortDate } from "../../ui/dates";
import { formatMoney } from "../../ui/format";
import styles from "./UpcomingBills.module.css";

export function UpcomingBills({ bills }: { bills: UpcomingBill[] }) {
  return (
    <section className={styles.card} aria-label="Upcoming bills">
      <h3 className={styles.title}>Upcoming bills</h3>
      {bills.length === 0 ? (
        <p className={styles.empty}>No bills in the next 45 days.</p>
      ) : (
        <ul className={styles.list}>
          {bills.map((b, i) => (
            <li key={`${b.name}-${b.date}-${i}`} className={styles.row}>
              <span className={styles.main}>
                <span className={styles.name}>{b.name}</span>
                <span className={styles.meta}>
                  {formatShortDate(b.date)} · {b.category}
                </span>
              </span>
              <span className={styles.amount}>{formatMoney(b.amountMinor)}</span>
            </li>
          ))}
        </ul>
      )}
    </section>
  );
}
