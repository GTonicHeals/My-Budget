import { Plus } from "lucide-react";
import { useEffect, useState } from "react";
import { useSearchParams } from "react-router";
import { ApiError, isAuthRedirect } from "../../../api/client";
import { useCategories, useDeleteRecurring, useRecurring, useToggleRecurring } from "../../../api/queries";
import type { RecurringItem } from "../../../api/types";
import { Button } from "../../../ui/Button";
import { ConfirmDialog } from "../../../ui/ConfirmDialog";
import { formatShortDate } from "../../../ui/dates";
import { formatMoney } from "../../../ui/format";
import { EmptyState } from "../../../ui/EmptyState";
import { Section } from "../../../ui/Section";
import { StatRow } from "../../../ui/Stat";
import { useToast } from "../../../ui/Toast";
import { RecurringSheet } from "./RecurringSheet";
import { RecurringList } from "./RecurringList";
import { recurringKpis } from "./recurring";
import styles from "./Recurring.module.css";

const GENERIC_ERROR = "Something went wrong. Please try again.";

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
        <Button variant="secondary" size="sm" onClick={() => void q.refetch()}>
          Retry
        </Button>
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
  const colorOf = (id: number) => categories.data?.find((c) => c.id === id)?.colorHex;

  return (
    <div className={styles.stack}>
      {items.length > 0 && (
        <StatRow
          label="Recurring totals"
          stats={[
            { label: "Inflow", value: formatMoney(k.inflowMinor, { cents: "auto" }), tone: k.inflowMinor > 0 ? "pos" : undefined },
            { label: "Outflow", value: formatMoney(k.outflowMinor, { cents: "auto" }) },
            { label: "Active", value: String(k.activeCount) },
            { label: "Next due", value: k.nextDue ? formatShortDate(k.nextDue) : "—" },
          ]}
        />
      )}
      <Section
        title="Scheduled"
        count={items.length > 0 ? items.length : undefined}
        action={
          <Button variant="secondary" size="sm" icon={<Plus size={16} />} aria-label="Add recurring item" onClick={() => setSheet({ editing: null })}>
            Add
          </Button>
        }
      >
        {items.length === 0 ? (
          <EmptyState title="Nothing scheduled" />
        ) : (
          <RecurringList
            items={items}
            colorOf={colorOf}
            onEdit={(item) => setSheet({ editing: item })}
            onToggle={(item, isActive) => void onToggle(item, isActive)}
          />
        )}
      </Section>
      <RecurringSheet
        open={sheet !== null}
        editing={sheet?.editing ?? null}
        state={q.data}
        categories={categories.data ?? []}
        onClose={() => setSheet(null)}
        onDelete={(item) => {
          setSheet(null);
          setToDelete(item);
        }}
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
