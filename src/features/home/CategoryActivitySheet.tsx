import { Link } from "react-router";
import { isAuthRedirect } from "../../api/client";
import { useCategoryActivity } from "../../api/queries";
import { formatShortDate, monthName } from "../../ui/dates";
import { formatMoney } from "../../ui/format";
import { Sheet } from "../../ui/Sheet";
import styles from "./CategoryActivitySheet.module.css";

interface Props {
  categoryId: number | null;
  categoryName: string;
  year: number;
  month: number;
  ownerId: string | null;
  onClose(): void;
}

export function CategoryActivitySheet({ categoryId, categoryName, year, month, ownerId, onClose }: Props) {
  const q = useCategoryActivity(categoryId, year, month, ownerId);
  const items = q.data?.items ?? [];
  // A 401 is redirecting to login: keep showing "Loading..." rather than an error.
  const redirecting = isAuthRedirect(q.error);
  // Amounts are shown as absolute values (spend), regardless of the server's sign convention.
  const total = items.reduce((s, t) => s + Math.abs(t.amountMinor), 0);
  const m = `${year}-${String(month).padStart(2, "0")}`;
  return (
    <Sheet open={categoryId !== null} onClose={onClose} title={categoryName}>
      {q.isError && !redirecting ? (
        <p role="alert" className={styles.note}>
          Couldn't load this category's activity. Please try again.
        </p>
      ) : q.isPending || redirecting ? (
        <p className={styles.note}>Loading...</p>
      ) : items.length === 0 ? (
        <p className={styles.note}>No activity in {monthName(month)}.</p>
      ) : (
        <>
          <p className={styles.total}>{formatMoney(total)}</p>
          <ul className={styles.list}>
            {items.map((t) => (
              <li key={t.id} className={styles.row}>
                <span className={styles.date}>{formatShortDate(t.date)}</span>
                <span className={styles.desc}>{t.description || t.merchant || t.categoryName}</span>
                <span className={styles.amount}>{formatMoney(Math.abs(t.amountMinor))}</span>
              </li>
            ))}
          </ul>
        </>
      )}
      {categoryId !== null && (
        <Link className={`pm-tap ${styles.link}`} to={`/activity?categoryId=${categoryId}&m=${m}${ownerId ? `&owner=${encodeURIComponent(ownerId)}` : ""}`} onClick={onClose}>
          Open in Activity
        </Link>
      )}
    </Sheet>
  );
}
