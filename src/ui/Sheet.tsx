import * as Dialog from "@radix-ui/react-dialog";
import { X } from "lucide-react";
import type { ReactNode } from "react";
import { useIsPhone } from "../shell/useIsPhone";
import styles from "./Sheet.module.css";

interface SheetProps {
  open: boolean;
  onClose(): void;
  title: string;
  children: ReactNode;
}

/** Right-hand side sheet on desktop, bottom sheet on phones. */
export function Sheet({ open, onClose, title, children }: SheetProps) {
  const phone = useIsPhone();
  return (
    <Dialog.Root open={open} onOpenChange={(o) => !o && onClose()}>
      <Dialog.Portal>
        <Dialog.Overlay className={styles.overlay} />
        <Dialog.Content
          className={`${styles.content} ${phone ? styles.bottom : styles.side}`}
          aria-describedby={undefined}
        >
          <header className={styles.head}>
            <Dialog.Title className={styles.title}>{title}</Dialog.Title>
            <Dialog.Close className={styles.close} aria-label="Close">
              <X size={18} aria-hidden="true" />
            </Dialog.Close>
          </header>
          <div className={styles.body}>{children}</div>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  );
}
