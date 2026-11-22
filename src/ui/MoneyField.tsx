import type { ReactNode } from "react";
import field from "./Field.module.css";
import styles from "./MoneyField.module.css";

interface Props {
  id: string;
  label: string;
  value: string;
  onChange(v: string): void;
  optional?: boolean;
  hint?: ReactNode;
  allowNegative?: boolean;
  placeholder?: string;
  autoFocus?: boolean;
}

export function MoneyField({ id, label, value, onChange, optional, hint, allowNegative, placeholder, autoFocus }: Props) {
  return (
    <div className={field.field}>
      <label className={field.label} htmlFor={id}>
        {label}
        {optional && <span className={styles.optional}> (optional)</span>}
      </label>
      <div className={styles.wrap}>
        <span className={styles.prefix} aria-hidden="true">$</span>
        <input
          id={id}
          className={`${field.control} ${styles.input}`}
          type="number"
          inputMode={allowNegative ? "text" : "decimal"}
          step="0.01"
          min={allowNegative ? undefined : "0"}
          value={value}
          placeholder={placeholder}
          autoFocus={autoFocus}
          onChange={(e) => onChange(e.target.value)}
        />
      </div>
      {hint && <p className={field.hint}>{hint}</p>}
    </div>
  );
}
