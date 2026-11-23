import type { BudgetOwner } from "../../api/types";
import styles from "./ContextSwitcher.module.css";

interface ContextSwitcherProps {
  owners: BudgetOwner[];
  activeOwnerId: string | null;
  onChange(ownerId: string | null): void;
  /** Show the read-only note for shared budgets (Home); Budgets drives edit rights from its report. */
  readOnlyNote?: boolean;
  /** Active joint budget: the budget is fixed, so there is nothing to switch. */
  hidden?: boolean;
}

export function ContextSwitcher({ owners, activeOwnerId, onChange, readOnlyNote = true, hidden = false }: ContextSwitcherProps) {
  if (hidden || owners.length <= 1) return null;
  const active = owners.find((o) => o.ownerId === activeOwnerId) ?? owners.find((o) => o.isSelf);
  const readOnly = active ? !active.isSelf : false;

  return (
    <div className={styles.wrap}>
      <div className={styles.chips} role="group" aria-label="Budget">
        {owners.map((o) => {
          const isActive = o.ownerId === active?.ownerId;
          return (
            <button
              key={o.ownerId}
              type="button"
              className={`${styles.chip} ${isActive ? styles.active : ""}`}
              aria-pressed={isActive}
              onClick={() => onChange(o.ownerId)}
            >
              {o.isSelf ? "You" : o.label}
              {!o.isSelf && !o.canEdit && <span className={styles.tag}>view</span>}
            </button>
          );
        })}
      </div>
      {readOnly && readOnlyNote && <p className={styles.note}>Viewing a shared budget · read-only.</p>}
    </div>
  );
}
