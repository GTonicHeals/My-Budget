import { ChevronRight, LogOut } from "lucide-react";
import type { ReactNode } from "react";
import { Link } from "react-router";
import { isAuthRedirect } from "../../api/client";
import { useSettings } from "../../api/queries";
import { useSetAutoLock, useSetDefaultBudgetView, useSetDefaultTxnBudget } from "../../api/settingsQueries";
import { useMonth } from "../../shell/MonthContext";
import { signOut } from "../../shell/nav";
import { initialsOf } from "../../ui/format";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import { ThemePicker } from "./ThemePicker";
import styles from "./SettingsPage.module.css";

const AUTOLOCK_COPY = "Lock next month's budget automatically every cycle, so your plan is set before the month begins.";
const VIEW_NOTE = "Choose whose budget Home and Budgets open to. You can always switch on the page.";

const ACCOUNT_LINKS = [
  { title: "Profile", sub: "Display name & preferences", href: "/Account/Manage" },
  { title: "Password", sub: "Change your password", href: "/Account/Manage/ChangePassword" },
  { title: "Two-factor auth", sub: "Authenticator & recovery codes", href: "/Account/Manage/TwoFactorAuthentication" },
  { title: "Email", sub: "Update your address", href: "/Account/Manage/Email" },
  { title: "Personal data", sub: "Download or delete your data", href: "/Account/Manage/PersonalData" },
];

function Panel({ id, title, hint, children }: { id: string; title: string; hint: string; children: ReactNode }) {
  return (
    <section className={styles.card} aria-labelledby={id}>
      <div className={styles.panelHead}>
        <h2 id={id} className={styles.h2}>{title}</h2>
        <span className={styles.hint}>{hint}</span>
      </div>
      {children}
    </section>
  );
}

function LinkRow({ title, sub, href, to }: { title: string; sub: string; href?: string; to?: string }) {
  const body = (
    <>
      <span className={styles.linkText}>
        <strong>{title}</strong> <span className={styles.muted}>{sub}</span>
      </span>
      <ChevronRight size={18} aria-hidden="true" />
    </>
  );
  return (
    <li>
      {to ? (
        <Link className={styles.linkRow} to={to}>{body}</Link>
      ) : (
        <a className={styles.linkRow} href={href}>{body}</a>
      )}
    </li>
  );
}

export function SettingsPage() {
  const settings = useSettings();
  const toast = useToast();
  const { href } = useMonth();
  const autoLock = useSetAutoLock();
  const setView = useSetDefaultBudgetView();
  const setTxn = useSetDefaultTxnBudget();

  const state = settings.data;
  const failed = settings.isError && !isAuthRedirect(settings.error) && !state;

  async function onAutoLock(enabled: boolean) {
    if (autoLock.isPending) return;
    try {
      await autoLock.mutateAsync(enabled);
      toast.success(enabled ? "Next month will lock automatically." : "Auto-lock turned off.");
    } catch (err) {
      showMutationError(toast, err, "change auto-lock");
    }
  }

  async function onView(value: string) {
    if (setView.isPending) return;
    try {
      await setView.mutateAsync(value || null);
      toast.success("Default budget saved");
    } catch (err) {
      showMutationError(toast, err, "save the default budget");
    }
  }

  async function onTxn(value: string) {
    if (setTxn.isPending) return;
    try {
      await setTxn.mutateAsync(value || null);
      toast.success(value ? "New transactions will go to the joint budget" : "New transactions will go to your budget");
    } catch (err) {
      showMutationError(toast, err, "save where new transactions go");
    }
  }

  const name = state ? (state.displayName ?? state.email?.split("@")[0] ?? "You") : "";

  return (
    <div className={styles.page}>
      <h1 className={styles.heading}>Settings</h1>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your settings.</p>
          <button type="button" className={styles.retry} onClick={() => void settings.refetch()}>
            Retry
          </button>
        </div>
      ) : !state ? (
        <div className={styles.column} aria-busy="true">
          <div className={styles.skeleton} aria-hidden="true" />
          <div className={styles.skeleton} aria-hidden="true" />
          <div className={styles.skeleton} aria-hidden="true" />
        </div>
      ) : (
        <div className={styles.column}>
          <Panel id="set-appearance" title="Appearance" hint="Theme">
            <ThemePicker />
          </Panel>

          <Panel id="set-budgeting" title="Budgeting" hint="Next month">
            <div className={styles.toggleRow}>
              <div className={styles.toggleMain}>
                <strong>Auto-lock next month's budget</strong>
                <span className={styles.muted}>{AUTOLOCK_COPY}</span>
              </div>
              <label className={styles.switch}>
                <input
                  type="checkbox"
                  role="switch"
                  aria-label="Auto-lock next month's budget"
                  checked={autoLock.isPending ? autoLock.variables : state.autoLockNextMonth}
                  disabled={autoLock.isPending}
                  onChange={(e) => void onAutoLock(e.target.checked)}
                />
              </label>
            </div>
          </Panel>

          {state.owners.length > 1 && (
            <Panel id="set-view" title="Default budget view" hint="Shared budgets">
              <p className={styles.muted}>{VIEW_NOTE}</p>
              <label className={styles.field}>
                <span>Opens to</span>
                <select
                  className={styles.select}
                  aria-label="Opens to"
                  value={(setView.isPending ? setView.variables : state.defaultBudgetOwnerId) ?? ""}
                  disabled={setView.isPending}
                  onChange={(e) => void onView(e.target.value)}
                >
                  <option value="">Myself</option>
                  {state.owners
                    .filter((o) => !o.isSelf)
                    .map((o) => (
                      <option key={o.ownerId} value={o.ownerId}>
                        {o.label}
                        {o.canEdit ? "" : " (view only)"}
                      </option>
                    ))}
                </select>
              </label>
              {!!state.jointBudgets?.length && (
                <label className={styles.field}>
                  <span>New transactions go to</span>
                  <select
                    className={styles.select}
                    aria-label="New transactions go to"
                    value={(setTxn.isPending ? setTxn.variables : state.defaultTransactionBudgetOwnerId) ?? ""}
                    disabled={setTxn.isPending}
                    onChange={(e) => void onTxn(e.target.value)}
                  >
                    <option value="">My budget</option>
                    {state.jointBudgets.map((o) => (
                      <option key={o.ownerId} value={o.ownerId}>
                        {o.label}’s budget (joint)
                      </option>
                    ))}
                  </select>
                </label>
              )}
            </Panel>
          )}

          <Panel id="set-account" title="Account & security" hint="Identity & sign-in">
            <div className={styles.identity}>
              <span className={styles.avatar} aria-hidden="true">{initialsOf(name)}</span>
              <div className={styles.identityText}>
                <strong>{name}</strong>
                {state.email && <span className={styles.muted}>{state.email}</span>}
              </div>
            </div>
            <ul className={styles.links}>
              {ACCOUNT_LINKS.map((l) => (
                <LinkRow key={l.href} {...l} />
              ))}
            </ul>
            <button
              type="button"
              className={styles.ghost}
              onClick={() => signOut().catch((e) => console.error("Sign out failed", e))}
            >
              <LogOut size={16} aria-hidden="true" /> Sign out
            </button>
          </Panel>

          <Panel id="set-about" title="About" hint="Budget">
            <div className={styles.about}>
              <strong>Budget</strong>
              <Link to={href("/whats-new")} className={styles.version}>
                Version {state.version}
              </Link>
            </div>
            <p className={styles.muted}>Simple monthly budgeting — set a budget per category and see what's left.</p>
            <ul className={styles.links}>
              <LinkRow title="What's new" sub="Release & change history" to={href("/whats-new")} />
            </ul>
          </Panel>
        </div>
      )}
    </div>
  );
}
