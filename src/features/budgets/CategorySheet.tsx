import { useId, useRef, useState, type FormEvent } from "react";
import { ApiError } from "../../api/client";
import { useCreateCategory, useSetCategoryGroup, useUpdateCategory } from "../../api/queries";
import type { BudgetGroup, CategoryAdmin, CategoryKind } from "../../api/types";
import { Button } from "../../ui/Button";
import field from "../../ui/Field.module.css";
import { Sheet } from "../../ui/Sheet";
import { useToast } from "../../ui/Toast";
import { GROUP_ORDER, SWATCHES, swatchesFor } from "./categories";
import styles from "./CategorySheet.module.css";

interface Props {
  open: boolean;
  editing: CategoryAdmin | null;
  onClose(): void;
  onArchive?(c: CategoryAdmin): void;
}

export function CategorySheet({ open, editing, onClose, onArchive }: Props) {
  return (
    <Sheet open={open} onClose={onClose} title={editing ? "Edit category" : "New category"}>
      {/* Mounted only while open, so every open starts from fresh initial state. */}
      <CategoryForm editing={editing} onClose={onClose} onArchive={onArchive} />
    </Sheet>
  );
}

function CategoryForm({ editing, onClose, onArchive }: Omit<Props, "open">) {
  const toast = useToast();
  const create = useCreateCategory();
  const update = useUpdateCategory();
  const setGroupMut = useSetCategoryGroup();
  const uid = useId();
  const saving = useRef(false);

  const [name, setName] = useState(editing?.name ?? "");
  const [kind, setKind] = useState<CategoryKind>("Expense");
  const [group, setGroup] = useState<BudgetGroup>(editing?.group ?? "Essentials");
  const swatches = swatchesFor(editing?.colorHex ?? null);
  const [color, setColor] = useState(
    editing?.colorHex && swatches.includes(editing.colorHex) ? editing.colorHex : SWATCHES[0],
  );
  const [weekly, setWeekly] = useState(editing?.showWeekly ?? false);
  const [busy, setBusy] = useState(false);

  const showWeekly = (editing ? editing.kind : kind) === "Expense";

  async function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (saving.current) return;
    const trimmed = name.trim();
    if (!trimmed) {
      toast.error("Enter a name.");
      return;
    }
    saving.current = true;
    setBusy(true);
    try {
      if (editing) {
        await update.mutateAsync({
          id: editing.id,
          input: { name: trimmed, colorHex: color, showWeekly: showWeekly && weekly },
        });
        if (group !== editing.group && editing.kind === "Expense") {
          await setGroupMut.mutateAsync({ id: editing.id, group });
        }
        onClose();
        toast.success("Saved changes");
      } else {
        await create.mutateAsync({
          name: trimmed,
          kind,
          group,
          colorHex: color,
          showWeekly: kind === "Expense" && weekly,
        });
        onClose();
        toast.success(`Created ${trimmed}`);
      }
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status !== 401) toast.error(err.userMessage);
      } else {
        console.error("Failed to save category", err);
        toast.error("Something went wrong. Please try again.");
      }
    } finally {
      saving.current = false;
      setBusy(false);
    }
  }

  return (
    <form className={styles.form} onSubmit={onSubmit} noValidate>
      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-name`}>
          Name
        </label>
        <input
          id={`${uid}-name`}
          className={field.control}
          value={name}
          maxLength={50}
          placeholder="e.g. Groceries"
          autoComplete="off"
          spellCheck={false}
          autoFocus
          onChange={(e) => setName(e.target.value)}
        />
      </div>

      {!editing && (
        <div className={field.field}>
          <span className={field.label} id={`${uid}-type`}>
            Type
          </span>
          <div className={field.seg} role="group" aria-labelledby={`${uid}-type`}>
            {(["Expense", "Income"] as const).map((k) => (
              <button
                key={k}
                type="button"
                className={`${field.segBtn} ${kind === k ? field.segOn : ""}`}
                aria-pressed={kind === k}
                onClick={() => setKind(k)}
              >
                {k}
              </button>
            ))}
          </div>
        </div>
      )}

      {(editing ? editing.kind : kind) === "Expense" && (
        <div className={field.field}>
          <span className={field.label} id={`${uid}-group`}>
            Group
          </span>
          <div className={field.seg} role="group" aria-labelledby={`${uid}-group`}>
            {GROUP_ORDER.map((g) => (
              <button
                key={g}
                type="button"
                className={`${field.segBtn} ${group === g ? field.segOn : ""}`}
                aria-pressed={group === g}
                onClick={() => setGroup(g)}
              >
                {g}
              </button>
            ))}
          </div>
        </div>
      )}

      <div className={field.field}>
        <span className={field.label} id={`${uid}-colour`}>
          Colour
        </span>
        <div className={styles.swatches} role="group" aria-labelledby={`${uid}-colour`}>
          {swatches.map((hex) => (
            <button
              key={hex}
              type="button"
              className={styles.swatchHit}
              aria-label={`Colour ${hex}`}
              aria-pressed={color === hex}
              onClick={() => setColor(hex)}
            >
              <span className={styles.swatch} style={{ background: hex }} aria-hidden="true" />
            </button>
          ))}
        </div>
      </div>

      {showWeekly && (
        <div className={field.field}>
          <div className={styles.weekly}>
            <button
              type="button"
              role="switch"
              aria-checked={weekly}
              aria-labelledby={`${uid}-weekly`}
              className={styles.switchHit}
              onClick={() => setWeekly((w) => !w)}
            >
              <span className={styles.track} aria-hidden="true">
                <span className={styles.thumb} />
              </span>
            </button>
            <span className={field.label} id={`${uid}-weekly`}>
              Show weekly
            </span>
          </div>
        </div>
      )}

      <div className={field.actions}>
        {editing && onArchive && (
          <Button variant="danger" className={styles.archive} onClick={() => onArchive(editing)}>
            Archive
          </Button>
        )}
        <button type="button" className={field.ghost} onClick={onClose}>
          Cancel
        </button>
        <button type="submit" className={field.primary} disabled={busy}>
          {editing ? "Save changes" : "Create category"}
        </button>
      </div>
    </form>
  );
}
