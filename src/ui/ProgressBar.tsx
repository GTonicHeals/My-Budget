import styles from "./ProgressBar.module.css";

const clamp = (n: number) => Math.min(100, Math.max(0, Number.isFinite(n) ? n : 0));

export function ProgressBar({
  pct,
  tone = "ink",
  marker,
  color,
  size = "sm",
  label,
}: {
  pct: number;
  tone?: "ink" | "warn" | "over";
  marker?: number;
  /** Fill colour override for category-identity share bars only; status bars use `tone`. */
  color?: string;
  /** `lg` is the thicker hero bar; rows use the default `sm`. */
  size?: "sm" | "lg";
  label: string;
}) {
  const v = clamp(pct);
  return (
    <div
      className={`${styles.track} ${size === "lg" ? styles.lg : ""}`}
      role="progressbar"
      aria-label={label}
      aria-valuemin={0}
      aria-valuemax={100}
      aria-valuenow={Math.round(v)}
    >
      <div className={`${styles.fill} ${color ? "" : styles[tone]}`} style={{ width: `${v}%`, ...(color ? { background: color } : {}) }} />
      {marker !== undefined ? <div className={styles.marker} style={{ left: `${clamp(marker)}%` }} /> : null}
    </div>
  );
}
