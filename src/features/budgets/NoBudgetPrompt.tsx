import * as AlertDialog from "@radix-ui/react-alert-dialog";
import type { CarryHistoryMonth } from "../../api/types";
import { formatMoney } from "../../ui/format";
import styles from "./NoBudgetPrompt.module.css";
import { monthLabel } from "./rollover";

export type NoBudgetChoice = "negative" | "ignore" | "allNegative" | "allIgnore";

interface Props {
  /** The no-budget month being asked about; null keeps the prompt closed. */
  month: CarryHistoryMonth | null;
  onChoose(c: NoBudgetChoice): void;
  /** Escape: the caller decides what an unanswered month means (untick, or ignore in a range). */
  onDismiss(): void;
}

/** Asks how a selected month with no budget should count. */
export function NoBudgetPrompt({ month, onChoose, onDismiss }: Props) {
  return (
    <AlertDialog.Root open={month !== null} onOpenChange={(o) => !o && onDismiss()}>
      <AlertDialog.Portal>
        <AlertDialog.Overlay className={styles.rolloverOverlay} />
        <AlertDialog.Content
          className={styles.rolloverPrompt}
          aria-describedby={undefined}
          // There is no AlertDialog.Cancel (it would also fire onDismiss after a choice), so focus the first choice.
          onOpenAutoFocus={(e) => {
            e.preventDefault();
            (e.currentTarget as HTMLElement).querySelector<HTMLElement>("button")?.focus();
          }}
        >
          {month && (
            <>
              <AlertDialog.Title className={styles.rolloverPromptText}>
                {`${monthLabel(month)} had no budget. You spent ${formatMoney(month.spentMinor, { cents: "auto" })}.`}
              </AlertDialog.Title>
              <div className={styles.rolloverPromptActions}>
                <button type="button" className={styles.rolloverPromptBtn} onClick={() => onChoose("negative")}>
                  Go negative
                </button>
                <button type="button" className={styles.rolloverPromptBtn} onClick={() => onChoose("ignore")}>
                  Ignore
                </button>
                <button type="button" className={styles.rolloverPromptBtn} onClick={() => onChoose("allNegative")}>
                  All negative
                </button>
                <button type="button" className={styles.rolloverPromptBtn} onClick={() => onChoose("allIgnore")}>
                  All ignore
                </button>
              </div>
            </>
          )}
        </AlertDialog.Content>
      </AlertDialog.Portal>
    </AlertDialog.Root>
  );
}
