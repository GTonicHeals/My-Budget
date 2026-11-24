import { Scale } from "lucide-react";
import { useState } from "react";
import { useAccounts } from "../../api/balanceQueries";
import { isAuthRedirect } from "../../api/client";
import { Button } from "../../ui/Button";
import { formatMoney, plural } from "../../ui/format";
import { ListRow } from "../../ui/ListRow";
import { PageHeader } from "../../ui/PageHeader";
import { Section } from "../../ui/Section";
import { signedMoney } from "./accounts";
import styles from "./AccountsPage.module.css";
import { ReconcileSheet } from "./ReconcileSheet";

export function AccountsPage() {
  const accounts = useAccounts();
  const [reconcile, setReconcile] = useState(false);

  const state = accounts.data;
  const failed = accounts.isError && !isAuthRedirect(accounts.error) && !state;

  return (
    <div className={styles.page}>
      <PageHeader title="Accounts" />
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your accounts.</p>
          <Button variant="secondary" size="sm" onClick={() => void accounts.refetch()}>
            Retry
          </Button>
        </div>
      ) : !state ? (
        <div aria-busy="true">
          <div className={styles.skeleton} style={{ height: 88 }} aria-hidden="true" />
          <div className={styles.skeleton} style={{ height: 180 }} aria-hidden="true" />
        </div>
      ) : (
        <>
          <section className={styles.hero} aria-label="Net worth">
            <p className={styles.label}>Net worth</p>
            <p className={`${styles.big} num`}>{formatMoney(state.netWorthMinor, { cents: "auto", sign: state.netWorthMinor < 0 })}</p>
          </section>
          <div className={styles.group}>
            <ListRow title="Checking" trailing={signedMoney(state.checkingMinor)} />
            <ListRow
              title="Savings"
              secondary={`${state.owned.length} ${plural(state.owned.length, "goal", "goals")}`}
              trailing={formatMoney(state.savingsTotalMinor)}
              href="/goals"
              chevron
            />
            {state.debtTotalMinor > 0 && (
              <ListRow title="Debts" trailing={`−${formatMoney(state.debtTotalMinor)}`} href="/debts" chevron />
            )}
          </div>
          <Section
            title="Checking"
            action={
              <Button variant="secondary" size="sm" icon={<Scale size={16} />} aria-label="Reconcile checking" onClick={() => setReconcile(true)}>
                Reconcile
              </Button>
            }
          >
            <div className={styles.group}>
              <ListRow title="Lifetime income" trailing={formatMoney(state.lifetimeIncomeMinor)} />
              <ListRow title="Lifetime expenses" trailing={formatMoney(state.lifetimeExpenseMinor)} />
              <ListRow title="Net to savings" trailing={formatMoney(state.netToSavingsMinor)} />
            </div>
          </Section>
          {state.shared.length > 0 && (
            <Section title="Shared with me" count={state.shared.length}>
              <div className={styles.group}>
                {state.shared.map((p) => (
                  <ListRow key={p.id} title={p.name} trailing={formatMoney(p.balanceMinor)} />
                ))}
              </div>
            </Section>
          )}
        </>
      )}
      <ReconcileSheet target={reconcile && state ? { kind: "checking", currentMinor: state.checkingMinor } : null} onClose={() => setReconcile(false)} />
    </div>
  );
}
