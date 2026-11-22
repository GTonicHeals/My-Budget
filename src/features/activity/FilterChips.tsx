import { X } from "lucide-react";
import type { FilterChip } from "./filters";
import styles from "./Toolbar.module.css";

interface Props {
  chips: FilterChip[];
  onClear: (key: FilterChip["key"]) => void;
  onClearAll: () => void;
}

export function FilterChips({ chips, onClear, onClearAll }: Props) {
  if (chips.length === 0) return null;
  return (
    <div className={styles.chips}>
      {chips.map((c) => (
        <button key={c.key} type="button" className={styles.chip} aria-label={`Remove filter ${c.label}`} onClick={() => onClear(c.key)}>
          {c.label}
          <X size={14} aria-hidden="true" />
        </button>
      ))}
      {chips.length > 1 && (
        <button type="button" className={styles.clearAll} onClick={onClearAll}>
          Clear all
        </button>
      )}
    </div>
  );
}
