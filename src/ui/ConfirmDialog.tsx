import * as AlertDialog from "@radix-ui/react-alert-dialog";
import type { ReactNode } from "react";
import styles from "./ConfirmDialog.module.css";

interface ConfirmDialogProps {
  open: boolean;
  title: string;
  message: string;
  detail?: ReactNode;
  confirmLabel: string;
  danger?: boolean;
  busy?: boolean;
  onConfirm(): void;
  onCancel(): void;
}

/** Modal confirmation. Focus lands on the confirm button; Cancel/Escape call onCancel. */
export function ConfirmDialog({
  open, title, message, detail, confirmLabel, danger = true, busy = false, onConfirm, onCancel,
}: ConfirmDialogProps) {
  return (
    <AlertDialog.Root open={open} onOpenChange={(o) => !o && onCancel()}>
      <AlertDialog.Portal>
        <AlertDialog.Overlay className={styles.overlay} />
        <AlertDialog.Content
          className={styles.content}
          onOpenAutoFocus={(e) => {
            e.preventDefault();
            (e.currentTarget as HTMLElement).querySelector<HTMLElement>("[data-confirm]")?.focus();
          }}
        >
          <AlertDialog.Title className={styles.title}>{title}</AlertDialog.Title>
          <AlertDialog.Description className={styles.message}>{message}</AlertDialog.Description>
          {detail ? <div className={styles.detail}>{detail}</div> : null}
          <div className={styles.actions}>
            <AlertDialog.Cancel className={styles.cancel}>Cancel</AlertDialog.Cancel>
            <button
              type="button"
              data-confirm
              className={`${styles.confirm} ${danger ? styles.danger : ""}`}
              disabled={busy}
              onClick={onConfirm}
            >
              {confirmLabel}
            </button>
          </div>
        </AlertDialog.Content>
      </AlertDialog.Portal>
    </AlertDialog.Root>
  );
}
