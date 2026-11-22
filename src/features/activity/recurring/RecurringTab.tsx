import { Plus, Repeat } from "lucide-react";
import { useEffect, useState } from "react";
import { useSearchParams } from "react-router";
import { ApiError, isAuthRedirect } from "../../../api/client";
import { useCategories, useDeleteRecurring, useRecurring, useToggleRecurring } from "../../../api/queries";
import type { RecurringItem } from "../../../api/types";
import { ConfirmDialog } from "../../../ui/ConfirmDialog";
import { formatShortDate } from "../../../ui/dates";
import { formatMoney } from "../../../ui/format";
import { useToast } from "../../../ui/Toast";
import { RecurringSheet } from "./RecurringSheet";
import { RecurringList } from "./RecurringList";
import { recurringKpis, relativeDue } from "./recurring";
import styles from "./Recurring.module.css";

const GENERIC_ERROR = "Something went wrong. Please try again.";

function Stat({ label, value, meta }: { label: string; value: string; meta: string }) {
  return (
    <div className={styles.stat}>
      <span className={styles.statLabel}>{label}</span>
      <strong className={styles.statValue}>{value}</strong>
      <span className={styles.statMeta}>{meta}</span>
    </div>
  );
}

export function RecurringTab() {
  const q = useRecurring();
  const toast = useToast();
  const toggle = useToggleRecurring();
  const del = useDeleteRecurring();
  const categories = useCategories(null);
  const [toDelete, setToDelete] = useState<RecurringItem | null>(null);
  const [sheet, setSheet] = useState<{ editing: RecurringItem | null } | null>(null);
  const [params, setParams] = useSearchParams();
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

  function fail(err: unknown, what: string) {
    if (err instanceof ApiError) {
      if (err.status !== 401) toast.error(err.userMessage);
    } else {
      console.error(what, err);
      toast.error(GENERIC_ERROR);
    }
  }

  async function onToggle(item: RecurringItem, isActive: boolean) {
    try {
      await toggle.mutateAsync({ id: item.id, isActive });
    } catch (err) {
      fail(err, "Failed to toggle recurring item");
    }
  }

  async function confirmDelete() {
    if (!toDelete || del.isPending) return;
    try {
      await del.mutateAsync(toDelete.id);
      setToDelete(null);
      toast.success("Recurring item removed");
    } catch (err) {
      fail(err, "Failed to delete recurring item");
    }
  }

  if (q.isError && !isAuthRedirect(q.error)) {
    return (
      <div className={styles.error} role="alert">
        <p>Couldn't load recurring items.</p>
        <button type="button" className={styles.retry} onClick={() => void q.refetch()}>
          Retry
        </button>
      </div>
    );
  }
  if (!q.data) {
    return (
      <div className={styles.stack} aria-busy="true" data-testid="recurring-skeleton">
        <div className={styles.skeletonKpis} />
        <div className={styles.skeletonList} />
      </div>
    );
  }

  const items = q.data.items;
  const k = recurringKpis(items);
  const rel = k.nextDue ? (relativeDue(k.nextDue, new Date()) ?? "upcoming") : "nothing scheduled";

  return (
    <div className={styles.stack}>
      <div className={styles.kpis}>
        <Stat label="Monthly inflow" value={formatMoney(k.inflowMinor)} meta="scheduled income" />
        <Stat label="Monthly outflow" value={formatMoney(k.outflowMinor)} meta="scheduled expenses" />
        <Stat label="Active" value={String(k.activeCount)} meta={k.activeCount === 1 ? "schedule running" : "schedules running"} />
        <Stat label="Next due" value={k.nextDue ? formatShortDate(k.nextDue) : "—"} meta={rel} />
      </div>
      <div className={styles.bar}>
        <button
          type="button"
          className={styles.add}
          onClick={() => setSheet({ editing: null })}
        >
          <Plus size={16} aria-hidden="true" />
          Add recurring item
        </button>
        <span className={styles.note}>
          <Repeat size={14} aria-hidden="true" />
          Due entries are added automatically
        </span>
      </div>
      <section className={styles.card}>
        <header className={styles.cardHead}>
          <h2>Scheduled</h2>
          {items.length > 0 && <span className={styles.count}>{items.length === 1 ? "1 item" : `${items.length} items`}</span>}
        </header>
        {items.length === 0 ? (
          <p className={styles.empty}>
            Nothing scheduled yet — add a recurring item, like a paycheque or a subscription, and it will post itself to your ledger on time.
          </p>
        ) : (
          <RecurringList
            items={items}
            onEdit={(item) => setSheet({ editing: item })}
            onDelete={setToDelete}
            onToggle={(item, isActive) => void onToggle(item, isActive)}
          />
        )}
      </section>
      <RecurringSheet
        open={sheet !== null}
        editing={sheet?.editing ?? null}
        state={q.data}
        categories={categories.data ?? []}
        onClose={() => setSheet(null)}
      />
      <ConfirmDialog
        open={toDelete !== null}
        title="Remove recurring item?"
        message="Already-posted transactions stay in your ledger."
        confirmLabel="Remove"
        busy={del.isPending}
        onConfirm={() => void confirmDelete()}
        onCancel={() => setToDelete(null)}
      />
    </div>
  );
}
