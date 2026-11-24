import { ChevronLeft, ChevronRight } from "lucide-react";
import type { Category, TransactionPage, TransactionRow } from "../../api/types";
import { Button } from "../../ui/Button";
import { formatDayHeading, formatShortDate } from "../../ui/dates";
import { EmptyState } from "../../ui/EmptyState";
import { formatMoney } from "../../ui/format";
import { ListRow, Swatch } from "../../ui/ListRow";
import { categoryColor } from "../../ui/series";
import { emptyKind, type TxnFilters } from "./filters";
import styles from "./TxnList.module.css";

export interface TxnListProps {
  page: TransactionPage | undefined;
  loading: boolean;
  filters: TxnFilters;
  categories: Category[];
  monthLabel: string;
  onPage(page: number): void;
  onEdit(row: TransactionRow): void;
  onClearFilters(): void;
  onShowAllTime(): void;
}

export function rowName(row: TransactionRow): string {
  return row.description || row.merchant || (row.kind === "Income" ? "Income" : "Expense");
}

/** Consecutive rows sharing a date, in the order given. */
function groupByDate(rows: TransactionRow[]): Array<{ date: string; rows: TransactionRow[] }> {
  const groups: Array<{ date: string; rows: TransactionRow[] }> = [];
  for (const row of rows) {
    const date = row.date.slice(0, 10);
    const last = groups[groups.length - 1];
    if (last && last.date === date) last.rows.push(row);
    else groups.push({ date, rows: [row] });
  }
  return groups;
}

export function TxnList(props: TxnListProps) {
  const { page, loading, filters, categories } = props;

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

  const colorOf = (id: number) => categoryColor(id, categories.find((c) => c.id === id)?.colorHex);
  const total = page.totalItems;
  const first = page.page * page.pageSize + 1;
  const last = Math.min(total, (page.page + 1) * page.pageSize);
  const lastPage = Math.ceil(total / page.pageSize) - 1;
  const grouped = filters.sort === "Date";
  const today = new Date();

  function renderRow(row: TransactionRow) {
    const name = rowName(row);
    const secondary = [
      row.categoryName + (row.type === "Transfer" ? " · transfer" : ""),
      row.description && row.merchant ? row.merchant : null,
      row.loggedBy ? `Added by ${row.loggedBy === "You" ? "you" : row.loggedBy}` : null,
      grouped ? null : formatShortDate(row.date),
    ]
      .filter(Boolean)
      .join(" · ");
    return (
      <ListRow
        key={row.id}
        leading={<Swatch color={colorOf(row.categoryId)} />}
        title={name}
        secondary={secondary}
        trailing={formatMoney(row.kind === "Income" ? row.amountMinor : -row.amountMinor, { sign: true })}
        trailingTone={row.kind === "Income" ? "pos" : "ink"}
        onClick={page!.canEdit ? () => props.onEdit(row) : undefined}
        aria-label={page!.canEdit ? `Edit ${name}` : undefined}
      />
    );
  }

  return (
    <div className={styles.list} aria-busy={loading} style={loading ? { opacity: 0.6 } : undefined}>
      {!page.canEdit && <p className={styles.note}>View-only ledger.</p>}
      {page.items.length === 0 ? (
        <Empty {...props} />
      ) : grouped ? (
        groupByDate(page.items).map((g) => (
          <section key={g.date} className={styles.group}>
            <h2 className={styles.heading}>{formatDayHeading(g.date, today)}</h2>
            {g.rows.map(renderRow)}
          </section>
        ))
      ) : (
        <div className={styles.group}>{page.items.map(renderRow)}</div>
      )}
      {total > 0 && (
        <div className={styles.pager}>
          <Button variant="secondary" size="sm" icon={<ChevronLeft size={16} />} disabled={page.page <= 0} onClick={() => props.onPage(page.page - 1)}>
            Previous
          </Button>
          <span className="num">{`${first}–${last} of ${total}`}</span>
          <Button variant="secondary" size="sm" disabled={page.page >= lastPage} onClick={() => props.onPage(page.page + 1)}>
            Next
            <ChevronRight size={16} aria-hidden="true" />
          </Button>
        </div>
      )}
    </div>
  );
}

function Empty({ filters, monthLabel, onClearFilters, onShowAllTime }: TxnListProps) {
  const kind = emptyKind(filters);
  const title = {
    filtered: "No transactions match",
    month: `No transactions in ${monthLabel.replace(/\s+\d{4}$/, "")}`,
    allTime: "No transactions yet",
    range: "No transactions in this range",
  }[kind];
  const action =
    kind === "filtered" ? (
      <Button variant="ghost" onClick={onClearFilters}>Clear filters</Button>
    ) : kind === "month" || kind === "range" ? (
      <Button variant="ghost" onClick={onShowAllTime}>Show all time</Button>
    ) : undefined;
  return <EmptyState title={title} action={action} />;
}
