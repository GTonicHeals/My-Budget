import { useCallback, useEffect, useId, useRef, useState, type FormEvent } from "react";
import { ApiError } from "../../api/client";
import { useCategories, useSaveTransaction } from "../../api/queries";
import type { BudgetOwner, CategoryKind, SettingsState, TransactionRow } from "../../api/types";
import { Button } from "../../ui/Button";
import field from "../../ui/Field.module.css";
import { todayIso } from "../../ui/dates";
import { formatMoney, normalizeDecimal } from "../../ui/format";
import { Sheet } from "../../ui/Sheet";
import { useToast } from "../../ui/Toast";
import { defaultTarget } from "./ledger";
import { NoteInput } from "./NoteInput";
import { bumpNote } from "./notes";
import styles from "./TransactionSheet.module.css";

interface Props {
  open: boolean;
  editing: TransactionRow | null;
  ledger: BudgetOwner | undefined;
  settings: SettingsState | undefined;
  onClose(): void;
  /** Offered when editing; the caller confirms and deletes. */
  onDelete?(row: TransactionRow): void;
}

export function TransactionSheet({ open, editing, ledger, settings, onClose, onDelete }: Props) {
  const suggestionsOpen = useRef(false);
  return (
    <Sheet
      open={open}
      onClose={onClose}
      title={editing ? "Edit transaction" : "Add transaction"}
      onEscapeKeyDown={(e) => {
        // First Escape only dismisses the note suggestions.
        if (suggestionsOpen.current) e.preventDefault();
      }}
    >
      {/* Mounted only while open, so every open starts from fresh initial state. */}
      <TransactionForm
        editing={editing}
        ledger={ledger}
        settings={settings}
        onClose={onClose}
        onDelete={onDelete}
        suggestionsOpen={suggestionsOpen}
      />
    </Sheet>
  );
}

function TransactionForm({
  editing,
  ledger,
  settings,
  onClose,
  onDelete,
  suggestionsOpen,
}: Omit<Props, "open"> & { suggestionsOpen: { current: boolean } }) {
  const toast = useToast();
  const save = useSaveTransaction();
  const uid = useId();
  const saving = useRef(false);
  const jointBudgets = settings?.jointBudgets ?? [];

  const [target, setTarget] = useState<string | null>(() =>
    settings?.joint
      ? null
      : defaultTarget({
      editing: !!editing,
      ledger,
      jointBudgets,
      defaultTxnOwnerId: settings?.defaultTransactionBudgetOwnerId ?? null,
    }),
  );
  const [kind, setKind] = useState<CategoryKind>(editing?.kind ?? "Expense");
  const [chosenCategory, setChosenCategory] = useState<number | null>(editing?.categoryId ?? null);
  const [amount, setAmount] = useState(editing ? String(editing.amountMinor / 100) : "");
  const [date, setDate] = useState(editing?.date.slice(0, 10) ?? todayIso());
  const [note, setNote] = useState(editing?.description ?? "");
  const [busy, setBusy] = useState(false);

  const categories = useCategories(target);
  const options: Array<{ id: number; label: string }> = (categories.data ?? [])
    .filter((c) => c.kind === kind)
    .map((c) => ({ id: c.id, label: kind === "Expense" ? `${c.group} · ${c.name}` : c.name }));
  // A category that is no longer pickable (archived, or a Transfer's) stays selected while editing.
  if (editing && kind === editing.kind && !options.some((o) => o.id === editing.categoryId)) {
    options.unshift({ id: editing.categoryId, label: editing.categoryName });
  }
  const categoryId = options.some((o) => o.id === chosenCategory) ? chosenCategory : (options[0]?.id ?? null);

  // The ref outlives the form; a close with suggestions open must not leave it stuck true.
  useEffect(
    () => () => {
      suggestionsOpen.current = false;
    },
    [suggestionsOpen],
  );

  const onSuggestionsOpenChange = useCallback(
    (o: boolean) => {
      suggestionsOpen.current = o;
    },
    [suggestionsOpen],
  );

  const targetOwner = target ? (jointBudgets.find((j) => j.ownerId === target) ?? ledger) : undefined;
  const budgetOptions = [...jointBudgets];
  if (targetOwner && !budgetOptions.some((j) => j.ownerId === targetOwner.ownerId)) budgetOptions.push(targetOwner);
  const showBudget = !settings?.joint && (jointBudgets.length > 0 || target !== null);
  const noOptionsText = categories.isError
    ? "Couldn't load categories."
    : categories.isPending
      ? "Loading categories…"
      : `No ${kind.toLowerCase()} categories in this budget yet`;

  async function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (saving.current) return;
    const value = Number(amount);
    if (amount.trim() === "" || !Number.isFinite(value) || value <= 0) {
      toast.error("Enter a positive amount.");
      return;
    }
    if (categoryId === null) {
      toast.error("Pick a category.");
      return;
    }
    saving.current = true;
    setBusy(true);
    const description = note.trim() || null;
    try {
      await save.mutateAsync({
        id: editing?.id ?? null,
        input: {
          amount: value,
          categoryId,
          date,
          description,
          merchant: editing ? editing.merchant : null,
          ownerId: target,
        },
      });
      if (description) bumpNote(description);
      onClose();
      toast.success(
        editing
          ? "Saved changes"
          : `Added ${formatMoney(Math.round(value * 100))}${targetOwner ? ` to ${targetOwner.label}’s budget` : ""}`,
      );
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status !== 401) toast.error(err.userMessage);
      } else {
        console.error("Failed to save transaction", err);
        toast.error("Something went wrong. Please try again.");
      }
    } finally {
      saving.current = false;
      setBusy(false);
    }
  }

  return (
    <form className={styles.form} onSubmit={onSubmit} noValidate>
      {showBudget && (
        <div className={field.field}>
          <label className={field.label} htmlFor={`${uid}-budget`}>
            Budget
          </label>
          <select
            id={`${uid}-budget`}
            className={field.control}
            value={target ?? ""}
            disabled={!!editing}
            onChange={(e) => {
              setTarget(e.target.value || null);
              setChosenCategory(null);
            }}
          >
            <option value="">Mine</option>
            {budgetOptions.map((j) => (
              <option key={j.ownerId} value={j.ownerId}>
                {`${j.label}’s budget (joint)`}
              </option>
            ))}
          </select>
          {target !== null && <p className={field.hint}>Counts toward their budget.</p>}
        </div>
      )}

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
              onClick={() => {
                setKind(k);
                setChosenCategory(null);
              }}
            >
              {k}
            </button>
          ))}
        </div>
      </div>

      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-amount`}>
          Amount
        </label>
        <div className={styles.amountWrap}>
          <span className={styles.prefix} aria-hidden="true">
            $
          </span>
          <input
            id={`${uid}-amount`}
            className={`${field.control} ${styles.amount}`}
            type="text"
            inputMode="decimal"
            autoComplete="off"
            placeholder="0.00"
            autoFocus
            value={amount}
            onChange={(e) => setAmount(normalizeDecimal(e.target.value))}
          />
        </div>
      </div>

      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-category`}>
          Category
        </label>
        <select
          id={`${uid}-category`}
          className={field.control}
          value={categoryId ?? ""}
          onChange={(e) => setChosenCategory(Number(e.target.value))}
        >
          {options.length === 0 ? (
            <option value="" disabled>
              {noOptionsText}
            </option>
          ) : (
            options.map((o) => (
              <option key={o.id} value={o.id}>
                {o.label}
              </option>
            ))
          )}
        </select>
        {editing?.type === "Transfer" && (
          <p className={field.hint}>
            This entry mirrors a savings or debt movement. Editing it here doesn't change that balance.
          </p>
        )}
      </div>

      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-date`}>
          Date
        </label>
        <input
          id={`${uid}-date`}
          className={field.control}
          type="date"
          value={date}
          onChange={(e) => setDate(e.target.value)}
        />
      </div>

      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-note`}>
          Note (optional)
        </label>
        <NoteInput
          id={`${uid}-note`}
          value={note}
          onChange={setNote}
          onSuggestionsOpenChange={onSuggestionsOpenChange}
        />
      </div>

      <div className={field.actions}>
        {editing && onDelete ? (
          <Button variant="danger" className={styles.del} onClick={() => onDelete(editing)}>
            Delete
          </Button>
        ) : null}
        <button type="button" className={field.ghost} onClick={onClose}>
          Cancel
        </button>
        <button type="submit" className={field.primary} disabled={busy}>
          {editing ? "Save changes" : "Add transaction"}
        </button>
      </div>
    </form>
  );
}
