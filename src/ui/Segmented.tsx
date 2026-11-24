import styles from "./Segmented.module.css";

interface Option<T extends string | number> {
  value: T;
  label: string;
  /** Full accessible name when the visible label is short. */
  ariaLabel?: string;
}

export function Segmented<T extends string | number>({
  label,
  options,
  value,
  onChange,
  fullWidth,
}: {
  label: string;
  options: readonly Option<T>[];
  value: T;
  onChange: (v: T) => void;
  /** Stretch to the container with equal-width segments. */
  fullWidth?: boolean;
}) {
  return (
    <div role="group" aria-label={label} className={fullWidth ? `${styles.group} ${styles.full}` : styles.group}>
      {options.map((o) => (
        <button
          key={o.value}
          type="button"
          className={`${styles.btn} pm-tap`}
          aria-label={o.ariaLabel}
          aria-pressed={value === o.value}
          onClick={() => onChange(o.value)}
        >
          {o.label}
        </button>
      ))}
    </div>
  );
}
