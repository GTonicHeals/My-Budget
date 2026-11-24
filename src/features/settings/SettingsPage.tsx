import { isAuthRedirect } from "../../api/client";
import { useSettings } from "../../api/queries";
import { useSetAutoLock, useSetDefaultBudgetView, useSetDefaultTxnBudget } from "../../api/settingsQueries";
import { useMonth } from "../../shell/MonthContext";
import { signOut } from "../../shell/nav";
import { Button } from "../../ui/Button";
import { initialsOf } from "../../ui/format";
import { ListRow } from "../../ui/ListRow";
import { PageHeader } from "../../ui/PageHeader";
import { Section } from "../../ui/Section";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import { ThemePicker } from "./ThemePicker";
import styles from "./SettingsPage.module.css";

const ACCOUNT_LINKS = [
  { title: "Profile", href: "/Account/Manage" },
  { title: "Password", href: "/Account/Manage/ChangePassword" },
  { title: "Two-factor auth", href: "/Account/Manage/TwoFactorAuthentication" },
  { title: "Email", href: "/Account/Manage/Email" },
  { title: "Personal data", href: "/Account/Manage/PersonalData" },
];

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
      <PageHeader title="Settings" />
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your settings.</p>
          <Button variant="secondary" onClick={() => void settings.refetch()}>
            Retry
          </Button>
        </div>
      ) : !state ? (
        <div className={styles.column} aria-busy="true">
          <div className={styles.skeleton} aria-hidden="true" />
          <div className={styles.skeleton} aria-hidden="true" />
          <div className={styles.skeleton} aria-hidden="true" />
        </div>
      ) : (
        <div className={styles.column}>
          <Section title="Appearance" aria-label="Appearance">
            <div className={styles.group}>
              <ThemePicker />
            </div>
          </Section>

          <Section title="Budgeting" aria-label="Budgeting">
            <div className={styles.group}>
              <ListRow
                title="Auto-lock next month"
                trailing={
                  <label className={styles.switch}>
                    <input
                      type="checkbox"
                      role="switch"
                      aria-label="Auto-lock next month"
                      checked={autoLock.isPending ? autoLock.variables : state.autoLockNextMonth}
                      disabled={autoLock.isPending}
                      onChange={(e) => void onAutoLock(e.target.checked)}
                    />
                  </label>
                }
              />
            </div>
          </Section>

          {state.owners.length > 1 && (
            <Section title="Default budget" aria-label="Default budget">
              <div className={styles.group}>
                <ListRow
                  title="Opens to"
                  trailing={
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
                  }
                />
                {!!state.jointBudgets?.length && (
                  <ListRow
                    title="New transactions"
                    trailing={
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
                    }
                  />
                )}
              </div>
            </Section>
          )}

          <Section title="Account" aria-label="Account">
            <div className={styles.group}>
              <ListRow
                leading={<span className={styles.avatar} aria-hidden="true">{initialsOf(name)}</span>}
                title={name}
                secondary={state.email ?? undefined}
              />
              {ACCOUNT_LINKS.map((l) => (
                <ListRow key={l.href} title={l.title} href={l.href} external chevron />
              ))}
              <ListRow
                title={<span className={styles.danger}>Sign out</span>}
                onClick={() => signOut().catch((e) => console.error("Sign out failed", e))}
              />
            </div>
          </Section>

          <Section title="About" aria-label="About">
            <div className={styles.group}>
              <ListRow title={`Version ${state.version}`} />
              <ListRow title="What's new" href={href("/whats-new")} chevron />
            </div>
          </Section>
        </div>
      )}
    </div>
  );
}
