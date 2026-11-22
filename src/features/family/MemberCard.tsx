import { CreditCard, Target, UserX, Wallet, X } from "lucide-react";
import type { ReactNode } from "react";
import type { FamilyMember, FamilyResource, ShareRole } from "../../api/types";
import { initialsOf } from "../../ui/format";
import { partnerSince, unshared } from "./family";
import styles from "./MemberCard.module.css";

export type MemberEvent =
  | { kind: "budgetRole"; role: ShareRole }
  | { kind: "revokeBudget" }
  | { kind: "grantGoal"; id: number }
  | { kind: "goalRole"; id: number; role: ShareRole }
  | { kind: "revokeGoal"; id: number }
  | { kind: "grantDebt"; id: number }
  | { kind: "revokeDebt"; id: number }
  | { kind: "removeAll" };

interface Props {
  member: FamilyMember;
  ownedSavings: FamilyResource[];
  ownedDebts: FamilyResource[];
  busy: boolean;
  onEvent(e: MemberEvent): void;
}

function RoleSelect({ label, role, busy, onChange }: { label: string; role: ShareRole; busy: boolean; onChange(r: ShareRole): void }) {
  if (role === "Owner") return <span className={styles.owner}>Owner</span>;
  return (
    <select className={`${styles.select} pm-tap`} aria-label={label} value={role} disabled={busy} onChange={(e) => onChange(e.target.value as ShareRole)}>
      <option value="Editor">Editor</option>
      <option value="Viewer">Viewer</option>
    </select>
  );
}

function RemoveButton({ label, busy, onClick }: { label: string; busy: boolean; onClick(): void }) {
  return (
    <button type="button" className={`${styles.icon} pm-tap`} aria-label={label} disabled={busy} onClick={onClick}>
      <X size={16} aria-hidden="true" />
    </button>
  );
}

function AddSelect({ label, placeholder, items, busy, onPick }: { label: string; placeholder: string; items: FamilyResource[]; busy: boolean; onPick(id: number): void }) {
  return (
    <select
      className={`${styles.select} pm-tap`}
      aria-label={label}
      value=""
      disabled={busy}
      onChange={(e) => {
        const id = Number(e.target.value);
        e.target.value = "";
        if (id) onPick(id);
      }}
    >
      <option value="">{placeholder}</option>
      {items.map((r) => (
        <option key={r.resourceId} value={r.resourceId}>
          {r.name}
        </option>
      ))}
    </select>
  );
}

function Row({ icon, title, children }: { icon: ReactNode; title: string; children: ReactNode }) {
  return (
    <section className={styles.row} aria-label={title}>
      <h3 className={styles.rowTitle}>
        {icon} {title}
      </h3>
      <div className={styles.rowBody}>{children}</div>
    </section>
  );
}

export function MemberCard({ member, ownedSavings, ownedDebts, busy, onEvent }: Props) {
  const name = member.memberDisplay;
  const freeGoals = unshared(ownedSavings, member.sharedSavings.map((s) => s.savingsAccountId));
  const freeDebts = unshared(ownedDebts, member.sharedDebts.map((d) => d.debtId));
  const noGoals = member.sharedSavings.length === 0 && freeGoals.length === 0;
  const noDebts = member.sharedDebts.length === 0 && freeDebts.length === 0;

  return (
    <article className={styles.card} aria-label={name}>
      <header className={styles.head}>
        <span className={styles.avatar} aria-hidden="true">
          {initialsOf(name)}
        </span>
        <div className={styles.who}>
          <strong className={styles.name} title={name}>
            {name}
          </strong>
          <span className={styles.since}>{partnerSince(member.memberSince)}</span>
        </div>
        <button type="button" className={`${styles.icon} pm-tap`} aria-label={`Remove all access for ${name}`} disabled={busy} onClick={() => onEvent({ kind: "removeAll" })}>
          <UserX size={18} aria-hidden="true" />
        </button>
      </header>

      <Row icon={<Wallet size={16} aria-hidden="true" />} title="Budget">
        {member.budgetRole ? (
          <span className={styles.line}>
            <RoleSelect label={`Budget role for ${name}`} role={member.budgetRole} busy={busy} onChange={(role) => onEvent({ kind: "budgetRole", role })} />
            <RemoveButton label={`Remove budget access for ${name}`} busy={busy} onClick={() => onEvent({ kind: "revokeBudget" })} />
          </span>
        ) : (
          <span className={styles.muted}>No access</span>
        )}
      </Row>

      <Row icon={<Target size={16} aria-hidden="true" />} title="Goals">
        {member.sharedSavings.map((s) => (
          <span key={s.savingsAccountId} className={styles.line}>
            <span className={styles.item}>{s.name}</span>
            <RoleSelect label={`Role on ${s.name} for ${name}`} role={s.role} busy={busy} onChange={(role) => onEvent({ kind: "goalRole", id: s.savingsAccountId, role })} />
            <RemoveButton label={`Remove ${s.name} access for ${name}`} busy={busy} onClick={() => onEvent({ kind: "revokeGoal", id: s.savingsAccountId })} />
          </span>
        ))}
        {freeGoals.length > 0 && (
          <AddSelect label={`Add goal access for ${name}`} placeholder="+ Add goal access…" items={freeGoals} busy={busy} onPick={(id) => onEvent({ kind: "grantGoal", id })} />
        )}
        {noGoals && <span className={styles.muted}>No access</span>}
      </Row>

      <Row icon={<CreditCard size={16} aria-hidden="true" />} title="Debts">
        {member.sharedDebts.length > 0 && (
          <span className={styles.chips}>
            {member.sharedDebts.map((d) => (
              <span key={d.debtId} className={styles.chip}>
                {d.name}
                <RemoveButton label={`Remove ${d.name} access for ${name}`} busy={busy} onClick={() => onEvent({ kind: "revokeDebt", id: d.debtId })} />
              </span>
            ))}
          </span>
        )}
        {freeDebts.length > 0 && (
          <AddSelect label={`Add debt access for ${name}`} placeholder="+ Add debt access…" items={freeDebts} busy={busy} onPick={(id) => onEvent({ kind: "grantDebt", id })} />
        )}
        {noDebts && <span className={styles.muted}>No access</span>}
      </Row>
    </article>
  );
}
