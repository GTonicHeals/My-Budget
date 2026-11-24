import { useEffect, useRef, useState } from "react";
import { useSearchParams } from "react-router";
import { ApiError, isAuthRedirect } from "../../api/client";
import { useCategories, useDeleteTransaction, useSettings, useTransactions } from "../../api/queries";
import type { SettingsState, TransactionRow } from "../../api/types";
import { useMonth } from "../../shell/MonthContext";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { formatMediumDate } from "../../ui/dates";
import { formatMoney } from "../../ui/format";
import { useToast } from "../../ui/Toast";
import { effectiveRange, followsMonth, PAGE_SIZE, parseFilters, toTxnQuery, writeFilters, type TxnFilters } from "./filters";
import { LedgerSwitcher } from "./LedgerSwitcher";
import { resolveLedgerOwner } from "./ledger";
import { ingestNotes } from "./notes";
import { Toolbar } from "./Toolbar";
import { TransactionSheet } from "./TransactionSheet";
import { rowName, TxnList } from "./TxnList";
import styles from "./TransactionsTab.module.css";

const GENERIC_ERROR = "Something went wrong. Please try again.";

function LoadError({ onRetry }: { onRetry(): void }) {
  return (
    <div className={styles.error} role="alert">
      <p>Couldn't load transactions.</p>
      <button type="button" className={styles.retry} onClick={onRetry}>
        Retry
      </button>
    </div>
  );
}

export function TransactionsTab() {
  const settingsQ = useSettings();
  if (settingsQ.data) return <Ledger settings={settingsQ.data} />;
  if (settingsQ.isError && !isAuthRedirect(settingsQ.error)) return <LoadError onRetry={() => void settingsQ.refetch()} />;
  return <TxnList page={undefined} loading {...SKELETON_PROPS} />;
}

const SKELETON_PROPS = {
  filters: parseFilters(new URLSearchParams()),
  categories: [],
  monthLabel: "",
  onPage: () => {},
  onEdit: () => {},
  onClearFilters: () => {},
  onShowAllTime: () => {},
};

function Ledger({ settings }: { settings: SettingsState }) {
  const [params, setParams] = useSearchParams();
  const { year, month, label: monthLabel } = useMonth();
  const toast = useToast();
  const del = useDeleteTransaction();
  const deleting = useRef(false);

  const owner = resolveLedgerOwner(settings.owners, params.get("owner"));
  const ownerId = owner && !owner.isSelf ? owner.ownerId : null;
  const filters = parseFilters(params);
  const range = effectiveRange(filters, year, month, new Date());

  const txnQ = useTransactions(toTxnQuery(filters, range, ownerId));
  const categories = useCategories(ownerId).data ?? [];

  const [sheet, setSheet] = useState<{ editing: TransactionRow | null } | null>(null);
  const [toDelete, setToDelete] = useState<TransactionRow | null>(null);

  const update = (patch: Partial<TxnFilters>) => setParams((p) => writeFilters(p, patch), { replace: true });

  const data = txnQ.data;
  const fresh = !txnQ.isPlaceholderData;

  useEffect(() => {
    if (data && fresh) ingestNotes(data.items);
  }, [data, fresh]);

  // Changing the month starts again from the first page (when the list follows the month).
  const prevMonth = useRef(`${year}-${month}`);
  useEffect(() => {
    const key = `${year}-${month}`;
    if (prevMonth.current === key) return;
    prevMonth.current = key;
    if (followsMonth(filters) && filters.page > 0) update({ page: 0 });
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [year, month]);

  // The last row of the last page was removed: step back instead of showing an empty page with a pager.
  useEffect(() => {
    if (data && fresh && data.items.length === 0 && filters.page > 0 && data.totalItems > 0) {
      update({ page: Math.max(0, Math.ceil(data.totalItems / PAGE_SIZE) - 1) });
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [data, fresh, filters.page]);

  // Share revoked (or a stale link): quietly fall back to your own ledger.
  const status = txnQ.error instanceof ApiError ? txnQ.error.status : null;
  useEffect(() => {
    if (status === 403 && ownerId) {
      setParams(
        (p) => {
          const next = new URLSearchParams(p);
          next.delete("owner");
          next.delete("categoryId");
          return next;
        },
        { replace: true },
      );
    }
  }, [status, ownerId, setParams]);

  const addRequested = params.get("add") === "1";
  useEffect(() => {
    if (!addRequested) return;
    setSheet({ editing: null });
    setParams(
      (p) => {
        const next = new URLSearchParams(p);
        next.delete("add");
        return next;
      },
      { replace: true },
    );
  }, [addRequested, setParams]);

  function switchLedger(next: string | null) {
    setParams(
      (p) => {
        const out = writeFilters(p, { categoryId: null });
        if (next) out.set("owner", next);
        else out.delete("owner");
        return out;
      },
      { replace: true },
    );
  }

  const showLedger = settings.owners.length >= 2 && !(settings.joint && settings.owners.every((o) => o.isSelf));

  function resetFilters() {
    setParams(
      (p) => {
        const out = writeFilters(p, { kind: null, categoryId: null, from: "", to: "", range: null });
        out.delete("owner");
        return out;
      },
      { replace: true },
    );
  }

  async function confirmDelete() {
    if (!toDelete || deleting.current) return;
    deleting.current = true;
    try {
      await del.mutateAsync({ id: toDelete.id, ownerId });
      setToDelete(null);
      toast.success("Transaction deleted");
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status !== 401) toast.error(err.userMessage);
      } else {
        console.error("Failed to delete transaction", err);
        toast.error(GENERIC_ERROR);
      }
    } finally {
      deleting.current = false;
    }
  }

  const clearAll = () => update({ search: "", kind: null, categoryId: null, from: "", to: "", range: null });

  const showError = txnQ.isError && !isAuthRedirect(txnQ.error) && !(status === 403 && ownerId);

  return (
    <div className={styles.stack}>
      <Toolbar
        filters={filters}
        categories={categories}
        monthLabel={monthLabel}
        onChange={update}
        onClearAll={clearAll}
        ledgerActive={ownerId !== null}
        onReset={resetFilters}
        ledger={
          showLedger ? <LedgerSwitcher owners={settings.owners} activeOwnerId={ownerId ?? ""} onChange={switchLedger} /> : null
        }
      />
      {showError ? (
        <LoadError onRetry={() => void txnQ.refetch()} />
      ) : (
        <TxnList
          page={data}
          loading={txnQ.isPending || txnQ.isPlaceholderData || isAuthRedirect(txnQ.error) || (status === 403 && ownerId !== null)}
          filters={filters}
          categories={categories}
          monthLabel={monthLabel}
          onPage={(page) => update({ page })}
          onEdit={(row) => setSheet({ editing: row })}
          onClearFilters={clearAll}
          onShowAllTime={() => update({ from: "", to: "", range: "all" })}
        />
      )}
      <TransactionSheet
        open={sheet !== null}
        editing={sheet?.editing ?? null}
        ledger={owner}
        settings={settings}
        onClose={() => setSheet(null)}
        onDelete={(row) => {
          setSheet(null);
          setToDelete(row);
        }}
      />
      <ConfirmDialog
        open={toDelete !== null}
        title="Delete transaction?"
        message={
          ownerId
            ? "This permanently removes it from the joint budget's ledger and can't be undone."
            : "This permanently removes it from your ledger and can't be undone."
        }
        detail={
          toDelete && (
            <div className={styles.detail}>
              <span className={styles.detailName}>{rowName(toDelete)}</span>
              <span>{`${toDelete.categoryName} · ${formatMediumDate(toDelete.date)}`}</span>
              <span className={styles.detailAmount}>
                {formatMoney(toDelete.kind === "Income" ? toDelete.amountMinor : -toDelete.amountMinor, { sign: true })}
              </span>
            </div>
          )
        }
        confirmLabel="Delete transaction"
        busy={del.isPending}
        onConfirm={() => void confirmDelete()}
        onCancel={() => setToDelete(null)}
      />
    </div>
  );
}
