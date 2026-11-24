import { useQueryClient } from "@tanstack/react-query";
import { Send, Users, X } from "lucide-react";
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
import { Button } from "../../ui/Button";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { EmptyState } from "../../ui/EmptyState";
import { ListRow } from "../../ui/ListRow";
import { PageHeader } from "../../ui/PageHeader";
import { Section } from "../../ui/Section";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import {
  grantToast,
  inviteClears,
  inviteToast,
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
      <PageHeader title="Family" />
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
            <Section title="Members" count={state.members.length > 0 ? state.members.length : undefined}>
              {state.members.length === 0 ? (
                <EmptyState icon={<Users size={20} />} title="No partners yet" />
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
            </Section>
          </div>
          <div className={styles.side}>
            <Section title="Invite">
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
                <Button type="submit" icon={<Send size={16} />} disabled={sending}>
                  Send
                </Button>
              </form>
            </Section>
            {pending.length > 0 && (
              <Section title="Pending" count={pending.length}>
                {pending.map((p) => {
                  const rel = relExpiry(p.expiresAt);
                  return (
                    <ListRow
                      key={p.invitationId}
                      title={p.inviteeEmail}
                      secondary={rel === "expired" ? "Expired" : `Expires ${rel}`}
                      trailing={
                        <button
                          type="button"
                          className={`${styles.icon} pm-tap`}
                          aria-label={`Cancel invitation to ${p.inviteeEmail}`}
                          disabled={cancelling}
                          onClick={() => void onCancelInvite(p.invitationId, p.resourceType)}
                        >
                          <X size={16} aria-hidden="true" />
                        </button>
                      }
                    />
                  );
                })}
              </Section>
            )}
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
