import styles from "./ProgressBar.module.css";

const clamp = (n: number) => Math.min(100, Math.max(0, Number.isFinite(n) ? n : 0));

export function ProgressBar({
  pct,
  tone = "ink",
  marker,
  label,
}: {
  pct: number;
  tone?: "ink" | "warn" | "over";
  marker?: number;
  label: string;
}) {
  const v = clamp(pct);
  return (
    <div className={styles.track} role="progressbar" aria-label={label} aria-valuemin={0} aria-valuemax={100} aria-valuenow={Math.round(v)}>
      <div className={`${styles.fill} ${styles[tone]}`} style={{ width: `${v}%` }} />
      {marker !== undefined ? <div className={styles.marker} style={{ left: `${clamp(marker)}%` }} /> : null}
    </div>
  );
}
