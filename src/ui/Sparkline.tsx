import { formatMoney } from "./format";
import styles from "./Sparkline.module.css";

interface SparklineProps {
  values: number[];
  labels: string[];
  color: string;
}

const W = 72;
const H = 24;
const BAR_MAX = 22;

/** Tiny decorative month-by-month bars; the last (partial, current) month is drawn lighter. */
export function Sparkline({ values, labels, color }: SparklineProps) {
  const max = Math.max(...values, 1);
  const barW = Math.max(W / Math.max(values.length, 1) - 2, 1);
  const step = W / Math.max(values.length, 1);
  return (
    <svg viewBox={`0 0 ${W} ${H}`} preserveAspectRatio="none" aria-hidden="true" className={styles.svg}>
      {values.map((v, i) => {
        const h = Math.max((v / max) * BAR_MAX, v ? 3 : 1);
        return (
          <rect
            key={i}
            x={i * step}
            y={H - h}
            width={barW}
            height={h}
            rx={1}
            fill={color}
            opacity={i === values.length - 1 ? 0.55 : 1}
          >
            <title>{`${labels[i] ?? ""} ${formatMoney(v)}`}</title>
          </rect>
        );
      })}
    </svg>
  );
}
