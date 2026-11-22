import { useRef, useState } from "react";
import type { BudgetMonth, BudgetMonthRow } from "../../api/types";
import { ApiError } from "../../api/client";
import { useSetCap } from "../../api/queries";
import { formatMoney } from "../../ui/format";
import { useToast } from "../../ui/Toast";
import styles from "./BudgetList.module.css";

interface Props {
  month: BudgetMonth;
  ownerId: string | null;
  readOnly: boolean;
  onOpenCategory(categoryId: number): void;
}

const GROUP_ORDER = ["Essentials", "Lifestyle", "Goals"] as const;

export function BudgetList({ month, ownerId, readOnly, onOpenCategory }: Props) {
  const setCap = useSetCap();
  const toast = useToast();
  const [editingId, setEditingId] = useState<number | null>(null);
  const [draft, setDraft] = useState("");
  const [saving, setSaving] = useState(false);
  // Enter commits and then unmounts the input, which blurs it; this stops a second commit.
  const committing = useRef(false);

  function startEdit(row: BudgetMonthRow) {
    setDraft(String(row.budgetMinor / 100));
    committing.current = false;
    setEditingId(row.categoryId);
  }

  async function commit(row: BudgetMonthRow) {
    if (committing.current || saving) return;
    committing.current = true;
    const v = Number(draft);
    setEditingId(null);
    if (draft.trim() === "" || !Number.isFinite(v) || v < 0 || Math.round(v * 100) === row.budgetMinor) return;
    if (v <= 0 && row.isFromDefault) {
      toast.error(
        `${row.name} uses its pinned ${formatMoney(row.templateMinor)} monthly default — unpin it on the Budgets page to remove it.`,
      );
      return;
    }
    setSaving(true);
    try {
      await setCap.mutateAsync({
        categoryId: row.categoryId,
        year: month.year,
        month: month.month,
        limitDollars: v,
        enableCarryOver: row.carryOverEnabled,
        ownerId,
      });
      toast.success(
        v > 0 ? `${row.name} budget set to ${formatMoney(Math.round(v * 100))}` : `Removed the ${row.name} budget`,
      );
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status !== 401) toast.error(err.userMessage);
      } else {
        console.error("Failed to set budget cap", err);
        toast.error("Something went wrong. Please try again.");
      }
    } finally {
      setSaving(false);
    }
  }

  function amount(row: BudgetMonthRow) {
    const label = row.hasBudget ? formatMoney(row.budgetMinor) : "no budget";
    if (editingId === row.categoryId) {
      return (
        <input
          className={styles.input}
          type="number"
          inputMode="decimal"
          min={0}
          step={1}
          autoFocus
          aria-label={`${row.name} budget`}
          value={draft}
          onChange={(e) => setDraft(e.target.value)}
          onBlur={() => void commit(row)}
          onKeyDown={(e) => {
            if (e.key === "Enter") void commit(row);
            else if (e.key === "Escape") {
              committing.current = true;
              setEditingId(null);
            }
          }}
        />
      );
    }
    if (readOnly) return <span>{label}</span>;
    return (
      <button type="button" className={`pm-tap ${styles.cap}`} onClick={() => startEdit(row)}>
        {label}
      </button>
    );
  }

  return (
    <div className={styles.list}>
      {GROUP_ORDER.map((name) => {
        const g = month.groups.find((x) => x.group === name);
        if (!g) return null;
        const rows = g.categories.filter((c) => c.hasBudget || c.spentMinor > 0);
        if (rows.length === 0) return null;
        return (
          <section key={name} className={styles.group}>
            <header className={styles.groupHead}>
              <h3 className={styles.groupName}>{name}</h3>
              <span className={styles.groupTotal}>
                {formatMoney(g.spentMinor)} of {formatMoney(g.budgetMinor)}
              </span>
            </header>
            {rows.map((row) => {
              const pct =
                row.hasBudget && row.budgetMinor > 0 ? Math.min(100, (row.spentMinor / row.budgetMinor) * 100) : 0;
              const tone = row.status === "Over" ? styles.over : row.status === "Warn" ? styles.warn : "";
              return (
                <div key={row.categoryId} className={styles.row}>
                  <div className={styles.who}>
                    <span className={styles.dot} style={row.colorHex ? { background: row.colorHex } : undefined} />
                    <button type="button" className={`pm-tap ${styles.name}`} onClick={() => onOpenCategory(row.categoryId)}>
                      {row.name}
                    </button>
                  </div>
                  <div className={styles.amounts}>
                    <span>{formatMoney(row.spentMinor)} /</span>
                    {amount(row)}
                  </div>
                  {row.hasBudget ? (
                    <div className={styles.bar} role="presentation">
                      <div className={`${styles.fill} ${tone}`} style={{ width: `${pct}%` }} />
                    </div>
                  ) : null}
                </div>
              );
            })}
          </section>
        );
      })}
    </div>
  );
}
