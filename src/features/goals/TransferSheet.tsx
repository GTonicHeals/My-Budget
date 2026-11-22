import { useId, useMemo, useRef, useState, type FormEvent } from "react";
import { useTransfer } from "../../api/balanceQueries";
import type { SavingsState } from "../../api/types";
import field from "../../ui/Field.module.css";
import { formatMoney, parsePositiveDollars } from "../../ui/format";
import { MoneyField } from "../../ui/MoneyField";
import { showMutationError } from "../../ui/mutationError";
import { Sheet } from "../../ui/Sheet";
import { useToast } from "../../ui/Toast";
import { transferDestinations, transferSources } from "./goals";
import styles from "./GoalSheet.module.css";

interface Props {
  open: boolean;
  state: SavingsState;
  onClose(): void;
}

export function TransferSheet({ open, state, onClose }: Props) {
  return (
    <Sheet open={open} onClose={onClose} title="Transfer / allocate">
      {/* Mounted only while open, so every open starts from fresh initial state. */}
      {open && <TransferForm state={state} onClose={onClose} />}
    </Sheet>
  );
}

function TransferForm({ state, onClose }: { state: SavingsState; onClose(): void }) {
  const toast = useToast();
  const transfer = useTransfer();
  const uid = useId();
  const saving = useRef(false);

  const sources = useMemo(() => transferSources(state), [state]);
  const [fromValue, setFromValue] = useState(sources[0]?.value ?? "");
  const source = sources.find((s) => s.value === fromValue) ?? sources[0];
  const destinations = useMemo(() => transferDestinations(state, source), [state, source]);
  const [toId, setToId] = useState<string>(String(destinations[0]?.id ?? ""));
  const destination = destinations.find((d) => String(d.id) === toId) ?? destinations[0];
  const [amount, setAmount] = useState("");
  const [memo, setMemo] = useState("");
  const [busy, setBusy] = useState(false);

  function onFromChange(value: string) {
    setFromValue(value);
    const next = transferDestinations(state, sources.find((s) => s.value === value));
    setToId(String(next[0]?.id ?? ""));
  }

  async function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (saving.current) return;
    if (!source) {
      toast.error("Pick a source.");
      return;
    }
    if (!destination) {
      toast.error("Pick a destination goal.");
      return;
    }
    const n = parsePositiveDollars(amount);
    if (n === null) {
      toast.error("Enter a positive amount.");
      return;
    }

    saving.current = true;
    setBusy(true);
    try {
      await transfer.mutateAsync({
        sourceKind: source.kind,
        fromAccountId: source.kind === "Checking" ? 0 : source.id,
        toAccountId: destination.id,
        amount: n,
        memo: memo.trim() || null,
      });
      onClose();
      toast.success("Transfer complete");
    } catch (err) {
      showMutationError(toast, err, "transfer funds");
    } finally {
      saving.current = false;
      setBusy(false);
    }
  }

  return (
    <form className={styles.form} onSubmit={onSubmit} noValidate>
      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-from`}>
          From
        </label>
        <select
          id={`${uid}-from`}
          className={field.control}
          value={source?.value ?? ""}
          onChange={(e) => onFromChange(e.target.value)}
        >
          {sources.map((s) => (
            <option key={s.value} value={s.value}>
              {s.label}
            </option>
          ))}
        </select>
      </div>
      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-to`}>
          To (goal)
        </label>
        <select
          id={`${uid}-to`}
          className={field.control}
          value={destination ? String(destination.id) : ""}
          onChange={(e) => setToId(e.target.value)}
        >
          {destinations.length === 0 ? (
            <option value="" disabled>
              No eligible goal
            </option>
          ) : (
            destinations.map((d) => (
              <option key={d.id} value={String(d.id)}>
                {d.label}
              </option>
            ))
          )}
        </select>
      </div>
      <MoneyField
        id={`${uid}-amount`}
        label="Amount"
        value={amount}
        onChange={setAmount}
        hint={
          source ? (
            <span className={styles.hint}>
              Up to <strong>{formatMoney(source.maxMinor)}</strong> available.
            </span>
          ) : undefined
        }
      />
      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-memo`}>
          Memo <span className={field.hint}>(optional)</span>
        </label>
        <input
          id={`${uid}-memo`}
          className={field.control}
          value={memo}
          maxLength={200}
          autoComplete="off"
          onChange={(e) => setMemo(e.target.value)}
        />
      </div>
      <div className={field.actions}>
        <button type="button" className={field.ghost} onClick={onClose}>
          Cancel
        </button>
        <button type="submit" className={field.primary} disabled={busy}>
          Move funds
        </button>
      </div>
    </form>
  );
}
