import { useEffect, useId, useState } from "react";
import { CalendarDays, Search, X } from "lucide-react";
import type { Category, CategoryKind } from "../../api/types";
import { DatePanel } from "./DatePanel";
import { FilterChips } from "./FilterChips";
import { activePreset, dateButtonLabel, filterChips, type FilterChip, type TxnFilters } from "./filters";
import field from "../../ui/Field.module.css";
import styles from "./Toolbar.module.css";

interface Props {
  filters: TxnFilters;
  categories: Category[];
  monthLabel: string;
  onChange: (patch: Partial<TxnFilters>) => void;
  onClearAll: () => void;
}

const KINDS: { label: string; value: CategoryKind | null }[] = [
  { label: "All", value: null },
  { label: "Income", value: "Income" },
  { label: "Expense", value: "Expense" },
];

const CHIP_PATCH: Record<FilterChip["key"], Partial<TxnFilters>> = {
  search: { search: "" },
  kind: { kind: null },
  categoryId: { categoryId: null },
  date: { from: "", to: "", range: null },
};

export function Toolbar({ filters, categories, monthLabel, onChange, onClearAll }: Props) {
  const panelId = useId();
  const [open, setOpen] = useState(false);
  const [draft, setDraft] = useState(filters.search);

  // Re-sync when the search changes from outside (chip / Clear all).
  useEffect(() => setDraft((d) => (d.trim() === filters.search ? d : filters.search)), [filters.search]);

  useEffect(() => {
    if (draft.trim() === filters.search) return;
    const t = setTimeout(() => onChange({ search: draft.trim() }), 300);
    return () => clearTimeout(t);
    // onChange identity may change every render; only the draft should restart the timer.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [draft]);

  const clearSearch = () => {
    setDraft("");
    onChange({ search: "" });
  };

  const preset = activePreset(filters);

  return (
    <div className={styles.toolbar}>
      <div className={styles.row}>
        <div className={styles.search}>
          <Search size={16} aria-hidden="true" className={styles.searchIcon} />
          <input
            type="search"
            className={`${field.control} ${styles.searchInput}`}
            aria-label="Search transactions"
            placeholder="Search description or merchant"
            value={draft}
            onChange={(e) => setDraft(e.target.value)}
          />
          {draft && (
            <button type="button" className={styles.searchClear} aria-label="Clear search" onClick={clearSearch}>
              <X size={16} aria-hidden="true" />
            </button>
          )}
        </div>
        <div className={field.seg} role="group" aria-label="Kind">
          {KINDS.map((k) => (
            <button
              key={k.label}
              type="button"
              className={`${field.segBtn} ${filters.kind === k.value ? field.segOn : ""}`}
              aria-pressed={filters.kind === k.value}
              onClick={() => onChange({ kind: k.value })}
            >
              {k.label}
            </button>
          ))}
        </div>
        <select
          className={`${field.control} ${styles.category}`}
          aria-label="Filter by category"
          value={filters.categoryId ?? ""}
          onChange={(e) => onChange({ categoryId: e.target.value ? Number(e.target.value) : null })}
        >
          <option value="">All categories</option>
          {categories.map((c) => (
            <option key={c.id} value={c.id}>
              {c.name}
            </option>
          ))}
        </select>
        <button
          type="button"
          className={`pm-tap ${styles.dateBtn} ${preset !== "month" ? styles.dateActive : ""}`}
          aria-expanded={open}
          aria-controls={panelId}
          onClick={() => setOpen((o) => !o)}
        >
          <CalendarDays size={16} aria-hidden="true" />
          {dateButtonLabel(filters, monthLabel)}
        </button>
      </div>
      {open && <DatePanel id={panelId} filters={filters} monthLabel={monthLabel} onChange={onChange} />}
      <FilterChips chips={filterChips(filters, categories)} onClear={(key) => onChange(CHIP_PATCH[key])} onClearAll={onClearAll} />
    </div>
  );
}
