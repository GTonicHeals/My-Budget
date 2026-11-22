import { useId, useRef, useState, type FormEvent } from "react";
import type { VaultEntry, VaultInput } from "../../api/types";
import { useSaveVaultEntry } from "../../api/vaultQueries";
import field from "../../ui/Field.module.css";
import { showMutationError } from "../../ui/mutationError";
import { Sheet } from "../../ui/Sheet";
import { useToast } from "../../ui/Toast";
import styles from "../goals/GoalSheet.module.css";

export type VaultSheetMode = { kind: "add" } | { kind: "edit"; entry: VaultEntry };

interface Props {
  mode: VaultSheetMode | null;
  onClose(): void;
}

export function VaultSheet({ mode, onClose }: Props) {
  return (
    <Sheet open={mode !== null} onClose={onClose} title={mode?.kind === "edit" ? "Edit account" : "Add account"}>
      {/* Mounted only while open, so typed secrets are discarded on close and every open starts fresh. */}
      {mode && <VaultForm mode={mode} onClose={onClose} />}
    </Sheet>
  );
}

function VaultForm({ mode, onClose }: { mode: VaultSheetMode; onClose(): void }) {
  const toast = useToast();
  const save = useSaveVaultEntry();
  const uid = useId();
  const saving = useRef(false);
  const entry = mode.kind === "edit" ? mode.entry : null;

  const [provider, setProvider] = useState(entry?.provider ?? "");
  const [label, setLabel] = useState(entry?.label ?? "");
  const [accountNumber, setAccountNumber] = useState(entry?.accountNumber ?? "");
  const [contractNumber, setContractNumber] = useState(entry?.contractNumber ?? "");
  const [notes, setNotes] = useState(entry?.notes ?? "");
  const [busy, setBusy] = useState(false);

  async function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (saving.current) return;
    if (!provider.trim() || !label.trim() || !accountNumber.trim()) {
      toast.error("Provider, label, and account number are required.");
      return;
    }
    // Secrets are sent exactly as typed; only the provider and label are trimmed.
    const input: VaultInput = {
      provider: provider.trim(),
      label: label.trim(),
      accountNumber,
      contractNumber: contractNumber || null,
      notes: notes || null,
    };

    saving.current = true;
    setBusy(true);
    try {
      await save.mutateAsync({ id: entry ? entry.id : null, input });
      onClose();
      toast.success(entry ? "Saved" : `Added ${input.label}`);
    } catch (err) {
      showMutationError(toast, err, "save the vault entry");
    } finally {
      saving.current = false;
      setBusy(false);
    }
  }

  const text = { type: "text", autoComplete: "off", spellCheck: false } as const;

  return (
    <form className={styles.form} onSubmit={onSubmit} noValidate>
      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-provider`}>
          Provider
        </label>
        <input
          id={`${uid}-provider`}
          className={field.control}
          {...text}
          value={provider}
          placeholder="e.g. Hydro-Québec"
          autoFocus
          onChange={(e) => setProvider(e.target.value)}
        />
      </div>
      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-label`}>
          Label
        </label>
        <input
          id={`${uid}-label`}
          className={field.control}
          {...text}
          value={label}
          placeholder="e.g. Home account"
          onChange={(e) => setLabel(e.target.value)}
        />
      </div>
      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-account`}>
          Account number
        </label>
        <input
          id={`${uid}-account`}
          className={field.control}
          {...text}
          value={accountNumber}
          onChange={(e) => setAccountNumber(e.target.value)}
        />
      </div>
      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-contract`}>
          Contract number <span className={field.hint}>(optional)</span>
        </label>
        <input
          id={`${uid}-contract`}
          className={field.control}
          {...text}
          value={contractNumber}
          onChange={(e) => setContractNumber(e.target.value)}
        />
      </div>
      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-notes`}>
          Notes <span className={field.hint}>(optional)</span>
        </label>
        <textarea
          id={`${uid}-notes`}
          className={field.textarea}
          rows={3}
          autoComplete="off"
          spellCheck={false}
          value={notes}
          onChange={(e) => setNotes(e.target.value)}
        />
      </div>
      <div className={field.actions}>
        <button type="button" className={field.ghost} onClick={onClose}>
          Cancel
        </button>
        <button type="submit" className={field.primary} disabled={busy}>
          {entry ? "Save changes" : "Add account"}
        </button>
      </div>
    </form>
  );
}
