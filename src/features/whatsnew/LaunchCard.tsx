import * as Dialog from "@radix-ui/react-dialog";
import { ChartColumn, House, List, Sparkles, Target, Users, Wallet, X, type LucideIcon } from "lucide-react";
import { useRef, useState, type CSSProperties } from "react";
import { useNavigate } from "react-router";
import { useChangelog, useMarkWhatsNewSeen, useMoneyWhatsNew } from "../../api/supportQueries";
import { useMonth } from "../../shell/MonthContext";
import { useIsPhone } from "../../shell/useIsPhone";
import { Button } from "../../ui/Button";
import styles from "./LaunchCard.module.css";

const ICONS: Record<string, LucideIcon> = {
  house: House,
  wallet: Wallet,
  list: List,
  "bar-chart": ChartColumn,
  target: Target,
  users: Users,
};

const WELCOME = "Your budget, rebuilt for your phone.";

/**
 * Once-per-account launch card for a new Budget version. Asks whether the current version was seen;
 * only when it wasn't does it load the release notes, so a returning user costs one tiny request.
 * Any failure (status check, changelog) just means no card: this is never worth an error state.
 */
export function LaunchCard() {
  const status = useMoneyWhatsNew();
  if (status.data?.seen !== false || !status.data.currentVersion) return null;
  return <Card version={status.data.currentVersion} />;
}

function Card({ version }: { version: string }) {
  const changelog = useChangelog();
  const markSeen = useMarkWhatsNewSeen();
  const phone = useIsPhone();
  const navigate = useNavigate();
  const { href } = useMonth();
  const [dismissed, setDismissed] = useState(false);
  const posted = useRef(false);
  const gotIt = useRef<HTMLButtonElement>(null);

  const highlights = changelog.data?.releases.find((r) => r.moneyVersion === version)?.highlights ?? [];
  const open = !dismissed && highlights.length > 0;

  function close() {
    setDismissed(true);
    if (posted.current) return;
    posted.current = true;
    // A failed stamp just means the card shows again next load. mutate() never throws; no toast.
    markSeen.mutate();
  }

  return (
    <Dialog.Root open={open} onOpenChange={(o) => !o && close()}>
      <Dialog.Portal>
        <Dialog.Overlay className={styles.overlay} />
        <Dialog.Content
          className={`${styles.card} ${phone ? styles.bottom : styles.center}`}
          onOpenAutoFocus={(e) => {
            // Land on the primary action, not the corner X.
            e.preventDefault();
            gotIt.current?.focus();
          }}
        >
          <Dialog.Close className={`${styles.close} pm-tap`} aria-label="Close">
            <X size={18} aria-hidden="true" />
          </Dialog.Close>
          <div className={styles.scroll}>
            <header className={styles.hero}>
              <span className={styles.mark} aria-hidden="true">
                <Sparkles size={22} strokeWidth={1.75} />
              </span>
              <Dialog.Title className={styles.title}>Budget {version}</Dialog.Title>
              <Dialog.Description className={styles.welcome}>{WELCOME}</Dialog.Description>
            </header>
            <ul className={styles.list}>
              {highlights.map((h, i) => {
                const Icon = ICONS[h.icon] ?? Sparkles;
                return (
                  <li key={h.title} className={styles.row} style={{ "--i": i } as CSSProperties}>
                    <span className={styles.tile} aria-hidden="true">
                      <Icon size={20} strokeWidth={1.75} />
                    </span>
                    <span className={styles.text}>
                      <strong className={styles.rowTitle}>{h.title}</strong>
                      <span className={styles.rowLine}>{h.line}</span>
                    </span>
                  </li>
                );
              })}
            </ul>
          </div>
          <footer className={styles.actions}>
            <Button ref={gotIt} variant="primary" className={styles.btn} onClick={close}>
              Got it
            </Button>
            <Button
              variant="ghost"
              className={styles.btn}
              onClick={() => {
                close();
                navigate(href("/whats-new"));
              }}
            >
              See everything new
            </Button>
          </footer>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  );
}
