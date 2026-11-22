import styles from "./KpiTiles.module.css";

export interface Tile {
  label: string;
  value: string;
  meta: string;
  tone: "up" | "down" | null;
}

export function KpiTiles({ label, tiles }: { label: string; tiles: Tile[] }) {
  return (
    <section className={styles.kpis} aria-label={label}>
      {tiles.map((t) => (
        <div key={t.label} className={styles.tile}>
          <span className={styles.tileLabel}>{t.label}</span>
          <span className={styles.tileValue}>{t.value}</span>
          <span className={[styles.tileMeta, t.tone ? styles[t.tone] : ""].filter(Boolean).join(" ")}>{t.meta}</span>
        </div>
      ))}
    </section>
  );
}
