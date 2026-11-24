import { ChevronRight, Plus } from "lucide-react";
import { useState } from "react";
import { ApiError, isAuthRedirect } from "../../api/client";
import { useAllCategories, useArchiveCategory, useRestoreCategory } from "../../api/queries";
import type { CategoryAdmin } from "../../api/types";
import { Button } from "../../ui/Button";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { ListRow, Swatch } from "../../ui/ListRow";
import { Section } from "../../ui/Section";
import { categoryColor } from "../../ui/series";
import { useToast } from "../../ui/Toast";
import { boardModel } from "./categories";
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
  const sections = [
    ...board.groups.map((g) => ({ title: g.group as string, all: g.all, shown: g.shown })),
    { title: "Income", all: board.income.all, shown: board.income.shown },
  ].filter((g) => g.shown.length > 0);

  return (
    <div className={styles.stack}>
      <div className={styles.bar}>
        <Button variant="secondary" size="sm" icon={<Plus size={16} aria-hidden="true" />} onClick={() => setNewLocal(true)}>
          New category
        </Button>
      </div>

      {sections.map((g) => (
        <Section key={g.title} title={g.title} count={g.all.length}>
          <div className={styles.list}>
            {g.shown.map((c) => (
              <ListRow
                key={c.id}
                leading={<Swatch color={categoryColor(c.id, c.colorHex)} />}
                title={c.name}
                chevron
                onClick={() => setEditing(c)}
              />
            ))}
          </div>
        </Section>
      ))}
      {sections.length === 0 && <p className={styles.empty}>{search.trim() ? "No matches" : "No categories yet"}</p>}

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
                <Swatch color={categoryColor(c.id, c.colorHex)} />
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
        onArchive={(c) => {
          setEditing(null);
          setConfirming(c);
        }}
        onClose={() => {
          setEditing(null);
          setNewLocal(false);
          onNewClose();
        }}
      />
      <ConfirmDialog
        open={confirming !== null}
        title={`Archive “${confirming?.name ?? ""}”?`}
        message="History is kept. You can restore it anytime."
        confirmLabel="Archive"
        busy={archive.isPending}
        onConfirm={() => void doArchive()}
        onCancel={() => setConfirming(null)}
      />
    </div>
  );
}
