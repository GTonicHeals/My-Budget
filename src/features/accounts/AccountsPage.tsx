import { Scale } from "lucide-react";
import { useId, useState } from "react";
import { useAccounts } from "../../api/balanceQueries";
import { isAuthRedirect } from "../../api/client";
import type { SavingsAccount } from "../../api/types";
import { formatMoney, plural } from "../../ui/format";
import { KpiTiles } from "../../ui/KpiTiles";
import { accountCard, accountKpis, signedMoney } from "./accounts";
import styles from "./AccountsPage.module.css";
import { ReconcileSheet } from "./ReconcileSheet";

function AccountCardView({ p, shared }: { p: SavingsAccount; shared: boolean }) {
  const c = accountCard(p, shared);
  return (
    <article className={styles.card}>
      <div className={styles.cardTop}>
        <span className={styles.cardName}>{c.name}</span>
        {c.shared && <span className={styles.tag}>Shared</span>}
      </div>
      <span className={styles.cardBalance}>{c.balanceText}</span>
      {c.barPct !== null && (
        <div className={styles.bar} role="progressbar" aria-label={`${c.name} progress`} aria-valuemin={0} aria-valuemax={100} aria-valuenow={c.barPct}>
          <div className={`${styles.fill} ${c.done ? styles.fillDone : ""}`} style={{ width: `${c.barPct}%` }} />
        </div>
      )}
      <span className={styles.cardMeta}>{c.meta}</span>
    </article>
  );
}

export function AccountsPage() {
  const accounts = useAccounts();
  const sharedHeadingId = useId();
  const [reconcile, setReconcile] = useState(false);

  const state = accounts.data;
  const failed = accounts.isError && !isAuthRedirect(accounts.error) && !state;

  return (
    <div className={styles.page}>
      <h1 className={styles.heading}>Accounts</h1>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your accounts.</p>
          <button type="button" className={`${styles.retry} pm-tap`} onClick={() => void accounts.refetch()}>
            Retry
          </button>
        </div>
      ) : !state ? (
        <div className={styles.body} aria-busy="true">
          <div className={styles.skeleton} style={{ height: 96 }} aria-hidden="true" />
          <div className={styles.skeleton} style={{ height: 220 }} aria-hidden="true" />
        </div>
      ) : (
        <>
          <KpiTiles label="Account totals" tiles={accountKpis(state)} />
          <div className={styles.layout}>
            <section className={styles.panel}>
              <div className={styles.panelHead}>
                <h2 className={styles.h2}>Savings goals</h2>
                {state.owned.length > 0 && (
                  <span className={styles.hint}>
                    {state.owned.length} {plural(state.owned.length, "goal", "goals")}
                  </span>
                )}
              </div>
              {state.owned.length === 0 ? (
                <p className={styles.empty}>No savings goals yet.</p>
              ) : (
                <div className={styles.grid}>
                  {state.owned.map((p) => (
                    <AccountCardView key={p.id} p={p} shared={false} />
                  ))}
                </div>
              )}
              {state.shared.length > 0 && (
                <section className={styles.shared} aria-labelledby={sharedHeadingId}>
                  <div className={styles.panelHead}>
                    <h3 id={sharedHeadingId} className={styles.h3}>
                      Shared with me
                    </h3>
                    <span className={styles.hint}>not in total assets</span>
                  </div>
                  <div className={styles.grid}>
                    {state.shared.map((p) => (
                      <AccountCardView key={p.id} p={p} shared />
                    ))}
                  </div>
                </section>
              )}
            </section>
            <section className={`${styles.panel} ${styles.checking}`}>
              <h2 className={styles.h2}>Checking</h2>
              <span className={`${styles.big} ${state.checkingMinor >= 0 ? styles.pos : styles.over}`}>{signedMoney(state.checkingMinor)}</span>
              <p className={styles.sub}>Lifetime income − expenses − transfers to savings</p>
              <dl className={styles.dl}>
                <div className={styles.row}>
                  <dt>Lifetime income</dt>
                  <dd className={styles.pos}>{formatMoney(state.lifetimeIncomeMinor)}</dd>
                </div>
                <div className={styles.row}>
                  <dt>Lifetime expenses</dt>
                  <dd className={styles.over}>{formatMoney(state.lifetimeExpenseMinor)}</dd>
                </div>
                <div className={styles.row}>
                  <dt>Net to savings</dt>
                  <dd>{formatMoney(state.netToSavingsMinor)}</dd>
                </div>
              </dl>
              <button type="button" className={`${styles.soft} pm-tap`} onClick={() => setReconcile(true)}>
                <Scale size={16} aria-hidden="true" /> Reconcile checking
              </button>
            </section>
          </div>
        </>
      )}
      <ReconcileSheet target={reconcile && state ? { kind: "checking", currentMinor: state.checkingMinor } : null} onClose={() => setReconcile(false)} />
    </div>
  );
}
