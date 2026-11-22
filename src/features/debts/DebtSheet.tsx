import { useId, useRef, useState, type FormEvent, type ReactNode } from "react";
import { useCreateDebt, usePayDebt, useUpdateDebt, useUpdatePayment } from "../../api/balanceQueries";
import type { Debt, DebtPayment } from "../../api/types";
import { todayIso } from "../../ui/dates";
import field from "../../ui/Field.module.css";
import { formatMoney, parseDollars, parsePositiveDollars } from "../../ui/format";
import { MoneyField } from "../../ui/MoneyField";
import { showMutationError } from "../../ui/mutationError";
import { Sheet } from "../../ui/Sheet";
import { useToast } from "../../ui/Toast";
import styles from "../goals/GoalSheet.module.css";
import { editPaymentAvailableMinor } from "./debts";

export type DebtSheetMode =
  | { kind: "create" }
  | { kind: "edit"; debt: Debt }
  | { kind: "pay"; debt: Debt }
  | { kind: "payment"; debt: Debt; payment: DebtPayment };

interface Props {
  mode: DebtSheetMode | null;
  onClose(): void;
}

function titleFor(mode: DebtSheetMode | null): string {
  if (!mode) return "Debt";
  switch (mode.kind) {
    case "create":
      return "Add debt";
    case "edit":
      return `Edit ${mode.debt.name}`;
    case "pay":
      return `Payment to ${mode.debt.name}`;
    case "payment":
      return `Edit payment · ${mode.debt.name}`;
  }
}

export function DebtSheet({ mode, onClose }: Props) {
  return (
    <Sheet open={mode !== null} onClose={onClose} title={titleFor(mode)}>
      {/* Mounted only while open, so every open starts from fresh initial state. */}
      {mode && <DebtForm mode={mode} onClose={onClose} />}
    </Sheet>
  );
}

function DebtForm({ mode, onClose }: { mode: DebtSheetMode; onClose(): void }) {
  const toast = useToast();
  const create = useCreateDebt();
  const update = useUpdateDebt();
  const pay = usePayDebt();
  const updatePayment = useUpdatePayment();
  const uid = useId();
  const saving = useRef(false);

  const isDebtForm = mode.kind === "create" || mode.kind === "edit";
  const existing = mode.kind === "edit" ? mode.debt : null;
  const payment = mode.kind === "payment" ? mode.payment : null;

  const [name, setName] = useState(existing?.name ?? "");
  const [original, setOriginal] = useState(existing ? String(existing.originalMinor / 100) : "");
  const [balance, setBalance] = useState(existing ? String(existing.balanceMinor / 100) : "");
  const [amount, setAmount] = useState(payment ? String(Math.abs(payment.amountMinor) / 100) : "");
  const [date, setDate] = useState(payment ? payment.date.slice(0, 10) : todayIso());
  const [note, setNote] = useState(payment?.note ?? "");
  const [busy, setBusy] = useState(false);

  async function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (saving.current) return;

    let debtInput: { name: string; originalPrincipal: number; currentBalance: number | null } | null = null;
    let money: { amount: number; date: string; note: string | null } | null = null;
    if (isDebtForm) {
      const trimmed = name.trim();
      if (!trimmed) {
        toast.error("Give the debt a name.");
        return;
      }
      const orig = parsePositiveDollars(original);
      if (orig === null) {
        toast.error("Enter the original amount owed.");
        return;
      }
      let current: number | null = null;
      if (balance.trim() !== "") {
        current = parseDollars(balance);
        if (current === null || current < 0) {
          toast.error("Balance can't be negative.");
          return;
        }
      }
      debtInput = { name: trimmed, originalPrincipal: orig, currentBalance: current };
    } else {
      const n = parsePositiveDollars(amount);
      if (n === null) {
        toast.error("Enter a positive amount.");
        return;
      }
      if (!date) {
        toast.error("Pick a date.");
        return;
      }
      money = { amount: n, date, note: note.trim() || null };
    }

    saving.current = true;
    setBusy(true);
    try {
      let done: string;
      if (mode.kind === "create" && debtInput) {
        await create.mutateAsync(debtInput);
        done = `Added ${debtInput.name}`;
      } else if (mode.kind === "edit" && debtInput) {
        await update.mutateAsync({ id: mode.debt.id, input: debtInput });
        done = "Saved";
      } else if (mode.kind === "pay" && money) {
        await pay.mutateAsync({ id: mode.debt.id, input: money });
        done = "Payment recorded";
      } else if (mode.kind === "payment" && money) {
        await updatePayment.mutateAsync({ id: mode.payment.id, input: money });
        done = "Saved changes";
      } else {
        return;
      }
      onClose();
      toast.success(done);
    } catch (err) {
      showMutationError(toast, err, "save debt");
    } finally {
      saving.current = false;
      setBusy(false);
    }
  }

  const submitLabel = mode.kind === "create" ? "Add debt" : mode.kind === "pay" ? "Record payment" : "Save changes";

  let amountHint: ReactNode;
  if (mode.kind === "pay") {
    amountHint = (
      <span className={styles.hint}>
        Remaining balance: <strong>{formatMoney(mode.debt.balanceMinor)}</strong> · payments are capped at this.
      </span>
    );
  } else if (mode.kind === "payment") {
    amountHint = (
      <span className={styles.hint}>
        Up to <strong>{formatMoney(editPaymentAvailableMinor(mode.debt, mode.payment))}</strong> · capped at the balance.
      </span>
    );
  }

  return (
    <form className={styles.form} onSubmit={onSubmit} noValidate>
      {isDebtForm ? (
        <>
          <div className={field.field}>
            <label className={field.label} htmlFor={`${uid}-name`}>
              Name
            </label>
            <input
              id={`${uid}-name`}
              className={field.control}
              value={name}
              maxLength={60}
              placeholder="e.g. Car loan"
              autoComplete="off"
              spellCheck={false}
              autoFocus
              onChange={(e) => setName(e.target.value)}
            />
          </div>
          <MoneyField
            id={`${uid}-original`}
            label="Original amount owed"
            value={original}
            onChange={setOriginal}
            placeholder="0"
          />
          <MoneyField
            id={`${uid}-balance`}
            label="Current balance"
            optional
            value={balance}
            onChange={setBalance}
            placeholder=""
            hint={
              mode.kind === "create"
                ? "Leave blank to start at the full original amount."
                : "Adjust if your records have drifted."
            }
          />
        </>
      ) : (
        <>
          <MoneyField
            id={`${uid}-amount`}
            label="Amount"
            value={amount}
            onChange={setAmount}
            autoFocus={mode.kind === "pay"}
            hint={amountHint}
          />
          <div className={field.field}>
            <label className={field.label} htmlFor={`${uid}-date`}>
              Date
            </label>
            <input id={`${uid}-date`} className={field.control} type="date" value={date} onChange={(e) => setDate(e.target.value)} />
          </div>
          <div className={field.field}>
            <label className={field.label} htmlFor={`${uid}-note`}>
              Note <span className={field.hint}>(optional)</span>
            </label>
            <input
              id={`${uid}-note`}
              className={field.control}
              value={note}
              maxLength={200}
              autoComplete="off"
              onChange={(e) => setNote(e.target.value)}
            />
          </div>
        </>
      )}
      <div className={field.actions}>
        <button type="button" className={field.ghost} onClick={onClose}>
          Cancel
        </button>
        <button type="submit" className={field.primary} disabled={busy}>
          {submitLabel}
        </button>
      </div>
    </form>
  );
}
