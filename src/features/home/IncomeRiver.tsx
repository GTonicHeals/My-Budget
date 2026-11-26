import { useId, useState } from "react";
import type { BudgetMonth } from "../../api/types";
import { formatMoney } from "../../ui/format";
import { RIVER, layoutRiver, ribbonPath, riverModel, type RiverStream, type StreamKey } from "./river";
import styles from "./IncomeRiver.module.css";

const money = (minor: number) => formatMoney(minor, { cents: "auto" });
const pctText = (s: RiverStream) => (s.pct === null ? null : s.pct === 0 && s.amountMinor > 0 ? "<1%" : `${s.pct}%`);

export function IncomeRiver({ month }: { month: BudgetMonth }) {
  const uid = useId();
  const [picked, setSelected] = useState<StreamKey | null>(null);
  const model = riverModel(month);
  if (!model) return null;
  const selected = picked && model.streams.some((s) => s.key === picked) ? picked : null;

  const layout = layoutRiver(model);
  const { nodeX, nodeW, srcX } = RIVER;
  const width = nodeX + nodeW;
  const monthName = new Date(month.year, month.month - 1, 1).toLocaleDateString("en-US", { month: "long" });
  const toggle = (key: StreamKey) => setSelected((cur) => (cur === key ? null : key));
  const incomeBottom = layout.barTop + layout.barHeight;
  const incomeTop = layout.barTop + layout.shortfallHeight;

  const summary = model.streams.map((s) => `${s.key} ${pctText(s) ?? money(s.amountMinor)}`).join(", ");

  let details;
  const sel = selected ? model.streams.find((s) => s.key === selected) : undefined;
  if (!sel) {
    let text: string;
    if (model.shortfallMinor > 0) {
      text = `You've spent ${money(model.shortfallMinor)} more than you earned in ${monthName}.`;
    } else if (model.keptPct !== null) {
      text = `${100 - model.keptPct}% of ${monthName}'s income went to your budget, ${model.keptPct}% stayed with you.`;
    } else {
      text = `All of ${monthName}'s income went to your budget.`;
    }
    details = <p className={styles.caption}>{`${text} Tap a stream to follow it.`}</p>;
  } else if (sel.key === "Kept") {
    const rest = month.leftToSpendMinor;
    details = (
      <>
        <p className={styles.title}>
          <span>Kept</span>
          <span className={`${styles.meta} num`}>{`${pctText(sel)} of income`}</span>
        </p>
        <ul className={styles.rows}>
          <li className={styles.row}>
            <span>So far</span>
            <span className="num">{money(month.netMinor)}</span>
          </li>
          {rest > 0 && (
            <li className={styles.row}>
              <span>If you spend the rest of your budget</span>
              <span className="num">{money(month.netMinor - rest)}</span>
            </li>
          )}
        </ul>
        <p className={styles.foot}>Upcoming income isn't counted yet.</p>
      </>
    );
  } else if (sel.key === "Other") {
    details = (
      <>
        <p className={styles.title}>
          <span>Other</span>
          <span className={`${styles.meta} num`}>{money(sel.amountMinor)}</span>
        </p>
        <p className={styles.foot}>Spending outside your budget groups.</p>
      </>
    );
  } else {
    const g = month.groups.find((x) => x.group === sel.key);
    const budget = g?.budgetMinor ?? 0;
    const spent = g?.spentMinor ?? 0;
    const left = budget - spent;
    details = (
      <>
        <p className={styles.title}>
          <span>{sel.key}</span>
          <span className={`${styles.meta} num`}>{`${money(spent)} of ${money(budget)}`}</span>
        </p>
        <ul className={styles.rows}>
          {(g?.categories ?? [])
            .filter((c) => c.spentMinor > 0)
            .map((c) => (
              <li key={c.categoryId} className={styles.row}>
                <span>{c.name}</span>
                <span className="num">
                  {c.status === "Over" && (
                    <>
                      <span className={styles.over}>{`over by ${money(c.spentMinor - c.budgetMinor)}`}</span>{" "}
                    </>
                  )}
                  <span>{money(c.spentMinor)}</span>
                </span>
              </li>
            ))}
        </ul>
        <p className={styles.foot}>
          {left >= 0 ? `${money(left)} left in ${sel.key} this month.` : `${sel.key} is ${money(-left)} over.`}
        </p>
      </>
    );
  }

  const faded = (key: StreamKey, dim: number) => (selected && selected !== key ? dim : 1);

  return (
    <section className={styles.card} aria-label="Where your income flowed">
      <div className={styles.head}>
        <h2 className={styles.heading}>Where your income flowed</h2>
        <span className={`${styles.income} num`}>Income {money(model.incomeMinor)}</span>
      </div>
      <div className={styles.chart} style={{ height: layout.height }}>
        <svg
          className={styles.svg}
          width={width}
          height={layout.height}
          viewBox={`0 0 ${width} ${layout.height}`}
          role="img"
          aria-label={`Income split: ${summary}`}
        >
          <defs>
            <pattern id={`${uid}-stripe`} width="6" height="6" patternUnits="userSpaceOnUse" patternTransform="rotate(45)">
              <rect width="6" height="6" fill="var(--over)" opacity="0.25" />
              <rect width="3" height="6" fill="var(--over)" />
            </pattern>
            {model.streams.map((s) => (
              <linearGradient key={s.key} id={`${uid}-${s.key}`} x1="0" x2="1" y1="0" y2="0">
                <stop offset="0" stopColor="var(--ink-2)" stopOpacity="0.35" />
                <stop offset="1" stopColor={s.color} stopOpacity="0.9" />
              </linearGradient>
            ))}
          </defs>
          {model.shortfallMinor > 0 && (
            <rect x={0} y={layout.barTop} width={srcX} height={layout.shortfallHeight} fill={`url(#${uid}-stripe)`}>
              <title>Not covered by income</title>
            </rect>
          )}
          {incomeBottom > incomeTop && (
            <rect x={0} y={incomeTop} width={srcX} height={incomeBottom - incomeTop} rx={6} fill="var(--ink-2)" />
          )}
          {incomeBottom - incomeTop >= 60 && (
            <text
              transform={`translate(${srcX / 2},${(incomeTop + incomeBottom) / 2}) rotate(-90)`}
              textAnchor="middle"
              dominantBaseline="central"
              fill="var(--surface)"
              fontSize="10"
              letterSpacing="1.5"
            >
              INCOME
            </text>
          )}
          {model.streams.map((s, i) => (
            <path
              key={`r-${s.key}`}
              className={styles.ribbon}
              d={ribbonPath(layout.streams[i])}
              fill={`url(#${uid}-${s.key})`}
              opacity={selected ? (selected === s.key ? 1 : 0.12) : 0.75}
              onClick={() => toggle(s.key)}
            />
          ))}
          {model.streams.map((s, i) => (
            <rect
              key={`n-${s.key}`}
              className={styles.node}
              x={nodeX}
              y={layout.streams[i].nodeTop}
              width={nodeW}
              height={layout.streams[i].nodeBottom - layout.streams[i].nodeTop}
              rx={3}
              fill={s.color}
              opacity={faded(s.key, 0.3)}
            />
          ))}
        </svg>
        {model.streams.map((s, i) => (
          <button
            key={s.key}
            type="button"
            className={styles.label}
            aria-pressed={selected === s.key}
            style={{
              left: nodeX + nodeW + 12,
              top: layout.streams[i].labelTop,
              height: RIVER.labelHeight,
              opacity: faded(s.key, 0.4),
            }}
            onClick={() => toggle(s.key)}
          >
            <span className={styles.name} style={{ color: s.color }}>
              {s.key}
            </span>
            <span className={`${styles.amount} num`} style={s.key === "Kept" ? { color: "var(--pos)" } : undefined}>
              {money(s.amountMinor)}
            </span>
            {pctText(s) && <span className={`${styles.pct} num`}>{pctText(s)}</span>}
          </button>
        ))}
      </div>
      <div className={styles.details} aria-live="polite">
        {details}
      </div>
    </section>
  );
}
