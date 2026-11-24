import { useEffect, useId, useState, type ReactNode } from "react";
import { CalendarDays } from "lucide-react";
import type { Category, CategoryKind } from "../../api/types";
import { useIsPhone } from "../../shell/useIsPhone";
import { Button } from "../../ui/Button";
import { SearchField } from "../../ui/SearchField";
import { Sheet } from "../../ui/Sheet";
import { DatePanel } from "./DatePanel";
import { FilterChips } from "./FilterChips";
import { activePreset, dateButtonLabel, filterChips, hasExplicitRange, type FilterChip, type TxnFilters } from "./filters";
import field from "../../ui/Field.module.css";
import styles from "./Toolbar.module.css";

interface Props {
  filters: TxnFilters;
  categories: Category[];
  monthLabel: string;
  onChange: (patch: Partial<TxnFilters>) => void;
  onClearAll: () => void;
  /** The ledger switcher (renders nothing when there is only one ledger). */
  ledger?: ReactNode;
  /** True when a ledger other than your own is showing. */
  ledgerActive?: boolean;
  /** Phone Reset; defaults to clearing type, category and date only. */
  onReset?: () => void;
}

const KINDS: { label: string; value: CategoryKind | null }[] = [
  { label: "All", value: null },
  { label: "Income", value: "Income" },
  { label: "Expense", value: "Expense" },
];

const SORTS: { value: string; label: string }[] = [
  { value: "Date:desc", label: "Newest first" },
  { value: "Date:asc", label: "Oldest first" },
  { value: "Amount:desc", label: "Highest amount" },
  { value: "Amount:asc", label: "Lowest amount" },
  { value: "Description:asc", label: "Description A to Z" },
  { value: "Description:desc", label: "Description Z to A" },
];

const CHIP_PATCH: Record<FilterChip["key"], Partial<TxnFilters>> = {
  search: { search: "" },
  kind: { kind: null },
  categoryId: { categoryId: null },
  date: { from: "", to: "", range: null },
};

const RESET_PATCH: Partial<TxnFilters> = { kind: null, categoryId: null, from: "", to: "", range: null };

export function Toolbar({ filters, categories, monthLabel, onChange, onClearAll, ledger, ledgerActive = false, onReset }: Props) {
  const phone = useIsPhone();
  const panelId = useId();
  const [open, setOpen] = useState(false);
  const [sheetOpen, setSheetOpen] = useState(false);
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

  const search = (
    <SearchField
      className={styles.searchGrow}
      label="Search transactions"
      value={draft}
      onChange={(v) => {
        setDraft(v);
        // Clearing is immediate; typing is debounced above.
        if (!v) onChange({ search: "" });
      }}
    />
  );

  const kindSeg = (
    <div className={`${field.seg} ${styles.seg}`} role="group" aria-label="Kind">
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
  );

  const categorySelect = (
    <select
      className={`${field.control} ${styles.select}`}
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
  );

  const sortSelect = (
    <select
      className={`${field.control} ${styles.select}`}
      aria-label="Sort"
      value={`${filters.sort}:${filters.dir}`}
      onChange={(e) => {
        const [sort, dir] = e.target.value.split(":");
        onChange({ sort: sort as TxnFilters["sort"], dir: dir as TxnFilters["dir"] });
      }}
    >
      {SORTS.map((s) => (
        <option key={s.value} value={s.value}>
          {s.label}
        </option>
      ))}
    </select>
  );

  if (phone) {
    const count =
      (filters.kind ? 1 : 0) + (filters.categoryId !== null ? 1 : 0) + (hasExplicitRange(filters) ? 1 : 0) + (ledgerActive ? 1 : 0);
    return (
      <div className={styles.toolbar}>
        <div className={styles.row}>
          {search}
          <Button
            variant="secondary"
            className={styles.filterBtn}
            aria-label={count ? `Filter, ${count} active` : "Filter"}
            onClick={() => setSheetOpen(true)}
          >
            Filter
            {count > 0 && <span className={`${styles.badge} num`}>{count}</span>}
          </Button>
        </div>
        <Sheet open={sheetOpen} onClose={() => setSheetOpen(false)} title="Filter">
          <div className={styles.sheet}>
            {ledger ? (
              <div className={styles.group}>
                <span className={field.label}>Ledger</span>
                {ledger}
              </div>
            ) : null}
            <div className={styles.group}>
              <span className={field.label}>Type</span>
              {kindSeg}
            </div>
            <div className={styles.group}>
              <span className={field.label}>Category</span>
              {categorySelect}
            </div>
            <div className={styles.group}>
              <span className={field.label}>Date</span>
              <DatePanel filters={filters} monthLabel={monthLabel} onChange={onChange} bare />
            </div>
            <div className={styles.group}>
              <span className={field.label}>Sort</span>
              {sortSelect}
            </div>
            <div className={styles.sheetActions}>
              <Button variant="ghost" onClick={() => (onReset ? onReset() : onChange(RESET_PATCH))}>
                Reset
              </Button>
              <Button onClick={() => setSheetOpen(false)}>Done</Button>
            </div>
          </div>
        </Sheet>
      </div>
    );
  }

  const preset = activePreset(filters);
  return (
    <div className={styles.toolbar}>
      <div className={styles.row}>
        {search}
        {kindSeg}
        {categorySelect}
        <Button
          variant="secondary"
          className={preset !== "month" ? styles.dateActive : undefined}
          icon={<CalendarDays size={16} />}
          aria-expanded={open}
          aria-controls={panelId}
          onClick={() => setOpen((o) => !o)}
        >
          {dateButtonLabel(filters, monthLabel)}
        </Button>
        {sortSelect}
        {ledger}
      </div>
      {open && <DatePanel id={panelId} filters={filters} monthLabel={monthLabel} onChange={onChange} />}
      <FilterChips chips={filterChips(filters, categories)} onClear={(key) => onChange(CHIP_PATCH[key])} onClearAll={onClearAll} />
    </div>
  );
}
