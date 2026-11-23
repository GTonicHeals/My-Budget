import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "./client";
import type { FamilyMember, FamilyState, ResourceType, ShareRole, StatusResponse } from "./types";

export function useFamily() {
  return useQuery({ queryKey: ["family"], queryFn: () => api<FamilyState>("/family") });
}

/** Every family mutation refetches the hub on success and on error, so the UI snaps back to the server state. */
function useFamilyMutation<V, R = void>(path: string, body: (v: V) => unknown) {
  const qc = useQueryClient();
  const refresh = () => qc.invalidateQueries({ queryKey: ["family"] });
  return useMutation({
    mutationFn: (v: V) => api<R>(`/family/${path}`, { method: "POST", body: body(v) }),
    onSuccess: refresh,
    onError: refresh,
  });
}

/** Query keys that depend on whose budget the caller is looking at; they all change when a joint budget starts or ends. */
export const BUDGET_CONTEXT_KEYS = [
  "settings",
  "budgetMonth",
  "budgetReport",
  "reports",
  "categoryActivity",
  "transactions",
  "categories",
  "categoriesAll",
  "recurring",
  "upcomingBills",
  "budgetLock",
  "accounts",
  "savings",
];

/** Like useFamilyMutation, but also refreshes everything that depends on the active budget context. */
function useJointContextMutation<V, R = void>(path: string, body: (v: V) => unknown) {
  const qc = useQueryClient();
  const refresh = async () => {
    await Promise.all([
      qc.invalidateQueries({ queryKey: ["family"] }),
      ...BUDGET_CONTEXT_KEYS.map((k) => qc.invalidateQueries({ queryKey: [k] })),
    ]);
  };
  return useMutation({
    mutationFn: (v: V) => api<R>(`/family/joint/${path}`, { method: "POST", body: body(v) }),
    onSuccess: refresh,
    onError: () => qc.invalidateQueries({ queryKey: ["family"] }),
  });
}

const same = <V,>(v: V) => v;

export const useInvite = () => useFamilyMutation<string, StatusResponse>("invite", (email) => ({ email }));

export const useSetBudgetRole = () =>
  useFamilyMutation<{ memberUserId: string; role: ShareRole }>("budget-role", same);

export const useRevokeBudget = () =>
  useFamilyMutation<string>("budget-revoke", (memberUserId) => ({ memberUserId }));

export const useGrantSavings = () =>
  useFamilyMutation<{ savingsAccountId: number; memberUserId: string }, StatusResponse>(
    "savings-grant",
    ({ savingsAccountId, memberUserId }) => ({ savingsAccountId, memberUserId, role: "Editor" }),
  );

export const useSetSavingsRole = () =>
  useFamilyMutation<{ savingsAccountId: number; memberUserId: string; role: ShareRole }>("savings-role", same);

export const useRevokeSavings = () =>
  useFamilyMutation<{ savingsAccountId: number; memberUserId: string }>("savings-revoke", same);

export const useGrantDebt = () =>
  useFamilyMutation<{ debtId: number; memberUserId: string }, StatusResponse>("debt-grant", same);

export const useRevokeDebt = () =>
  useFamilyMutation<{ debtId: number; memberUserId: string }>("debt-revoke", same);

export const useCancelInvite = () =>
  useFamilyMutation<{ invitationId: string; resourceType: ResourceType }>("invite-cancel", same);

export const useProposeJoint = () =>
  useFamilyMutation<{ partnerUserId: string; useMyBudget: boolean }>("joint/propose", same);
export const useDeclineJoint = () => useFamilyMutation<void>("joint/decline", () => undefined);
export const useCancelJoint = () => useFamilyMutation<void>("joint/cancel", () => undefined);
export const useAcceptJoint = () => useJointContextMutation<void>("accept", () => undefined);
export const useLeaveJoint = () => useJointContextMutation<void>("leave", () => undefined);
export const useImportRecurring = () =>
  useJointContextMutation<void, { count: number }>("import-recurring", () => undefined);
/** `since` is a "yyyy-MM-dd" date. */
export const useImportTransactions = () =>
  useJointContextMutation<{ since: string }, { count: number }>("import-transactions", same);

/** Revokes budget, savings and debt access one call at a time. True only when every call succeeded. */
export async function removeAllAccess(m: FamilyMember): Promise<boolean> {
  const calls: [string, unknown][] = [];
  if (m.budgetRole) calls.push(["budget-revoke", { memberUserId: m.memberUserId }]);
  for (const s of m.sharedSavings)
    calls.push(["savings-revoke", { savingsAccountId: s.savingsAccountId, memberUserId: m.memberUserId }]);
  for (const d of m.sharedDebts)
    calls.push(["debt-revoke", { debtId: d.debtId, memberUserId: m.memberUserId }]);
  let ok = true;
  for (const [path, body] of calls) {
    try {
      await api<void>(`/family/${path}`, { method: "POST", body });
    } catch {
      ok = false;
    }
  }
  return ok;
}
