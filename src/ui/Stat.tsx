import styles from "./Stat.module.css";

export interface StatItem {
  label: string;
  value: string;
  tone?: "warn" | "over" | "pos";
}

export function StatRow({ label, stats }: { label: string; stats: StatItem[] }) {
  return (
    <section className={styles.row} aria-label={label}>
      {stats.map((s) => (
        <div key={s.label} className={styles.stat}>
          <span className={styles.label}>{s.label}</span>
          <span className={[styles.value, "num", s.tone ? styles[s.tone] : ""].filter(Boolean).join(" ")}>{s.value}</span>
        </div>
      ))}
    </section>
  );
}
