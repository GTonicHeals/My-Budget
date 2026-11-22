import { Lock, LockOpen } from "lucide-react";
import type { NextMonthLock } from "../../api/types";
import { monthName } from "../../ui/dates";
import styles from "./LockBanner.module.css";

interface Props {
  lock: NextMonthLock;
  busy: boolean;
  onToggle: (lock: boolean) => void;
}

export function LockBanner({ lock, busy, onToggle }: Props) {
  const month = monthName(lock.month);
  const Icon = lock.locked ? Lock : LockOpen;
  return (
    <section className={styles.banner} aria-label="Next month plan">
      <Icon size={20} aria-hidden="true" className={styles.icon} />
      <div className={styles.text}>
        <strong>{lock.locked ? `${month} is locked in` : `Lock in your ${month} plan`}</strong>
        <span>{lock.locked ? "You can still tweak your plan." : "Mark next month as planned. You can still change budgets after."}</span>
      </div>
      <button
        type="button"
        className={`pm-tap ${lock.locked ? styles.ghost : styles.primary}`}
        disabled={busy}
        onClick={() => onToggle(!lock.locked)}
      >
        {lock.locked ? "Unlock" : "Lock it in"}
      </button>
    </section>
  );
}
