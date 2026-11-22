import { Archive, ChevronRight, Pencil, Plus } from "lucide-react";
import { useState } from "react";
import { ApiError, isAuthRedirect } from "../../api/client";
import { useAllCategories, useArchiveCategory, useRestoreCategory, useSetCategoryGroup } from "../../api/queries";
import type { BudgetGroup, CategoryAdmin } from "../../api/types";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { useToast } from "../../ui/Toast";
import { boardModel, GROUP_ORDER, GROUP_SWATCH } from "./categories";
import styles from "./CategoriesTab.module.css";
import { CategorySheet } from "./CategorySheet";

const GENERIC_ERROR = "Something went wrong. Please try again.";

interface Props {
  search: string;
  newOpen: boolean;
  onNewClose(): void;
}

export function CategoriesTab({ search, newOpen, onNewClose }: Props) {
  const toast = useToast();
  const q = useAllCategories();
  const setGroup = useSetCategoryGroup();
  const archive = useArchiveCategory();
  const restore = useRestoreCategory();

  const [newLocal, setNewLocal] = useState(false);
  const [editing, setEditing] = useState<CategoryAdmin | null>(null);
  const [confirming, setConfirming] = useState<CategoryAdmin | null>(null);
  const [archivedOpen, setArchivedOpen] = useState(false);

  function fail(err: unknown, what: string) {
    if (err instanceof ApiError) {
      if (err.status !== 401) toast.error(err.userMessage);
    } else {
      console.error(what, err);
      toast.error(GENERIC_ERROR);
    }
  }

  async function move(c: CategoryAdmin, group: BudgetGroup) {
    if (group === c.group) return;
    try {
      await setGroup.mutateAsync({ id: c.id, group });
      toast.success(`${c.name} → ${group}`);
    } catch (err) {
      fail(err, "Failed to move category");
    }
  }

  async function doArchive() {
    const c = confirming;
    if (!c || archive.isPending) return;
    try {
      await archive.mutateAsync(c.id);
      setConfirming(null);
      toast.success(`Archived ${c.name}`);
    } catch (err) {
      setConfirming(null);
      fail(err, "Failed to archive category");
    }
  }

  async function doRestore(c: CategoryAdmin) {
    try {
      await restore.mutateAsync(c.id);
      toast.success(`Restored ${c.name}`);
    } catch (err) {
      fail(err, "Failed to restore category");
    }
  }

  if (q.isPending || (q.isError && isAuthRedirect(q.error))) {
    return (
      <div className={styles.stack} aria-busy="true">
        <div className={styles.skeleton} />
      </div>
    );
  }
  if (q.isError) {
    return (
      <div className={styles.error} role="alert">
        <p>Couldn't load categories.</p>
        <button type="button" className={styles.retry} onClick={() => void q.refetch()}>
          Retry
        </button>
      </div>
    );
  }

  const board = boardModel(q.data, search);
  const filtered = search.trim() !== "";

  function card(c: CategoryAdmin, withMove: boolean) {
    return (
      <div key={c.id} className={styles.card}>
        <span className={styles.dot} style={{ background: c.colorHex ?? "var(--ink-2)" }} aria-hidden="true" />
        <span className={styles.name} title={c.name}>
          {c.name}
        </span>
        {withMove && (
          <select
            className={styles.move}
            aria-label={`Move ${c.name} to another group`}
            value={c.group}
            onChange={(e) => void move(c, e.target.value as BudgetGroup)}
          >
            {GROUP_ORDER.map((g) => (
              <option key={g} value={g}>
                {g}
              </option>
            ))}
          </select>
        )}
        <button type="button" className={styles.icon} aria-label={`Edit ${c.name}`} onClick={() => setEditing(c)}>
          <Pencil size={16} aria-hidden="true" />
        </button>
        <button type="button" className={styles.icon} aria-label={`Archive ${c.name}`} onClick={() => setConfirming(c)}>
          <Archive size={16} aria-hidden="true" />
        </button>
      </div>
    );
  }

  return (
    <div className={styles.stack}>
      <div className={styles.bar}>
        <ul className={styles.legend} aria-label="Groups">
          {board.groups.map((g) => (
            <li key={g.group}>
              <span className={styles.swatch} style={{ background: GROUP_SWATCH[g.group] }} aria-hidden="true" />
              <span>{g.group}</span>
              <b>{g.all.length}</b>
            </li>
          ))}
        </ul>
        <button type="button" className={styles.primary} onClick={() => setNewLocal(true)}>
          <Plus size={16} aria-hidden="true" />
          New category
        </button>
      </div>

      <div className={styles.board}>
        {board.groups.map((g) => (
          <section key={g.group} className={styles.tray} aria-labelledby={`tray-${g.group}`}>
            <div className={styles.trayHead}>
              <span className={styles.swatch} style={{ background: GROUP_SWATCH[g.group] }} aria-hidden="true" />
              <h3 id={`tray-${g.group}`} className={styles.trayTitle}>
                {g.group}
              </h3>
              <span className={styles.count}>{g.all.length}</span>
            </div>
            <div className={styles.cards}>
              {g.shown.map((c) => card(c, true))}
              {g.shown.length === 0 && (
                <p className={styles.empty}>{g.all.length > 0 ? "No match" : "No categories in this group yet"}</p>
              )}
            </div>
          </section>
        ))}
      </div>

      <section className={styles.income} aria-labelledby="tray-income">
        <h3 id="tray-income" className={styles.trayTitle}>
          Income
        </h3>
        <p className={styles.hint}>Money in counts as income — no group needed</p>
        <div className={styles.incomeCards}>{board.income.shown.map((c) => card(c, false))}</div>
        {board.income.shown.length === 0 && (
          <p className={styles.empty}>
            {filtered || board.income.all.length > 0
              ? "No income category matches."
              : 'No income categories yet — add one with "New category".'}
          </p>
        )}
      </section>

      {board.archived.length > 0 && (
        <section className={styles.drawer}>
          <button
            type="button"
            className={styles.drawerToggle}
            aria-expanded={archivedOpen}
            onClick={() => setArchivedOpen((o) => !o)}
          >
            <ChevronRight size={16} className={`${styles.chev} ${archivedOpen ? styles.chevOpen : ""}`} aria-hidden="true" />
            Archived <span className={styles.count}>{board.archived.length}</span>
          </button>
          {archivedOpen &&
            board.archived.map((c) => (
              <div key={c.id} className={styles.archivedRow}>
                <span className={styles.dot} style={{ background: c.colorHex ?? "var(--ink-2)" }} aria-hidden="true" />
                <span className={styles.name}>{c.name}</span>
                <button
                  type="button"
                  className={styles.restore}
                  aria-label={`Restore ${c.name}`}
                  disabled={restore.isPending}
                  onClick={() => void doRestore(c)}
                >
                  Restore
                </button>
              </div>
            ))}
        </section>
      )}

      <CategorySheet
        open={newOpen || newLocal || editing !== null}
        editing={editing}
        onClose={() => {
          setEditing(null);
          setNewLocal(false);
          onNewClose();
        }}
      />
      <ConfirmDialog
        open={confirming !== null}
        title={`Archive “${confirming?.name ?? ""}”?`}
        message="It's hidden from pickers and the board, but its history is kept and you can restore it anytime."
        confirmLabel="Archive"
        busy={archive.isPending}
        onConfirm={() => void doArchive()}
        onCancel={() => setConfirming(null)}
      />
    </div>
  );
}
