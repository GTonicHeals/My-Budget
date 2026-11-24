import { useId } from "react";
import { RANGE_LABEL, activePreset, type RangePreset, type TxnFilters } from "./filters";
import field from "../../ui/Field.module.css";
import styles from "./Toolbar.module.css";

interface Props {
  id?: string;
  filters: TxnFilters;
  monthLabel: string;
  onChange: (patch: Partial<TxnFilters>) => void;
  /** No border or padding, for use inside a sheet. */
  bare?: boolean;
}

const PRESETS: RangePreset[] = ["30", "90", "year", "all"];

export function DatePanel({ id, filters, monthLabel, onChange, bare }: Props) {
  const uid = useId();
  const active = activePreset(filters);
  const btn = (on: boolean) => `${field.segBtn} ${styles.preset} ${on ? field.segOn : ""}`;
  return (
    <div id={id} className={bare ? `${styles.panel} ${styles.bare}` : styles.panel}>
      <div className={styles.presets}>
        <button type="button" className={btn(active === "month")} aria-pressed={active === "month"} onClick={() => onChange({ range: null, from: "", to: "" })}>
          {monthLabel}
        </button>
        {PRESETS.map((r) => (
          <button key={r} type="button" className={btn(active === r)} aria-pressed={active === r} onClick={() => onChange({ range: r, from: "", to: "" })}>
            {RANGE_LABEL[r]}
          </button>
        ))}
      </div>
      <div className={styles.custom}>
        <label htmlFor={`${uid}-from`} className={styles.dateLabel}>From</label>
        <input id={`${uid}-from`} type="date" className={field.control} value={filters.from} onChange={(e) => onChange({ from: e.target.value, range: null })} />
        <label htmlFor={`${uid}-to`} className={styles.dateLabel}>To</label>
        <input id={`${uid}-to`} type="date" className={field.control} value={filters.to} onChange={(e) => onChange({ to: e.target.value, range: null })} />
        <button type="button" className={styles.link} onClick={() => onChange({ from: "", to: "", range: null })}>
          Clear
        </button>
      </div>
    </div>
  );
}
