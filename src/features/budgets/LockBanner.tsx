import { Lock, LockOpen } from "lucide-react";
import type { NextMonthLock } from "../../api/types";
import { Button } from "../../ui/Button";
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
      <Icon size={18} aria-hidden="true" className={styles.icon} />
      <span className={styles.text}>{lock.locked ? `${month} locked in` : `${month} plan`}</span>
      <Button variant={lock.locked ? "secondary" : "primary"} size="sm" disabled={busy} onClick={() => onToggle(!lock.locked)}>
        {lock.locked ? "Unlock" : "Lock it in"}
      </Button>
    </section>
  );
}
