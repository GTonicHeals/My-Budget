import { ChevronRight } from "lucide-react";
import { useState } from "react";
import { formatMoney } from "./format";
import styles from "./ArchivedDrawer.module.css";

interface Item {
  id: number;
  name: string;
  balanceMinor: number;
}

interface Props {
  title: string;
  items: Item[];
  onRestore(id: number): void;
  onDelete?(id: number): void;
  busyId: number | null;
}

export function ArchivedDrawer({ title, items, onRestore, onDelete, busyId }: Props) {
  const [open, setOpen] = useState(false);
  if (items.length === 0) return null;
  return (
    <div className={styles.drawer}>
      <button type="button" className={`${styles.toggle} pm-tap`} aria-expanded={open} onClick={() => setOpen((o) => !o)}>
        <ChevronRight size={16} aria-hidden="true" className={open ? styles.chevOpen : styles.chev} />
        <span>{title}</span>
        <span className={styles.badge}>{items.length}</span>
      </button>
      {open && (
        <ul className={styles.list}>
          {items.map((it) => (
            <li key={it.id} className={styles.item}>
              <span className={styles.name}>{`${it.name} · ${formatMoney(it.balanceMinor)}`}</span>
              <span className={styles.actions}>
                <button type="button" className={`${styles.btn} pm-tap`} aria-label={`Restore ${it.name}`} disabled={busyId === it.id} onClick={() => onRestore(it.id)}>
                  Restore
                </button>
                {onDelete && (
                  <button type="button" className={`${styles.btn} ${styles.danger} pm-tap`} aria-label={`Delete ${it.name}`} disabled={busyId === it.id} onClick={() => onDelete(it.id)}>
                    Delete
                  </button>
                )}
              </span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
