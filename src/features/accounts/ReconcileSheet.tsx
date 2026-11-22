import { useEffect, useId, useRef, useState, type FormEvent } from "react";
import { useReconcile, type ReconcileTarget } from "../../api/balanceQueries";
import { todayIso } from "../../ui/dates";
import field from "../../ui/Field.module.css";
import { formatMoney, parseDollars } from "../../ui/format";
import { showMutationError } from "../../ui/mutationError";
import { MoneyField } from "../../ui/MoneyField";
import { Sheet } from "../../ui/Sheet";
import { useToast } from "../../ui/Toast";
import styles from "./ReconcileSheet.module.css";

interface Props {
  target: ReconcileTarget | null;
  onClose(): void;
}

const KIND_HINT = {
  checking: "Enter the balance your bank actually shows — we post a one-line true-up for the difference.",
  savings: "Enter the goal's real balance — we post a true-up entry for the difference.",
  debt: "Enter the balance your statement actually shows — we adjust the debt and log the change.",
} as const;

const DONE = { checking: "Checking reconciled", savings: "Goal reconciled", debt: "Debt reconciled" } as const;

export function ReconcileSheet({ target, onClose }: Props) {
  const title = !target ? "Reconcile" : target.kind === "checking" ? "Reconcile checking" : `Reconcile · ${target.name}`;
  return (
    <Sheet open={target !== null} onClose={onClose} title={title}>
      {/* Mounted only while open, so every open starts from fresh initial state. */}
      {target && <ReconcileForm target={target} onClose={onClose} />}
    </Sheet>
  );
}

function ReconcileForm({ target, onClose }: { target: ReconcileTarget; onClose(): void }) {
  const toast = useToast();
  const reconcile = useReconcile();
  const uid = useId();
  const saving = useRef(false);
  const [actual, setActual] = useState((target.currentMinor / 100).toFixed(2));
  const [date, setDate] = useState(todayIso());
  const [busy, setBusy] = useState(false);
  const amountId = `${uid}-actual`;

  useEffect(() => {
    document.getElementById(amountId)?.focus();
    (document.getElementById(amountId) as HTMLInputElement | null)?.select();
  }, [amountId]);

  async function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (saving.current) return;
    const n = parseDollars(actual);
    if (n === null) {
      toast.error("Enter the actual balance.");
      return;
    }
    if (!date) {
      toast.error("Pick a date.");
      return;
    }
    if (n < 0 && target.kind !== "checking") {
      toast.error("Balance can't be negative.");
      return;
    }
    saving.current = true;
    setBusy(true);
    try {
      await reconcile.mutateAsync({ target, input: { actualBalance: n, date } });
      onClose();
      toast.success(DONE[target.kind]);
    } catch (err) {
      showMutationError(toast, err, "reconcile balance");
    } finally {
      saving.current = false;
      setBusy(false);
    }
  }

  return (
    <form className={styles.form} onSubmit={onSubmit} noValidate>
      <MoneyField
        id={amountId}
        label="Actual balance"
        value={actual}
        onChange={setActual}
        allowNegative={target.kind === "checking"}
        hint={
          <span className={styles.hint}>
            Currently tracked: <strong>{formatMoney(target.currentMinor, { sign: target.currentMinor < 0 })}</strong>
            . {KIND_HINT[target.kind]}
          </span>
        }
      />
      <div className={field.field}>
        <label className={field.label} htmlFor={`${uid}-date`}>
          Date
        </label>
        <input id={`${uid}-date`} className={field.control} type="date" value={date} onChange={(e) => setDate(e.target.value)} />
      </div>
      <div className={field.actions}>
        <button type="button" className={field.ghost} onClick={onClose}>
          Cancel
        </button>
        <button type="submit" className={field.primary} disabled={busy}>
          Reconcile
        </button>
      </div>
    </form>
  );
}
