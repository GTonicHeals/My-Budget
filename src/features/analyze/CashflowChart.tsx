import { useState } from "react";
import type { ReportTrendPoint } from "../../api/types";
import { useIsPhone } from "../../shell/useIsPhone";
import { formatMoney, formatMoneyCompact } from "../../ui/format";
import { niceMax } from "../../ui/StackedColumns";
import { minusMoney, netLabel } from "./analysis";
import styles from "./CashflowChart.module.css";

const W = 640;
const H = 260;
const M = { left: 52, right: 8, top: 30, bottom: 26 };
const RADIUS = 4;
const EMPTY_COPY = "Not enough history yet — log a few months of income and spending, and your trend grows here.";

function barPath(x: number, y: number, w: number, h: number) {
  if (h <= 0) return `M${x},${y}H${x + w}V${y}H${x}Z`;
  const r = Math.min(RADIUS, h, w / 2);
  return `M${x},${y + h}V${y + r}Q${x},${y} ${x + r},${y}H${x + w - r}Q${x + w},${y} ${x + w},${y + r}V${y + h}Z`;
}

interface Tip {
  text: string;
  left: number;
  top: number;
}

export function CashflowChart({ trend }: { trend: ReportTrendPoint[] }) {
  const [tip, setTip] = useState<Tip | null>(null);
  const phone = useIsPhone();
  const peak = Math.max(0, ...trend.flatMap((p) => [p.incomeMinor, p.expenseMinor]));
  if (peak <= 0) return <p className={styles.empty}>{EMPTY_COPY}</p>;

  const max = niceMax(peak);
  const plotW = W - M.left - M.right;
  const plotH = H - M.top - M.bottom;
  const slot = plotW / trend.length;
  const barW = Math.min(slot * 0.28, 26);
  const gap = Math.min(slot * 0.1, 9);
  const yOf = (v: number) => M.top + plotH - (Math.max(v, 0) / max) * plotH;
  const showNet = !(phone && trend.length > 6);
  const ariaLabel = "Income versus spending by month";

  return (
    <div className={styles.wrap}>
      <ul className={styles.legend}>
        <li className={styles.legendItem}>
          <span className={styles.swatch} style={{ background: "var(--pos)" }} aria-hidden="true" />
          Income
        </li>
        <li className={styles.legendItem}>
          <span className={styles.swatch} style={{ background: "var(--ink-2)" }} aria-hidden="true" />
          Spending
        </li>
      </ul>
      <div className={styles.plot}>
        <svg viewBox={`0 0 ${W} ${H}`} role="img" aria-label={ariaLabel} className={styles.svg}>
          {[0, max / 2, max].map((v) => (
            <g key={v}>
              <line x1={M.left} x2={W - M.right} y1={yOf(v)} y2={yOf(v)} className={styles.grid} />
              <text x={M.left - 8} y={yOf(v) + 4} textAnchor="end" className={styles.axis}>
                {formatMoneyCompact(v)}
              </text>
            </g>
          ))}
          {trend.map((p, i) => {
            const pairW = barW * 2 + gap;
            const x0 = M.left + slot * i + (slot - pairW) / 2;
            const bars = [
              { kind: "income", name: "income", v: p.incomeMinor, x: x0, fill: "var(--pos)" },
              { kind: "spending", name: "spending", v: p.expenseMinor, x: x0 + barW + gap, fill: "var(--ink-2)" },
            ];
            const top = yOf(Math.max(p.incomeMinor, p.expenseMinor));
            return (
              <g key={`${p.year}-${p.month}`}>
                {bars.map((b) => {
                  const y = yOf(b.v);
                  const text = `${p.label} · ${b.name} ${formatMoney(b.v)}`;
                  const show = () => setTip({ text, left: ((b.x + barW / 2) / W) * 100, top: (y / H) * 100 });
                  return (
                    <path
                      key={b.kind}
                      d={barPath(b.x, y, barW, yOf(0) - y)}
                      fill={b.fill}
                      className={styles.bar}
                      data-bar={b.kind}
                      tabIndex={0}
                      aria-label={text}
                      onMouseEnter={show}
                      onMouseLeave={() => setTip(null)}
                      onFocus={show}
                      onBlur={() => setTip(null)}
                    />
                  );
                })}
                {showNet && (
                  <text x={x0 + pairW / 2} y={top - 6} textAnchor="middle" className={styles.net}>
                    {netLabel(p.incomeMinor, p.expenseMinor)}
                  </text>
                )}
                <text x={x0 + pairW / 2} y={H - 8} textAnchor="middle" className={styles.axis}>
                  {p.label}
                </text>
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
              <th scope="col">Month</th>
              <th scope="col">Income</th>
              <th scope="col">Spending</th>
              <th scope="col">Net</th>
            </tr>
          </thead>
          <tbody>
            {trend.map((p) => (
              <tr key={`${p.year}-${p.month}`}>
                <th scope="row">{p.label}</th>
                <td>{formatMoney(p.incomeMinor)}</td>
                <td>{formatMoney(p.expenseMinor)}</td>
                <td>{minusMoney(p.incomeMinor - p.expenseMinor)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
