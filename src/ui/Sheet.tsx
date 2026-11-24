import * as Dialog from "@radix-ui/react-dialog";
import { X } from "lucide-react";
import { useRef, type ReactNode } from "react";
import { useIsPhone } from "../shell/useIsPhone";
import styles from "./Sheet.module.css";

interface SheetProps {
  open: boolean;
  onClose(): void;
  title: string;
  children: ReactNode;
  onEscapeKeyDown?(e: KeyboardEvent): void;
}

/** Right-hand side sheet on desktop, bottom sheet on phones. */
export function Sheet({ open, onClose, title, children, onEscapeKeyDown }: SheetProps) {
  const phone = useIsPhone();
  // The sheet is opened by state, not a Radix Trigger, so Radix has nowhere to return focus.
  // Remember what was focused at the moment it opened (captured in render, before Radix's
  // own effects move focus into the dialog) and restore it on close.
  const opener = useRef<HTMLElement | null>(null);
  const wasOpen = useRef(false);
  if (open && !wasOpen.current) {
    const el = document.activeElement;
    opener.current = el instanceof HTMLElement && el !== document.body ? el : null;
  }
  wasOpen.current = open;
  return (
    <Dialog.Root open={open} onOpenChange={(o) => !o && onClose()}>
      <Dialog.Portal>
        <Dialog.Overlay className={styles.overlay} />
        <Dialog.Content
          className={`${styles.content} ${phone ? styles.bottom : styles.side}`}
          aria-describedby={undefined}
          onEscapeKeyDown={onEscapeKeyDown}
          onCloseAutoFocus={(e) => {
            const el = opener.current;
            if (el?.isConnected) {
              e.preventDefault();
              el.focus();
            }
          }}
        >
          <header className={styles.head}>
            <Dialog.Title className={styles.title}>{title}</Dialog.Title>
            <Dialog.Close className={`${styles.close} pm-tap`} aria-label="Close">
              <X size={18} aria-hidden="true" />
            </Dialog.Close>
          </header>
          <div className={styles.body}>{children}</div>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  );
}
