import { useId, useRef, useState, type FormEvent } from "react";
import { ApiError } from "../../../api/client";
import { useSaveRecurring } from "../../../api/queries";
import type { Category, RecurrenceFrequency, RecurringItem, RecurringState } from "../../../api/types";
import { Button } from "../../../ui/Button";
import field from "../../../ui/Field.module.css";
import { todayIso } from "../../../ui/dates";
import { formatMoney, normalizeDecimal } from "../../../ui/format";
import { Sheet } from "../../../ui/Sheet";
import { useToast } from "../../../ui/Toast";
import { FREQ_LABEL } from "./recurring";
import styles from "./RecurringSheet.module.css";

interface Props {
  open: boolean;
  editing: RecurringItem | null;
  state: RecurringState;
  categories: Category[];
  onClose(): void;
  /** Offered when editing; the caller confirms and deletes. */
  onDelete?(item: RecurringItem): void;
}

const FREQUENCIES: RecurrenceFrequency[] = ["Weekly", "BiWeekly", "Monthly", "Annually"];
type AllocKind = "Percent" | "Flat";

export function RecurringSheet({ open, editing, state, categories, onClose, onDelete }: Props) {
  return (
    <Sheet open={open} onClose={onClose} title={editing ? "Edit recurring item" : "Add recurring item"}>
      {/* Mounted only while open, so every open starts from fresh initial state. */}
      <RecurringForm editing={editing} state={state} categories={categories} onClose={onClose} onDelete={onDelete} />
    </Sheet>
  );
}

function RecurringForm({ editing, state, categories, onClose, onDelete }: Omit<Props, "open">) {
  const toast = useToast();
  const save = useSaveRecurring();
  const uid = useId();
  const saving = useRef(false);

  const [categoryId, setCategoryId] = useState(editing ? String(editing.categoryId) : "");
  const [amount, setAmount] = useState(editing ? String(editing.amountMinor / 100) : "");
  const [frequency, setFrequency] = useState<RecurrenceFrequency>(editing?.frequency ?? "BiWeekly");
  const [startDate, setStartDate] = useState(editing?.startDate.slice(0, 10) ?? todayIso());
  const [description, setDescription] = useState(editing?.description ?? "");
  const [savingsId, setSavingsId] = useState(editing?.savingsAccountId ? String(editing.savingsAccountId) : "");
  const [allocKind, setAllocKind] = useState<AllocKind>(editing?.savingsAllocationAmountMinor != null ? "Flat" : "Percent");
  const [allocValue, setAllocValue] = useState(() => {
    if (!editing) return "";
    if (editing.savingsAllocationAmountMinor != null) return String(editing.savingsAllocationAmountMinor / 100);
    return editing.savingsAllocationPercentage != null ? String(editing.savingsAllocationPercentage) : "";
  });
  const [debtId, setDebtId] = useState(editing?.debtId ? String(editing.debtId) : "");
  const [debtAmount, setDebtAmount] = useState(
    editing?.debtAllocationAmountMinor != null ? String(editing.debtAllocationAmountMinor / 100) : "",
  );
  const [busy, setBusy] = useState(false);

  const options = [...categories];
  // A category that is no longer pickable (archived) stays selected while editing.
  if (editing && !options.some((c) => c.id === editing.categoryId)) {
    options.unshift({ id: editing.categoryId, name: editing.categoryName, kind: editing.kind, group: "Essentials", colorHex: null, icon: null });
  }

  async function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (saving.current) return;
    if (categoryId === "") {
      toast.error("Pick a category.");
      return;
    }
    const value = Number(amount);
    if (amount.trim() === "" || !Number.isFinite(value) || value <= 0) {
      toast.error("Enter a positive amount.");
      return;
    }
    const allocNum = Number(allocValue);
    const savingsOn = savingsId !== "" && allocValue.trim() !== "" && Number.isFinite(allocNum) && allocNum > 0;
    const debtNum = Number(debtAmount);
    const debtOn = debtId !== "" && debtAmount.trim() !== "" && Number.isFinite(debtNum) && debtNum > 0;
    saving.current = true;
    setBusy(true);
    try {
      await save.mutateAsync({
        id: editing?.id ?? null,
        input: {
          categoryId: Number(categoryId),
          amount: value,
          frequency,
          startDate,
          description: description.trim() || null,
          savingsAccountId: savingsId !== "" ? Number(savingsId) : null,
          savingsAllocationAmount: savingsOn && allocKind === "Flat" ? allocNum : null,
          savingsAllocationPercentage: savingsOn && allocKind === "Percent" ? allocNum : null,
          debtId: debtId !== "" ? Number(debtId) : null,
          debtAllocationAmount: debtOn ? debtNum : null,
        },
      });
      onClose();
      toast.success(editing ? "Saved changes" : "Recurring item scheduled");
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status !== 401) toast.error(err.userMessage);
      } else {
        console.error("Failed to save recurring item", err);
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
        <label className={field.label} htmlFor={`${uid}-category`}>
          Category
        </label>
        <select
          id={`${uid}-category`}
          className={field.control}
          value={categoryId}
          onChange={(e) => setCategoryId(e.target.value)}
        >
          <option value="" disabled>
            Choose a category
          </option>
          {options.map((c) => (
            <option key={c.id} value={c.id}>
              {`${c.name} · ${c.kind === "Income" ? "Income" : "Expense"}`}
            </option>
          ))}
        </select>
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
            value={amount}
            onChange={(e) => setAmount(normalizeDecimal(e.target.value))}
          />
        </div>
        <p className={field.hint}>The category type sets income vs expense.</p>
      </div>

      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-freq`}>
          Frequency
        </label>
        <select
          id={`${uid}-freq`}
          className={field.control}
          value={frequency}
          onChange={(e) => setFrequency(e.target.value as RecurrenceFrequency)}
        >
          {FREQUENCIES.map((f) => (
            <option key={f} value={f}>
              {FREQ_LABEL[f]}
            </option>
          ))}
        </select>
      </div>

      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-start`}>
          Start date
        </label>
        <input
          id={`${uid}-start`}
          className={field.control}
          type="date"
          value={startDate}
          onChange={(e) => setStartDate(e.target.value)}
        />
      </div>

      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-desc`}>
          Description (optional)
        </label>
        <input
          id={`${uid}-desc`}
          className={field.control}
          type="text"
          maxLength={120}
          value={description}
          onChange={(e) => setDescription(e.target.value)}
        />
      </div>

      {state.savingsOptions.length > 0 && (
        <div className={styles.section}>
          <h3 className={styles.sectionTitle}>Auto-save to savings (optional)</h3>
          <div className={field.field}>
            <label className={field.label} htmlFor={`${uid}-sav`}>
              Savings account
            </label>
            <select
              id={`${uid}-sav`}
              className={field.control}
              value={savingsId}
              onChange={(e) => setSavingsId(e.target.value)}
            >
              <option value="">None</option>
              {state.savingsOptions.map((a) => (
                <option key={a.id} value={a.id}>
                  {a.name}
                </option>
              ))}
            </select>
          </div>
          {savingsId !== "" && (
            <>
              <div className={field.field}>
                <span className={field.label} id={`${uid}-alloc`}>
                  Allocation
                </span>
                <div className={field.seg} role="group" aria-labelledby={`${uid}-alloc`}>
                  {(
                    [
                      ["Percent", "Percent"],
                      ["Flat", "Flat amount"],
                    ] as const
                  ).map(([k, label]) => (
                    <button
                      key={k}
                      type="button"
                      className={`${field.segBtn} ${allocKind === k ? field.segOn : ""}`}
                      aria-pressed={allocKind === k}
                      onClick={() => setAllocKind(k)}
                    >
                      {label}
                    </button>
                  ))}
                </div>
              </div>
              <div className={field.field}>
                <label className={field.label} htmlFor={`${uid}-allocval`}>
                  {allocKind === "Percent" ? "Percent (%)" : "Amount"}
                </label>
                <input
                  id={`${uid}-allocval`}
                  className={field.control}
                  type="text"
                  inputMode="decimal"
                  autoComplete="off"
                  value={allocValue}
                  onChange={(e) => setAllocValue(normalizeDecimal(e.target.value))}
                />
                <p className={field.hint}>Diverted from each generated paycheck before it hits the ledger.</p>
              </div>
            </>
          )}
        </div>
      )}

      {state.debtOptions.length > 0 && (
        <div className={styles.section}>
          <h3 className={styles.sectionTitle}>Auto-pay a debt (optional)</h3>
          <div className={field.field}>
            <label className={field.label} htmlFor={`${uid}-debt`}>
              Debt
            </label>
            <select
              id={`${uid}-debt`}
              className={field.control}
              value={debtId}
              onChange={(e) => setDebtId(e.target.value)}
            >
              <option value="">None</option>
              {state.debtOptions.map((d) => (
                <option key={d.id} value={d.id}>
                  {`${d.name} (${formatMoney(d.balanceMinor)} left)`}
                </option>
              ))}
            </select>
          </div>
          {debtId !== "" && (
            <div className={field.field}>
              <label className={field.label} htmlFor={`${uid}-debtamt`}>
                Amount toward debt
              </label>
              <div className={styles.amountWrap}>
                <span className={styles.prefix} aria-hidden="true">
                  $
                </span>
                <input
                  id={`${uid}-debtamt`}
                  className={`${field.control} ${styles.amount}`}
                  type="text"
                  inputMode="decimal"
                  autoComplete="off"
                  value={debtAmount}
                  onChange={(e) => setDebtAmount(normalizeDecimal(e.target.value))}
                />
              </div>
              <p className={field.hint}>Flat amount diverted from each paycheck (capped at what is owed).</p>
            </div>
          )}
        </div>
      )}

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
          {editing ? "Save changes" : "Add recurring item"}
        </button>
      </div>
    </form>
  );
}
