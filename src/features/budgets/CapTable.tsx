import { Pin } from "lucide-react";
import type { KeyboardEvent } from "react";
import type { BudgetReportRow } from "../../api/types";
import { formatMoney } from "../../ui/format";
import styles from "./CapTable.module.css";
import {
  CARRY_LABEL,
  STATUS_LABEL,
  capStatus,
  draftOf,
  effectiveMinor,
  isChanged,
  isPinned,
  limitMinorOf,
  pinLabel,
  planSummary,
  progressPct,
  remainingCell,
  totalRemainingCell,
  rowTags,
  weeklyLine,
  type CapDraft,
  type CapStatus,
} from "./plan";

interface Props {
  /** Rows shown (after filtering). */
  rows: BudgetReportRow[];
  /** All rows; the footer totals use these so they do not change with the filter. */
  allRows: BudgetReportRow[];
  drafts: Record<number, CapDraft>;
  canEdit: boolean;
  pinBusy: boolean;
  onDraft: (id: number, d: CapDraft) => void;
  onCommit: (id: number) => void;
  onCarry: (id: number, carry: boolean) => void;
  onPin: (id: number) => void;
}

const STATUSES: CapStatus[] = ["good", "warn", "over", "none"];
const PACE_ON = "This week’s spending is in step with how far through the week we are";
const PACE_AHEAD = "This week’s spending is running more than 10% ahead of how far through the week we are";

export function CapTable({ rows, allRows, drafts, canEdit, pinBusy, onDraft, onCommit, onCarry, onPin }: Props) {
  const total = planSummary(allRows, drafts);
  const totalRem = totalRemainingCell(total.budgetMinor, total.remainingMinor);
  return (
    <div className={styles.wrap}>
      {allRows.length > 0 && (
        <ul className={styles.legend} aria-label="Legend">
          {STATUSES.map((s) => (
            <li key={s}>
              <span className={`${styles.dot} ${styles[s]}`} aria-hidden="true" />
              {STATUS_LABEL[s].short}
            </li>
          ))}
          {canEdit && <li>Pin = repeat every month</li>}
          {canEdit && <li>Carry = roll leftover into next month</li>}
        </ul>
      )}
      <div role="table" aria-label="Monthly budgets" className={styles.table}>
        <div role="row" className={`${styles.grid} ${styles.head}`}>
          <span role="columnheader" aria-label="Status" />
          <span role="columnheader">Category</span>
          <span role="columnheader" className={styles.num}>Spent</span>
          <span role="columnheader" className={styles.num}>Budget</span>
          <span role="columnheader">Carry</span>
          <span role="columnheader" className={styles.num}>Remaining</span>
          <span role="columnheader">Progress</span>
        </div>
        {rows.map((r) => {
          const d = drafts[r.categoryId] ?? draftOf(r);
          const eff = effectiveMinor(r, d);
          const st = capStatus(r.spentMinor, eff);
          const rem = remainingCell(r, d);
          const tags = rowTags(r);
          const wk = weeklyLine(r);
          const pinned = isPinned(r, d);
          const commitOnEnter = (e: KeyboardEvent<HTMLInputElement>) => {
            if (e.key === "Enter") onCommit(r.categoryId);
          };
          return (
            <div role="row" key={r.categoryId} data-cap={r.categoryId} className={`${styles.grid} ${styles.row}`}>
              <span role="cell" className={styles.status}>
                <span role="img" aria-label={STATUS_LABEL[st].long} className={`${styles.dot} ${styles[st]}`} />
              </span>
              <span role="cell" className={styles.cat}>
                <span className={styles.chip} style={{ background: r.colorHex ?? "var(--ink-2)" }} aria-hidden="true" />
                <span className={styles.nameWrap}>
                  <b className={styles.name}>{r.categoryName}</b>
                  {tags.map((t) => (
                    <span key={t} className={styles.tag}>{t}</span>
                  ))}
                </span>
              </span>
              <span role="cell" className={`${styles.spent} ${styles.num}`}>
                <span className={styles.phoneOnly}>Spent </span>
                <span>{formatMoney(r.spentMinor)}</span>
              </span>
              <span role="cell" className={styles.budget}>
                {canEdit && (
                  <button
                    type="button"
                    className={`${styles.pin} ${pinned ? styles.pinned : ""} pm-tap`}
                    aria-pressed={pinned}
                    aria-label={pinLabel(r, d)}
                    title={pinLabel(r, d)}
                    disabled={pinBusy}
                    onClick={() => onPin(r.categoryId)}
                  >
                    <Pin size={16} aria-hidden="true" fill={pinned ? "currentColor" : "none"} />
                  </button>
                )}
                <span className={styles.currency} aria-hidden="true">$</span>
                <input
                  type="number"
                  min="0"
                  step="1"
                  inputMode="decimal"
                  className={`${styles.input} ${isChanged(r, d) ? styles.changed : ""}`}
                  aria-label={`${r.categoryName} budget`}
                  value={d.limit}
                  disabled={!canEdit}
                  onChange={(e) => onDraft(r.categoryId, { ...d, limit: e.target.value })}
                  onBlur={() => onCommit(r.categoryId)}
                  onKeyDown={commitOnEnter}
                />
              </span>
              <span role="cell" className={styles.carry}>
                <button
                  type="button"
                  role="switch"
                  aria-checked={d.carry}
                  aria-label={`${CARRY_LABEL} (${r.categoryName})`}
                  title={CARRY_LABEL}
                  className={`${styles.switch} ${d.carry ? styles.on : ""} pm-tap`}
                  disabled={!canEdit || limitMinorOf(d) === 0}
                  onClick={() => onCarry(r.categoryId, !d.carry)}
                >
                  <span className={styles.track} aria-hidden="true">
                    <span className={styles.knob} />
                  </span>
                  <span className={styles.phoneOnly} aria-hidden="true">Carry</span>
                </button>
              </span>
              <span role="cell" className={`${styles.remaining} ${styles.num} ${styles["t_" + rem.tone]}`}>
                {rem.text}
              </span>
              <span role="cell" className={styles.progress}>
                {st !== "none" && (
                  <span className={styles.bar}>
                    <span className={`${styles.fill} ${styles["f_" + st]}`} style={{ width: `${progressPct(r, d)}%` }} />
                  </span>
                )}
              </span>
              {wk && (
                <div className={styles.weekly}>
                  This week: <b className={styles["t_" + wk.tone]}>{wk.leftText}</b> {wk.ofText} {"·"}{" "}
                  <span title={wk.planTitle}>{wk.basis}</span>
                  {wk.pace && (
                    <span
                      className={`${styles.pace} ${wk.pace === "ahead" ? styles.ahead : ""}`}
                      title={wk.pace === "ahead" ? PACE_AHEAD : PACE_ON}
                    >
                      {wk.pace === "ahead" ? "ahead of pace" : "on pace"}
                    </span>
                  )}
                </div>
              )}
            </div>
          );
        })}
        <div role="row" data-testid="cap-total" className={`${styles.grid} ${styles.foot}`}>
          <span role="cell" className={styles.status} />
          <b role="cell" className={styles.name}>Total</b>
          <span role="cell" className={styles.num}>{formatMoney(total.spentMinor)}</span>
          <span role="cell" className={styles.num}>{formatMoney(total.budgetMinor)}</span>
          <span role="cell" className={styles.carry} />
          <span role="cell" className={`${styles.num} ${totalRem.tone === "none" ? "" : styles["t_" + totalRem.tone]}`}>
            {totalRem.text}
          </span>
          <span role="cell" className={styles.progress}>
            <span className={styles.bar}>
              <span className={`${styles.fill} ${styles["f_" + total.status]}`} style={{ width: `${total.pct}%` }} />
            </span>
          </span>
        </div>
      </div>
    </div>
  );
}
