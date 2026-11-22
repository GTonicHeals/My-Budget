import { useState } from "react";
import type { SplitSegment } from "../features/analyze/analysis";
import { formatMoney } from "./format";
import styles from "./SplitBar.module.css";

interface SplitBarProps {
  segments: SplitSegment[];
  ariaLabel: string;
}

function segText(s: SplitSegment) {
  return `${s.name}: ${formatMoney(s.valueMinor)} (${s.pct}%)`;
}

export function SplitBar({ segments, ariaLabel }: SplitBarProps) {
  const [tip, setTip] = useState<{ text: string; left: number } | null>(null);
  if (segments.length === 0) return null;
  const total = segments.reduce((sum, s) => sum + s.valueMinor, 0);

  return (
    <div className={styles.wrap}>
      <div className={styles.plot}>
        <div role="img" aria-label={ariaLabel} className={styles.bar}>
          {segments.map((s, i) => {
            const before = segments.slice(0, i).reduce((sum, x) => sum + x.valueMinor, 0);
            const center = total > 0 ? ((before + s.valueMinor / 2) / total) * 100 : 0;
            const show = () => setTip({ text: segText(s), left: center });
            return (
              <span
                key={s.key}
                className={styles.seg}
                style={{ flexGrow: s.valueMinor, background: s.color }}
                tabIndex={0}
                aria-label={segText(s)}
                onMouseEnter={show}
                onMouseLeave={() => setTip(null)}
                onFocus={show}
                onBlur={() => setTip(null)}
              />
            );
          })}
        </div>
        {tip && (
          <div role="tooltip" className={styles.tip} style={{ left: `${tip.left}%` }}>
            {tip.text}
          </div>
        )}
      </div>
      <ul aria-label="Legend" className={styles.legend}>
        {segments.map((s) => (
          <li key={s.key} className={styles.legendItem}>
            <span className={styles.swatch} style={{ background: s.color }} aria-hidden="true" />
            <span className={styles.name}>{s.name}</span>
            <strong className={styles.value}>{formatMoney(s.valueMinor)}</strong>
            <span className={styles.pct}>{s.pct}%</span>
          </li>
        ))}
      </ul>
    </div>
  );
}
