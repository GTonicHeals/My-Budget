import { useQueryClient } from "@tanstack/react-query";
import { Send, X } from "lucide-react";
import { useRef, useState, type FormEvent } from "react";
import { isAuthRedirect } from "../../api/client";
import {
  removeAllAccess,
  useCancelInvite,
  useFamily,
  useGrantDebt,
  useGrantSavings,
  useInvite,
  useRevokeBudget,
  useRevokeDebt,
  useRevokeSavings,
  useSetBudgetRole,
  useSetSavingsRole,
} from "../../api/familyQueries";
import type { FamilyMember } from "../../api/types";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import {
  grantToast,
  inviteClears,
  inviteToast,
  partnerCount,
  relExpiry,
  REMOVE_ALL_FAILED,
  removeAllMessage,
  REVOKE_TOAST,
  roleToast,
  type Toast,
} from "./family";
import { JointBudgetCard } from "./JointBudgetCard";
import { MemberCard, type MemberEvent } from "./MemberCard";
import styles from "./FamilyPage.module.css";

const EMPTY_MEMBERS = "No partners yet. Send an invite — once they accept, manage their access here without another email.";
const INVITE_SUB = "They'll get a one-time link to co-manage your budget (Editor). Fine-tune their access below once they accept.";

export function FamilyPage() {
  const family = useFamily();
  const qc = useQueryClient();
  const toast = useToast();
  const invite = useInvite();
  const cancelInvite = useCancelInvite();
  const setBudgetRole = useSetBudgetRole();
  const revokeBudget = useRevokeBudget();
  const grantSavings = useGrantSavings();
  const setSavingsRole = useSetSavingsRole();
  const revokeSavings = useRevokeSavings();
  const grantDebt = useGrantDebt();
  const revokeDebt = useRevokeDebt();

  const [email, setEmail] = useState("");
  const [sending, setSending] = useState(false);
  const inviteBusy = useRef(false);
  const [busyMember, setBusyMember] = useState<string | null>(null);
  const memberBusy = useRef(false);

  const [confirm, setConfirm] = useState<FamilyMember | null>(null);
  // Keep the last confirm so the dialog copy doesn't flip while it closes.
  const lastConfirm = useRef<FamilyMember | null>(null);
  if (confirm) lastConfirm.current = confirm;
  const shown = confirm ?? lastConfirm.current;
  const [confirming, setConfirming] = useState(false);
  const cancelBusy = useRef(false);
  const [cancelling, setCancelling] = useState(false);

  const state = family.data;
  const failed = family.isError && !isAuthRedirect(family.error) && !state;

  function show(t: Toast) {
    if (t.tone === "success") toast.success(t.text);
    else toast.error(t.text);
  }

  async function onInvite(e: FormEvent) {
    e.preventDefault();
    if (inviteBusy.current) return;
    const value = email.trim();
    if (!value) {
      toast.error("Enter an email address.");
      return;
    }
    inviteBusy.current = true;
    setSending(true);
    try {
      const res = await invite.mutateAsync(value);
      show(inviteToast(res.status, value));
      if (inviteClears(res.status)) setEmail("");
    } catch (err) {
      showMutationError(toast, err, "send the invitation");
    } finally {
      inviteBusy.current = false;
      setSending(false);
    }
  }

  async function onCancelInvite(invitationId: string, resourceType: Parameters<typeof cancelInvite.mutateAsync>[0]["resourceType"]) {
    if (cancelBusy.current) return;
    cancelBusy.current = true;
    setCancelling(true);
    try {
      await cancelInvite.mutateAsync({ invitationId, resourceType });
      toast.success("Invitation cancelled.");
    } catch (err) {
      showMutationError(toast, err, "cancel the invitation");
    } finally {
      cancelBusy.current = false;
      setCancelling(false);
    }
  }

  async function onMemberEvent(m: FamilyMember, e: MemberEvent) {
    if (e.kind === "removeAll") {
      setConfirm(m);
      return;
    }
    if (memberBusy.current) return;
    memberBusy.current = true;
    setBusyMember(m.memberUserId);
    const id = m.memberUserId;
    const name = m.memberDisplay;
    try {
      switch (e.kind) {
        case "budgetRole":
          await setBudgetRole.mutateAsync({ memberUserId: id, role: e.role });
          toast.success(roleToast(name, e.role, "budget"));
          break;
        case "revokeBudget":
          await revokeBudget.mutateAsync(id);
          toast.success(REVOKE_TOAST.budget(name));
          break;
        case "grantGoal": {
          const res = await grantSavings.mutateAsync({ savingsAccountId: e.id, memberUserId: id });
          show(grantToast(res.status, name, "goal"));
          break;
        }
        case "goalRole":
          await setSavingsRole.mutateAsync({ savingsAccountId: e.id, memberUserId: id, role: e.role });
          toast.success(roleToast(name, e.role, "goal"));
          break;
        case "revokeGoal":
          await revokeSavings.mutateAsync({ savingsAccountId: e.id, memberUserId: id });
          toast.success(REVOKE_TOAST.goal);
          break;
        case "grantDebt": {
          const res = await grantDebt.mutateAsync({ debtId: e.id, memberUserId: id });
          show(grantToast(res.status, name, "debt"));
          break;
        }
        case "revokeDebt":
          await revokeDebt.mutateAsync({ debtId: e.id, memberUserId: id });
          toast.success(REVOKE_TOAST.debt);
          break;
      }
    } catch (err) {
      showMutationError(toast, err, "update family access");
    } finally {
      memberBusy.current = false;
      setBusyMember(null);
    }
  }

  async function onConfirmRemove() {
    if (!confirm || memberBusy.current) return;
    const m = confirm;
    memberBusy.current = true;
    setConfirming(true);
    setBusyMember(m.memberUserId);
    try {
      const ok = await removeAllAccess(m);
      await qc.invalidateQueries({ queryKey: ["family"] });
      if (ok) toast.success(`Removed ${m.memberDisplay}.`);
      else {
        console.error("Failed to remove partner access");
        toast.error(REMOVE_ALL_FAILED);
      }
    } catch (err) {
      showMutationError(toast, err, "remove access");
    } finally {
      memberBusy.current = false;
      setConfirming(false);
      setBusyMember(null);
      setConfirm(null);
    }
  }

  const pending = state?.pending ?? [];

  return (
    <div className={styles.page}>
      <h1 className={styles.heading}>Family</h1>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your family sharing.</p>
          <button type="button" className={styles.retry} onClick={() => void family.refetch()}>
            Retry
          </button>
        </div>
      ) : !state ? (
        <div className={styles.cols} aria-busy="true">
          <div className={styles.main}>
            <div className={styles.skeleton} aria-hidden="true" />
            <div className={styles.skeleton} aria-hidden="true" />
          </div>
          <div className={styles.side}>
            <div className={styles.skeleton} aria-hidden="true" />
          </div>
        </div>
      ) : (
        <div className={styles.cols}>
          <div className={styles.main}>
            <JointBudgetCard joint={state.joint} candidates={state.jointCandidates} />
            <div className={styles.panelHead}>
              <h2 className={styles.h2}>Members</h2>
              <span className={styles.hint}>{partnerCount(state.members.length)}</span>
            </div>
            {state.members.length === 0 ? (
              <p className={styles.empty}>{EMPTY_MEMBERS}</p>
            ) : (
              state.members.map((m) => (
                <MemberCard
                  key={m.memberUserId}
                  member={m}
                  ownedSavings={state.ownedSavings}
                  ownedDebts={state.ownedDebts}
                  busy={busyMember === m.memberUserId}
                  onEvent={(e) => void onMemberEvent(m, e)}
                />
              ))
            )}
          </div>
          <div className={styles.side}>
            <section className={styles.card}>
              <h2 className={styles.h2}>Invite a partner</h2>
              <p className={styles.sub}>{INVITE_SUB}</p>
              <form className={styles.form} onSubmit={(e) => void onInvite(e)} noValidate>
                <input
                  type="email"
                  className={styles.input}
                  aria-label="Partner's email"
                  placeholder="name@example.com"
                  autoComplete="off"
                  spellCheck={false}
                  value={email}
                  onChange={(e) => setEmail(e.target.value)}
                />
                <button type="submit" className={styles.btn} disabled={sending}>
                  <Send size={16} aria-hidden="true" /> Send
                </button>
              </form>
            </section>
            <section className={styles.card}>
              <h2 className={styles.h2}>{pending.length > 0 ? `Pending (${pending.length})` : "Pending"}</h2>
              {pending.length === 0 ? (
                <p className={styles.muted}>No invitations waiting.</p>
              ) : (
                <ul className={styles.pending}>
                  {pending.map((p) => {
                    const rel = relExpiry(p.expiresAt);
                    return (
                      <li key={p.invitationId} className={styles.pendRow}>
                        <div className={styles.pendInfo}>
                          <strong className={styles.email} title={p.inviteeEmail}>
                            {p.inviteeEmail}
                          </strong>
                          <span className={styles.expires}>{rel === "expired" ? "Expired" : `Expires ${rel}`}</span>
                        </div>
                        <button
                          type="button"
                          className={styles.icon}
                          aria-label={`Cancel invitation to ${p.inviteeEmail}`}
                          disabled={cancelling}
                          onClick={() => void onCancelInvite(p.invitationId, p.resourceType)}
                        >
                          <X size={16} aria-hidden="true" />
                        </button>
                      </li>
                    );
                  })}
                </ul>
              )}
            </section>
          </div>
        </div>
      )}
      <ConfirmDialog
        open={confirm !== null}
        title="Remove partner"
        message={shown ? removeAllMessage(shown.memberDisplay) : ""}
        confirmLabel="Remove"
        danger
        busy={confirming}
        onConfirm={() => void onConfirmRemove()}
        onCancel={() => setConfirm(null)}
      />
    </div>
  );
}
