import { useState } from "react";
import type { StackSeries } from "../features/home/stack";
import { formatMoney, formatMoneyShort } from "./format";
import styles from "./StackedColumns.module.css";

interface StackedColumnsProps {
  labels: string[];
  series: StackSeries[];
  ariaLabel: string;
}

const W = 640;
const H = 260;
const M = { left: 52, right: 8, top: 22, bottom: 26 };
const RADIUS = 4;

function colorVar(index: number, key: string) {
  return key === "other" ? "var(--series-other)" : `var(--series-${(index % 5) + 1})`;
}

/** Rounds the axis maximum up so 4 gridlines land on tidy whole-dollar values. */
function niceMax(maxMinor: number) {
  const dollars = Math.max(maxMinor / 100, 4);
  const raw = dollars / 4;
  const pow = Math.pow(10, Math.floor(Math.log10(raw)));
  const step = [1, 2, 2.5, 5, 10].map((m) => m * pow).find((s) => s >= raw) ?? raw;
  return step * 4 * 100;
}

function segmentPath(x: number, y: number, w: number, h: number, roundTop: boolean) {
  const r = roundTop ? Math.min(RADIUS, h / 2, w / 2) : 0;
  if (!r) return `M${x},${y}H${x + w}V${y + h}H${x}Z`;
  return `M${x},${y + h}V${y + r}Q${x},${y} ${x + r},${y}H${x + w - r}Q${x + w},${y} ${x + w},${y + r}V${y + h}Z`;
}

interface Tip {
  text: string;
  left: number;
  top: number;
}

export function StackedColumns({ labels, series, ariaLabel }: StackedColumnsProps) {
  const [tip, setTip] = useState<Tip | null>(null);
  const totals = labels.map((_, i) => series.reduce((s, x) => s + (x.values[i] ?? 0), 0));
  const max = niceMax(Math.max(0, ...totals));
  const plotW = W - M.left - M.right;
  const plotH = H - M.top - M.bottom;
  const band = plotW / Math.max(labels.length, 1);
  const colW = Math.min(band * 0.6, 56);
  const yOf = (v: number) => M.top + plotH - (v / max) * plotH;

  return (
    <div className={styles.wrap}>
      <ul className={styles.legend}>
        {series.map((s, si) => (
          <li key={s.key} className={styles.legendItem}>
            <span className={styles.swatch} style={{ background: colorVar(si, s.key) }} aria-hidden="true" />
            {s.name}
          </li>
        ))}
      </ul>
      <div className={styles.plot}>
        <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={ariaLabel} className={styles.svg}>
          {[1, 2, 3, 4].map((k) => {
            const v = (max * k) / 4;
            const y = yOf(v);
            return (
              <g key={k}>
                <line x1={M.left} x2={W - M.right} y1={y} y2={y} className={styles.grid} />
                <text x={M.left - 8} y={y + 4} textAnchor="end" className={styles.axis}>
                  {formatMoneyShort(v)}
                </text>
              </g>
            );
          })}
          <line x1={M.left} x2={W - M.right} y1={yOf(0)} y2={yOf(0)} className={styles.grid} />
          {labels.map((label, i) => {
            const x = M.left + band * i + (band - colW) / 2;
            let acc = 0;
            const topIdx = series.reduce((t, s, si) => ((s.values[i] ?? 0) > 0 ? si : t), -1);
            return (
              <g key={`${label}-${i}`}>
                {series.map((s, si) => {
                  const v = s.values[i] ?? 0;
                  if (v <= 0) return null;
                  const y = yOf(acc + v);
                  const h = yOf(acc) - y;
                  acc += v;
                  const text = `${label} · ${s.name}: ${formatMoney(v)} (total ${formatMoney(totals[i])})`;
                  const show = () => setTip({ text, left: ((x + colW / 2) / W) * 100, top: (y / H) * 100 });
                  return (
                    <path
                      key={s.key}
                      d={segmentPath(x, y, colW, h, si === topIdx)}
                      fill={colorVar(si, s.key)}
                      className={styles.seg}
                      data-segment=""
                      tabIndex={0}
                      aria-label={text}
                      onMouseEnter={show}
                      onMouseLeave={() => setTip(null)}
                      onFocus={show}
                      onBlur={() => setTip(null)}
                    />
                  );
                })}
                <text x={x + colW / 2} y={H - 8} textAnchor="middle" className={styles.axis}>
                  {label}
                </text>
                {i === labels.length - 1 && totals[i] > 0 && (
                  <text x={x + colW / 2} y={yOf(totals[i]) - 6} textAnchor="middle" className={styles.total}>
                    {formatMoneyShort(totals[i])}
                  </text>
                )}
              </g>
            );
          })}
        </svg>
        {tip && (
          <div role="tooltip" className={styles.tip} style={{ left: `${tip.left}%`, top: `${tip.top}%` }}>
            {tip.text}
          </div>
        )}
      </div>
      <div className={styles.srOnly}>
        <table>
          <caption>{ariaLabel}</caption>
          <thead>
            <tr>
              <th scope="col">Category</th>
              {labels.map((l, i) => (
                <th key={`${l}-${i}`} scope="col">
                  {l}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {series.map((s) => (
              <tr key={s.key}>
                <th scope="row">{s.name}</th>
                {labels.map((l, i) => (
                  <td key={`${l}-${i}`}>{formatMoney(s.values[i] ?? 0)}</td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
