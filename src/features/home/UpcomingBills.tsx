import { Link } from "react-router";
import type { UpcomingBill } from "../../api/types";
import { formatShortDate } from "../../ui/dates";
import { formatMoney } from "../../ui/format";
import { ListRow } from "../../ui/ListRow";
import { Section } from "../../ui/Section";
import styles from "./UpcomingBills.module.css";

export function UpcomingBills({ bills, addHref }: { bills: UpcomingBill[]; addHref?: string }) {
  return (
    <Section title="Upcoming bills" aria-label="Upcoming bills">
      {bills.length === 0 ? (
        <p className={styles.empty}>
          No upcoming bills
          {addHref && (
            <>
              {" · "}
              <Link className={`${styles.link} pm-tap`} to={addHref}>
                Add a bill
              </Link>
            </>
          )}
        </p>
      ) : (
        <ul className={styles.list}>
          {bills.map((b, i) => (
            <li key={`${b.name}-${b.date}-${i}`}>
              <ListRow
                title={b.name}
                secondary={`${formatShortDate(b.date)} · ${b.category}`}
                trailing={formatMoney(b.amountMinor, { cents: "auto" })}
              />
            </li>
          ))}
        </ul>
      )}
    </Section>
  );
}
