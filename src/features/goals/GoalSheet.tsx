import { useId, useRef, useState, type FormEvent } from "react";
import { useAdjustGoal, useCreateGoal, useUpdateContribution, useUpdateGoal } from "../../api/balanceQueries";
import type { SavingsAccount, SavingsContribution } from "../../api/types";
import { todayIso } from "../../ui/dates";
import field from "../../ui/Field.module.css";
import { formatMoney, parsePositiveDollars } from "../../ui/format";
import { MoneyField } from "../../ui/MoneyField";
import { showMutationError } from "../../ui/mutationError";
import { Sheet } from "../../ui/Sheet";
import { useToast } from "../../ui/Toast";
import styles from "./GoalSheet.module.css";

export type GoalSheetMode =
  | { kind: "create" }
  | { kind: "edit"; goal: SavingsAccount }
  | { kind: "deposit" | "withdraw"; goal: SavingsAccount }
  | { kind: "entry"; goal: SavingsAccount; entry: SavingsContribution };

interface Props {
  mode: GoalSheetMode | null;
  onClose(): void;
}

function titleFor(mode: GoalSheetMode | null): string {
  if (!mode) return "Goal";
  switch (mode.kind) {
    case "create":
      return "New goal";
    case "edit":
      return `Edit ${mode.goal.name}`;
    case "deposit":
      return `Deposit to ${mode.goal.name}`;
    case "withdraw":
      return `Withdraw from ${mode.goal.name}`;
    case "entry":
      return `Edit entry · ${mode.goal.name}`;
  }
}

export function GoalSheet({ mode, onClose }: Props) {
  return (
    <Sheet open={mode !== null} onClose={onClose} title={titleFor(mode)}>
      {/* Mounted only while open, so every open starts from fresh initial state. */}
      {mode && <GoalForm mode={mode} onClose={onClose} />}
    </Sheet>
  );
}

function GoalForm({ mode, onClose }: { mode: GoalSheetMode; onClose(): void }) {
  const toast = useToast();
  const create = useCreateGoal();
  const update = useUpdateGoal();
  const adjust = useAdjustGoal();
  const updateEntry = useUpdateContribution();
  const uid = useId();
  const saving = useRef(false);

  const isGoalForm = mode.kind === "create" || mode.kind === "edit";
  const existing = mode.kind === "create" ? null : mode.goal;
  const entry = mode.kind === "entry" ? mode.entry : null;

  const [name, setName] = useState(mode.kind === "edit" ? mode.goal.name : "");
  const [target, setTarget] = useState(
    mode.kind === "edit" && mode.goal.targetMinor !== null ? String(mode.goal.targetMinor / 100) : "",
  );
  const [amount, setAmount] = useState(entry ? String(Math.abs(entry.amountMinor) / 100) : "");
  const [date, setDate] = useState(entry ? entry.date.slice(0, 10) : todayIso());
  const [note, setNote] = useState(entry?.note ?? "");
  const [withdrawal, setWithdrawal] = useState(entry ? entry.amountMinor < 0 : false);
  const [busy, setBusy] = useState(false);

  async function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (saving.current) return;

    let goalInput: { name: string; target: number | null } | null = null;
    let money: { amount: number; date: string; isWithdrawal: boolean; note: string | null } | null = null;
    if (isGoalForm) {
      const trimmed = name.trim();
      if (!trimmed) {
        toast.error("Give the goal a name.");
        return;
      }
      goalInput = { name: trimmed, target: parsePositiveDollars(target) };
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
      money = {
        amount: n,
        date,
        isWithdrawal: mode.kind === "entry" ? withdrawal : mode.kind === "withdraw",
        note: note.trim() || null,
      };
    }

    saving.current = true;
    setBusy(true);
    try {
      let done: string;
      if (mode.kind === "create" && goalInput) {
        await create.mutateAsync(goalInput);
        done = `Created ${goalInput.name}`;
      } else if (mode.kind === "edit" && goalInput) {
        await update.mutateAsync({ id: mode.goal.id, input: goalInput });
        done = "Saved";
      } else if (mode.kind === "entry" && money) {
        await updateEntry.mutateAsync({ id: mode.entry.id, input: money });
        done = "Saved changes";
      } else if (money && existing) {
        await adjust.mutateAsync({ id: existing.id, input: money });
        done = mode.kind === "withdraw" ? "Withdrawal recorded" : "Deposit recorded";
      } else {
        return;
      }
      onClose();
      toast.success(done);
    } catch (err) {
      showMutationError(toast, err, "save goal");
    } finally {
      saving.current = false;
      setBusy(false);
    }
  }

  const submitLabel =
    mode.kind === "create"
      ? "Create goal"
      : mode.kind === "deposit"
        ? "Deposit"
        : mode.kind === "withdraw"
          ? "Withdraw"
          : "Save changes";

  return (
    <form className={styles.form} onSubmit={onSubmit} noValidate>
      {isGoalForm ? (
        <>
          <div className={field.field}>
            <label className={field.label} htmlFor={`${uid}-name`}>
              Goal name
            </label>
            <input
              id={`${uid}-name`}
              className={field.control}
              value={name}
              maxLength={60}
              placeholder="e.g. Emergency fund"
              autoComplete="off"
              spellCheck={false}
              autoFocus
              onChange={(e) => setName(e.target.value)}
            />
          </div>
          <MoneyField
            id={`${uid}-target`}
            label="Target"
            optional
            value={target}
            onChange={setTarget}
            placeholder="0"
            hint="Leave blank for an open-ended goal with no target."
          />
        </>
      ) : (
        <>
          {mode.kind === "entry" && (
            <div className={field.field}>
              <span className={field.label} id={`${uid}-type`}>
                Type
              </span>
              <div className={field.seg} role="group" aria-labelledby={`${uid}-type`}>
                {([false, true] as const).map((w) => (
                  <button
                    key={String(w)}
                    type="button"
                    className={`${field.segBtn} ${withdrawal === w ? field.segOn : ""}`}
                    aria-pressed={withdrawal === w}
                    onClick={() => setWithdrawal(w)}
                  >
                    {w ? "Withdraw" : "Deposit"}
                  </button>
                ))}
              </div>
            </div>
          )}
          <MoneyField
            id={`${uid}-amount`}
            label="Amount"
            value={amount}
            onChange={setAmount}
            autoFocus={mode.kind !== "entry"}
            hint={
              existing && mode.kind !== "entry" ? (
                <span className={styles.hint}>
                  Current balance: <strong>{formatMoney(existing.balanceMinor)}</strong>
                </span>
              ) : undefined
            }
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
