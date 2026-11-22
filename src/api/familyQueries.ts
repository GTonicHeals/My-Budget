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
