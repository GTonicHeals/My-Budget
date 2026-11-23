import { useRef, useState } from "react";
import {
  useAcceptJoint,
  useCancelJoint,
  useDeclineJoint,
  useImportRecurring,
  useImportTransactions,
  useLeaveJoint,
  useProposeJoint,
} from "../../api/familyQueries";
import type { FamilyJoint, JointCandidate } from "../../api/types";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { formatShortDate, todayIso } from "../../ui/dates";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import { firstOfMonth, JOINT_COPY as C, recurringItems } from "./family";
import styles from "./JointBudgetCard.module.css";

interface Props {
  joint: FamilyJoint | null;
  candidates: JointCandidate[] | null;
}

export function JointBudgetCard({ joint, candidates }: Props) {
  const toast = useToast();
  const propose = useProposeJoint();
  const accept = useAcceptJoint();
  const decline = useDeclineJoint();
  const cancel = useCancelJoint();
  const leave = useLeaveJoint();
  const importRecurring = useImportRecurring();
  const importTransactions = useImportTransactions();

  const busyRef = useRef(false);
  const [busy, setBusy] = useState(false);
  const [partnerId, setPartnerId] = useState("");
  const [useMine, setUseMine] = useState(true);
  const [since, setSince] = useState(() => firstOfMonth(new Date()));
  const defaultSince = firstOfMonth(new Date());
  const [confirmLeave, setConfirmLeave] = useState(false);

  async function run(action: () => Promise<string>) {
    if (busyRef.current) return;
    busyRef.current = true;
    setBusy(true);
    try {
      toast.success(await action());
    } catch (err) {
      showMutationError(toast, err, "update the joint budget");
    } finally {
      busyRef.current = false;
      setBusy(false);
    }
  }

  const list = candidates ?? [];
  const chosenId = partnerId || list[0]?.userId || "";
  const chosen = list.find((c) => c.userId === chosenId);

  let body;
  if (!joint) {
    body =
      list.length === 0 ? (
        <p className={styles.text}>{C.inviteFirst}</p>
      ) : (
        <>
          <p className={styles.text}>{C.intro}</p>
          <label className={styles.field}>
            <span className={styles.label}>Partner</span>
            <select
              className={styles.control}
              aria-label="Partner"
              value={chosenId}
              onChange={(e) => setPartnerId(e.target.value)}
            >
              {list.map((c) => (
                <option key={c.userId} value={c.userId}>
                  {c.name}
                </option>
              ))}
            </select>
          </label>
          <div role="radiogroup" aria-label="Whose budget becomes the joint one" className={styles.radios}>
            <label className={styles.radio}>
              <input type="radio" name="joint-whose" checked={useMine} onChange={() => setUseMine(true)} />
              Mine
            </label>
            <label className={styles.radio}>
              <input type="radio" name="joint-whose" checked={!useMine} onChange={() => setUseMine(false)} />
              {`${chosen?.name ?? "Partner"}'s`}
            </label>
          </div>
          <p className={styles.warn}>{C.setAside}</p>
          <div className={styles.row}>
            <button
              type="button"
              className={styles.primary}
              disabled={busy || !chosenId}
              onClick={() =>
                void run(async () => {
                  await propose.mutateAsync({ partnerUserId: chosenId, useMyBudget: useMine });
                  return C.proposed;
                })
              }
            >
              Propose joint budget
            </button>
          </div>
        </>
      );
  } else if (joint.status === "Proposed") {
    body = joint.proposedByMe ? (
      <>
        <p className={styles.text}>{C.waiting(joint.partnerName)}</p>
        <div className={styles.row}>
          <button
            type="button"
            className={styles.ghost}
            disabled={busy}
            onClick={() =>
              void run(async () => {
                await cancel.mutateAsync();
                return C.cancelled;
              })
            }
          >
            Cancel request
          </button>
        </div>
      </>
    ) : (
      <>
        <p className={styles.text}>{C.wants(joint.partnerName)}</p>
        <div className={styles.row}>
          <button
            type="button"
            className={styles.primary}
            disabled={busy}
            onClick={() =>
              void run(async () => {
                await accept.mutateAsync();
                return C.accepted;
              })
            }
          >
            Accept
          </button>
          <button
            type="button"
            className={styles.ghost}
            disabled={busy}
            onClick={() =>
              void run(async () => {
                await decline.mutateAsync();
                return C.declined;
              })
            }
          >
            Decline
          </button>
        </div>
      </>
    );
  } else {
    const showRecurring = !joint.ledgerIsMine && joint.personalRecurringCount > 0;
    body = (
      <>
        <p className={styles.text}>{C.active(joint.partnerName)}</p>
        {showRecurring && (
          <div className={styles.row}>
            <button
              type="button"
              className={styles.ghost}
              disabled={busy}
              onClick={() =>
                void run(async () => {
                  const res = await importRecurring.mutateAsync();
                  return C.broughtRecurring(res.count);
                })
              }
            >
              {`Bring my ${recurringItems(joint.personalRecurringCount)}`}
            </button>
          </div>
        )}
        {!joint.ledgerIsMine && (
          <div className={styles.row}>
            <input
              type="date"
              className={styles.date}
              aria-label="Bring transactions since"
              value={since}
              max={todayIso()}
              onChange={(e) => setSince(e.target.value)}
            />
            <button
              type="button"
              className={styles.ghost}
              disabled={busy || !since}
              onClick={() =>
                void run(async () => {
                  const res = await importTransactions.mutateAsync({ since });
                  return C.broughtTransactions(res.count);
                })
              }
            >
              Bring them in
            </button>
            {since === defaultSince && (
              <span className={styles.hint}>
                {`${joint.personalTransactionCountThisMonth} since ${formatShortDate(since)}`}
              </span>
            )}
          </div>
        )}
        <div className={styles.row}>
          <button type="button" className={styles.danger} disabled={busy} onClick={() => setConfirmLeave(true)}>
            Leave
          </button>
        </div>
      </>
    );
  }

  return (
    <section className={styles.card} aria-label={C.title}>
      {joint?.status !== "Active" && <h2 className={styles.h2}>{C.title}</h2>}
      {body}
      <ConfirmDialog
        open={confirmLeave}
        title="Leave joint budget"
        message={joint ? C.leaveConfirm(joint.ledgerIsMine, joint.partnerName) : ""}
        confirmLabel="Leave budget"
        danger
        busy={busy}
        onConfirm={() => {
          setConfirmLeave(false);
          void run(async () => {
            await leave.mutateAsync();
            return C.left;
          });
        }}
        onCancel={() => setConfirmLeave(false)}
      />
    </section>
  );
}
