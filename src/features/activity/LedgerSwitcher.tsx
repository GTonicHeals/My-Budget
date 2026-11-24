import type { BudgetOwner } from "../../api/types";
import field from "../../ui/Field.module.css";
import { ledgerLabel } from "./ledger";
import styles from "./LedgerSwitcher.module.css";

interface Props {
  owners: BudgetOwner[];
  activeOwnerId: string;
  onChange(ownerId: string | null): void;
  hidden?: boolean;
}

/** Picks whose ledger Activity shows. "" is your own. Renders nothing when there is only one ledger. */
export function LedgerSwitcher({ owners, activeOwnerId, onChange, hidden = false }: Props) {
  if (hidden || owners.length < 2) return null;
  const self = owners.find((o) => o.isSelf);
  return (
    <div className={styles.wrap}>
      <select
        className={`${field.control} ${styles.select}`}
        aria-label="Whose ledger"
        value={activeOwnerId}
        onChange={(e) => onChange(e.target.value || null)}
      >
        {owners.map((o) => (
          <option key={o.ownerId} value={o === self ? "" : o.ownerId}>
            {ledgerLabel(o)}
          </option>
        ))}
      </select>
    </div>
  );
}
