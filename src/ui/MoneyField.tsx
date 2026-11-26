import type { KeyboardEvent, ReactNode } from "react";
import field from "./Field.module.css";
import { normalizeDecimal } from "./format";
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
  disabled?: boolean;
  /** Overrides the visible label as the input's accessible name (should contain the label text). */
  "aria-label"?: string;
  onBlur?(): void;
  onKeyDown?(e: KeyboardEvent<HTMLInputElement>): void;
}

export function MoneyField({
  id,
  label,
  value,
  onChange,
  optional,
  hint,
  allowNegative,
  placeholder,
  autoFocus,
  disabled,
  "aria-label": ariaLabel,
  onBlur,
  onKeyDown,
}: Props) {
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
          type="text"
          inputMode={allowNegative ? "text" : "decimal"}
          autoComplete="off"
          value={value}
          placeholder={placeholder}
          autoFocus={autoFocus}
          disabled={disabled}
          aria-label={ariaLabel}
          onChange={(e) => onChange(normalizeDecimal(e.target.value))}
          onBlur={onBlur}
          onKeyDown={onKeyDown}
        />
      </div>
      {hint && <p className={field.hint}>{hint}</p>}
    </div>
  );
}
