import { Pencil } from "lucide-react";
import styles from "./HistoryList.module.css";

export interface HistoryRow {
  id: number;
  dateText: string;
  label: string;
  note: string | null;
  amountText: string;
  tone: "pos" | "neg";
  editable: boolean;
}

interface Props {
  state: "loading" | "error" | "ready";
  rows: HistoryRow[];
  emptyText: string;
  onEdit(id: number): void;
}

export function HistoryList({ state, rows, emptyText, onEdit }: Props) {
  if (state === "loading") return <p className={styles.muted}>Loading…</p>;
  if (state === "error") return <p className={styles.muted}>Couldn't load this history.</p>;
  if (rows.length === 0) return <p className={styles.muted}>{emptyText}</p>;
  return (
    <ul className={styles.list}>
      {rows.map((r) => (
        <li key={r.id} className={styles.row}>
          <span className={styles.date}>{r.dateText}</span>
          <span className={styles.main}>
            <span className={styles.label}>{r.label}</span>
            {r.note && <span className={styles.note} title={r.note}>{r.note}</span>}
          </span>
          <span className={`${styles.amount} ${styles[r.tone]}`}>{r.amountText}</span>
          {r.editable && (
            <button type="button" className={`${styles.edit} pm-tap`} aria-label="Edit entry" onClick={() => onEdit(r.id)}>
              <Pencil size={16} aria-hidden="true" />
            </button>
          )}
        </li>
      ))}
    </ul>
  );
}
