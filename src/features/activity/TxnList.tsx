import { ChevronDown, ChevronLeft, ChevronRight, ChevronUp, Trash2 } from "lucide-react";
import type { Category, TransactionPage, TransactionRow } from "../../api/types";
import type { SortColumn } from "../../api/queries";
import { formatShortDate } from "../../ui/dates";
import { formatMoney } from "../../ui/format";
import { emptyKind, type TxnFilters } from "./filters";
import styles from "./TxnList.module.css";

export interface TxnListProps {
  page: TransactionPage | undefined;
  loading: boolean;
  filters: TxnFilters;
  categories: Category[];
  monthLabel: string;
  onSort(col: SortColumn): void;
  onPage(page: number): void;
  onEdit(row: TransactionRow): void;
  onDelete(row: TransactionRow): void;
  onClearFilters(): void;
  onShowAllTime(): void;
}

function rowName(row: TransactionRow): string {
  return row.description || row.merchant || (row.kind === "Income" ? "Income" : "Expense");
}

export function TxnList(props: TxnListProps) {
  const { page, loading, filters, categories, monthLabel } = props;

  if (!page && loading) {
    return (
      <div className={styles.list} data-testid="txn-skeleton" aria-busy="true">
        {Array.from({ length: 6 }, (_, i) => (
          <div key={i} role="presentation" className={styles.skeleton} />
        ))}
      </div>
    );
  }
  if (!page) return null;

  const colorOf = (id: number) => categories.find((c) => c.id === id)?.colorHex ?? "var(--ink-2)";
  const total = page.totalItems;
  const first = page.page * page.pageSize + 1;
  const last = Math.min(total, (page.page + 1) * page.pageSize);
  const lastPage = Math.ceil(total / page.pageSize) - 1;

  return (
    <div className={styles.list} aria-busy={loading} style={loading ? { opacity: 0.6 } : undefined}>
      {!page.canEdit && <p className={styles.note}>View-only ledger.</p>}
      <div className={styles.header}>
        <SortButton col="Date" filters={filters} onSort={props.onSort} />
        <SortButton col="Description" filters={filters} onSort={props.onSort} />
        <span className={styles.catLabel}>Category</span>
        <SortButton col="Amount" filters={filters} onSort={props.onSort} className={styles.amountHead} />
        <span className={styles.trailing} />
      </div>
      {page.items.length === 0 ? (
        <Empty {...props} monthLabel={monthLabel} />
      ) : (
        page.items.map((row) => {
          const name = rowName(row);
          const both = row.description && row.merchant;
          const cells = (
            <>
              <span className={styles.desc}>
                <span>{name}</span>
                {both && <span className={styles.merchant}>· {row.merchant}</span>}
                {row.loggedBy && (
                  <span className={styles.chip}>logged by {row.loggedBy === "You" ? "you" : row.loggedBy}</span>
                )}
              </span>
              <span className={styles.cat}>
                <span className={styles.dot} style={{ background: colorOf(row.categoryId) }} />
                <span>{row.categoryName + (row.type === "Transfer" ? " · transfer" : "")}</span>
              </span>
            </>
          );
          return (
            <div key={row.id} className={styles.row}>
              <span className={styles.date}>{formatShortDate(row.date)}</span>
              {page.canEdit ? (
                <button type="button" className={styles.editBtn} aria-label={`Edit ${name}`} onClick={() => props.onEdit(row)}>
                  {cells}
                </button>
              ) : (
                <span className={styles.editBtn}>{cells}</span>
              )}
              <span className={row.kind === "Income" ? `${styles.amount} ${styles.pos}` : styles.amount}>
                {formatMoney(row.kind === "Income" ? row.amountMinor : -row.amountMinor, { sign: true })}
              </span>
              {page.canEdit ? (
                <button type="button" className={styles.del} aria-label={`Delete ${name}`} onClick={() => props.onDelete(row)}>
                  <Trash2 size={16} aria-hidden="true" />
                </button>
              ) : (
                <span className={styles.del} />
              )}
            </div>
          );
        })
      )}
      {total > 0 && (
        <div className={styles.pager}>
          <button type="button" className={styles.pageBtn} disabled={page.page <= 0} onClick={() => props.onPage(page.page - 1)}>
            <ChevronLeft size={16} aria-hidden="true" />
            Previous
          </button>
          <span>{`${first}–${last} of ${total}`}</span>
          <button type="button" className={styles.pageBtn} disabled={page.page >= lastPage} onClick={() => props.onPage(page.page + 1)}>
            Next
            <ChevronRight size={16} aria-hidden="true" />
          </button>
        </div>
      )}
    </div>
  );
}

function SortButton({ col, filters, onSort, className }: {
  col: SortColumn; filters: TxnFilters; onSort(col: SortColumn): void; className?: string;
}) {
  const active = filters.sort === col;
  const Icon = filters.dir === "asc" ? ChevronUp : ChevronDown;
  return (
    <button
      type="button"
      className={className ? `${styles.sortBtn} ${className}` : styles.sortBtn}
      aria-label={`Sort by ${col}`}
      aria-pressed={active}
      onClick={() => onSort(col)}
    >
      {col}
      {active && <Icon size={14} aria-hidden="true" />}
    </button>
  );
}

function Empty({ filters, monthLabel, onClearFilters, onShowAllTime }: TxnListProps) {
  const kind = emptyKind(filters);
  const message = {
    filtered: "No transactions match these filters.",
    month: `No transactions in ${monthLabel}.`,
    allTime: "No transactions yet.",
    range: "No transactions in this date range.",
  }[kind];
  return (
    <div className={styles.empty}>
      <p>{message}</p>
      {kind === "filtered" && <button type="button" className={styles.pageBtn} onClick={onClearFilters}>Clear filters</button>}
      {(kind === "month" || kind === "range") && (
        <button type="button" className={styles.pageBtn} onClick={onShowAllTime}>Show all time</button>
      )}
    </div>
  );
}
