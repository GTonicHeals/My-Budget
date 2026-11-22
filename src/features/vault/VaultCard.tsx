import { Copy, Eye, EyeOff, Lock, Pencil, Trash2 } from "lucide-react";
import type { VaultEntry } from "../../api/types";
import { FIELD_LABEL, NOTES_MASK, maskValue, updatedText, visibleFields, type VaultField } from "./vault";
import styles from "./VaultCard.module.css";

export type VaultAction = "edit" | "delete";

interface Props {
  entry: VaultEntry;
  revealed: boolean;
  onToggleReveal(id: number): void;
  onCopy(e: VaultEntry, f: VaultField): void;
  onAction(a: VaultAction, e: VaultEntry): void;
}

const LOCKED_NOTE =
  "Can’t be decrypted — its encryption key is no longer available. Re-enter the details to restore it, or delete this entry.";

function fieldText(e: VaultEntry, f: VaultField, revealed: boolean): string {
  const value = e[f] ?? "";
  if (revealed) return value;
  return f === "notes" ? NOTES_MASK : maskValue(value);
}

export function VaultCard({ entry, revealed, onToggleReveal, onCopy, onAction }: Props) {
  const locked = entry.locked;
  return (
    <article className={styles.card} aria-label={entry.label}>
      <header className={styles.head}>
        <div className={styles.titles}>
          <strong className={styles.label}>{entry.label}</strong>
          <span className={styles.provider}>{entry.provider}</span>
        </div>
        {locked ? (
          <span className={styles.badge} role="img" aria-label="Can’t be decrypted">
            <Lock size={16} aria-hidden="true" />
          </span>
        ) : (
          <button
            type="button"
            className={`${styles.icon} pm-tap`}
            aria-label={revealed ? "Hide secrets" : "Reveal secrets"}
            aria-pressed={revealed}
            onClick={() => onToggleReveal(entry.id)}
          >
            {revealed ? <EyeOff size={16} aria-hidden="true" /> : <Eye size={16} aria-hidden="true" />}
          </button>
        )}
      </header>
      {locked ? (
        <p className={styles.note}>{LOCKED_NOTE}</p>
      ) : (
        <dl className={styles.fields}>
          {visibleFields(entry).map((f) => (
            <div key={f} className={styles.row}>
              <dt className={styles.term}>{FIELD_LABEL[f]}</dt>
              <dd className={`${styles.value} ${f === "notes" && revealed ? styles.notes : ""}`}>
                {fieldText(entry, f, revealed)}
              </dd>
              <button
                type="button"
                className={`${styles.icon} pm-tap`}
                aria-label={`Copy ${FIELD_LABEL[f]}`}
                onClick={() => onCopy(entry, f)}
              >
                <Copy size={16} aria-hidden="true" />
              </button>
            </div>
          ))}
        </dl>
      )}
      <footer className={styles.foot}>
        <span className={styles.updated}>{updatedText(entry.updatedAt)}</span>
        <span className={styles.icons}>
          <button
            type="button"
            className={`${styles.icon} pm-tap`}
            aria-label={`${locked ? "Re-enter" : "Edit"} ${entry.label}`}
            onClick={() => onAction("edit", entry)}
          >
            <Pencil size={16} aria-hidden="true" />
          </button>
          <button
            type="button"
            className={`${styles.icon} ${styles.over} pm-tap`}
            aria-label={`Delete ${entry.label}`}
            onClick={() => onAction("delete", entry)}
          >
            <Trash2 size={16} aria-hidden="true" />
          </button>
        </span>
      </footer>
    </article>
  );
}
