import { Lock, Plus } from "lucide-react";
import { useRef, useState } from "react";
import { isAuthRedirect } from "../../api/client";
import type { VaultEntry } from "../../api/types";
import { useDeleteVaultEntry, useVault } from "../../api/vaultQueries";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { showMutationError } from "../../ui/mutationError";
import { SearchField, usePageQuery } from "../../ui/SearchField";
import { useToast } from "../../ui/Toast";
import { deleteVaultMessage, filterVault, type VaultField } from "./vault";
import { VaultCard, type VaultAction } from "./VaultCard";
import { VaultSheet, type VaultSheetMode } from "./VaultSheet";
import styles from "./VaultPage.module.css";

export function VaultPage() {
  const [q, setQ] = usePageQuery();
  const vault = useVault();
  const del = useDeleteVaultEntry();
  const toast = useToast();
  const busy = useRef(false);

  // Revealed ids live only in this page's state, so leaving the page masks everything again.
  const [revealed, setRevealed] = useState<Set<number>>(() => new Set());
  const [sheet, setSheet] = useState<VaultSheetMode | null>(null);
  const [confirm, setConfirm] = useState<VaultEntry | null>(null);
  // Keep the last confirm so the dialog copy doesn't flip while it closes.
  const lastConfirm = useRef<VaultEntry | null>(null);
  if (confirm) lastConfirm.current = confirm;
  const shown = confirm ?? lastConfirm.current;
  const [confirming, setConfirming] = useState(false);

  const entries = vault.data;
  const failed = vault.isError && !isAuthRedirect(vault.error) && !entries;

  function toggleReveal(id: number) {
    setRevealed((prev) => {
      const next = new Set(prev);
      if (next.has(id)) next.delete(id);
      else next.add(id);
      return next;
    });
  }

  async function onCopy(entry: VaultEntry, f: VaultField) {
    const value = entry[f] ?? "";
    if (!value) return;
    try {
      await navigator.clipboard.writeText(value);
      toast.success("Copied to clipboard");
    } catch {
      // Never log here: the failure context would carry the secret.
      toast.error("Couldn't access the clipboard.");
    }
  }

  function onAction(a: VaultAction, entry: VaultEntry) {
    if (a === "edit") setSheet({ kind: "edit", entry });
    else setConfirm(entry);
  }

  async function onConfirm() {
    if (!confirm || busy.current) return;
    busy.current = true;
    setConfirming(true);
    try {
      await del.mutateAsync(confirm.id);
      toast.success("Deleted");
    } catch (err) {
      showMutationError(toast, err, "delete the vault entry");
    } finally {
      busy.current = false;
      setConfirming(false);
      setConfirm(null);
    }
  }

  const visible = entries ? filterVault(entries, q) : [];
  const addButton = (
    <button type="button" className={`${styles.btn} ${styles.primary} pm-tap`} onClick={() => setSheet({ kind: "add" })}>
      <Plus size={16} aria-hidden="true" /> Add account
    </button>
  );

  return (
    <div className={styles.page}>
      <div className={styles.head}>
        <h1 className={styles.heading}>Vault</h1>
        <p className={styles.sub}>
          <Lock size={14} aria-hidden="true" /> Encrypted at rest
        </p>
      </div>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your vault.</p>
          <button type="button" className={`${styles.retry} pm-tap`} onClick={() => void vault.refetch()}>
            Retry
          </button>
        </div>
      ) : !entries ? (
        <div className={styles.grid} aria-busy="true">
          <div className={styles.skeleton} aria-hidden="true" />
          <div className={styles.skeleton} aria-hidden="true" />
          <div className={styles.skeleton} aria-hidden="true" />
        </div>
      ) : (
        <>
          <div className={styles.toolbar}>
            {addButton}
            <SearchField label="Search vault" value={q} onChange={setQ} />
          </div>
          {entries.length === 0 ? (
            <div className={styles.empty}>
              <p>Your vault is empty — add an account to keep its details encrypted and handy.</p>
              {addButton}
            </div>
          ) : visible.length === 0 ? (
            <div className={styles.empty}>
              <p>No entry matches "{q}".</p>
            </div>
          ) : (
            <div className={styles.grid}>
              {visible.map((e) => (
                <VaultCard
                  key={e.id}
                  entry={e}
                  revealed={revealed.has(e.id)}
                  onToggleReveal={toggleReveal}
                  onCopy={(entry, f) => void onCopy(entry, f)}
                  onAction={onAction}
                />
              ))}
            </div>
          )}
        </>
      )}
      <VaultSheet mode={sheet} onClose={() => setSheet(null)} />
      <ConfirmDialog
        open={confirm !== null}
        title="Delete entry"
        message={shown ? deleteVaultMessage(shown) : ""}
        confirmLabel="Delete"
        danger
        busy={confirming}
        onConfirm={() => void onConfirm()}
        onCancel={() => setConfirm(null)}
      />
    </div>
  );
}
