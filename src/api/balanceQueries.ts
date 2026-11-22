import { useMutation, useQuery, useQueryClient, type QueryClient } from "@tanstack/react-query";
import { api } from "./client";
import { invalidateLedger } from "./queries";
import type {
  AccountsState,
  AdjustGoalInput,
  DebtInput,
  DebtPayment,
  DebtState,
  GoalInput,
  PaymentInput,
  ReconcileInput,
  SavingsContribution,
  SavingsState,
  TransferInput,
} from "./types";

export type ReconcileTarget =
  | { kind: "checking"; currentMinor: number }
  | { kind: "savings" | "debt"; id: number; name: string; currentMinor: number };

export function useSavings() {
  return useQuery({ queryKey: ["savings"], queryFn: () => api<SavingsState>("/savings") });
}

export function useSavingsHistory(id: number, enabled: boolean) {
  return useQuery({
    queryKey: ["savingsHistory", id],
    queryFn: () => api<SavingsContribution[]>(`/savings/${id}/contributions`),
    enabled,
  });
}

export function useDebts() {
  return useQuery({ queryKey: ["debts"], queryFn: () => api<DebtState>("/debts") });
}

export function useDebtHistory(id: number, enabled: boolean) {
  return useQuery({
    queryKey: ["debtHistory", id],
    queryFn: () => api<DebtPayment[]>(`/debts/${id}/payments`),
    enabled,
  });
}

export function useAccounts() {
  return useQuery({ queryKey: ["accounts"], queryFn: () => api<AccountsState>("/accounts") });
}

export async function invalidateBalances(qc: QueryClient): Promise<void> {
  await Promise.all([
    // savings, savingsHistory and accounts are invalidated once, by invalidateLedger (avoids duplicate refetches).
    ...["debts", "debtHistory", "recurring", "upcomingBills"].map((k) =>
      qc.invalidateQueries({ queryKey: [k] }),
    ),
    invalidateLedger(qc),
  ]);
}

function useBalanceMutation<V>(fn: (v: V) => Promise<unknown>) {
  const qc = useQueryClient();
  return useMutation({ mutationFn: fn, onSuccess: () => invalidateBalances(qc) });
}

const send = (path: string, method: "POST" | "PUT" | "DELETE", body?: unknown) =>
  api<void>(path, { method, ...(body === undefined ? {} : { body }) });

export const useCreateGoal = () => useBalanceMutation((i: GoalInput) => send("/savings", "POST", i));
export const useUpdateGoal = () =>
  useBalanceMutation(({ id, input }: { id: number; input: GoalInput }) => send(`/savings/${id}`, "PUT", input));
export const useAdjustGoal = () =>
  useBalanceMutation(({ id, input }: { id: number; input: AdjustGoalInput }) =>
    send(`/savings/${id}/adjust`, "POST", input),
  );
export const useUpdateContribution = () =>
  useBalanceMutation(({ id, input }: { id: number; input: AdjustGoalInput }) =>
    send(`/savings/contributions/${id}`, "PUT", input),
  );
export const useTransfer = () => useBalanceMutation((i: TransferInput) => send("/savings/transfer", "POST", i));
export const useArchiveGoal = () => useBalanceMutation((id: number) => send(`/savings/${id}/archive`, "POST"));
export const useRestoreGoal = () => useBalanceMutation((id: number) => send(`/savings/${id}/restore`, "POST"));
export const useDeleteGoal = () => useBalanceMutation((id: number) => send(`/savings/${id}`, "DELETE"));

export const useCreateDebt = () => useBalanceMutation((i: DebtInput) => send("/debts", "POST", i));
export const useUpdateDebt = () =>
  useBalanceMutation(({ id, input }: { id: number; input: DebtInput }) => send(`/debts/${id}`, "PUT", input));
export const usePayDebt = () =>
  useBalanceMutation(({ id, input }: { id: number; input: PaymentInput }) =>
    send(`/debts/${id}/pay`, "POST", input),
  );
export const useUpdatePayment = () =>
  useBalanceMutation(({ id, input }: { id: number; input: PaymentInput }) =>
    send(`/debts/payments/${id}`, "PUT", input),
  );
export const useArchiveDebt = () => useBalanceMutation((id: number) => send(`/debts/${id}/archive`, "POST"));
export const useRestoreDebt = () => useBalanceMutation((id: number) => send(`/debts/${id}/restore`, "POST"));

export const useReconcile = () =>
  useBalanceMutation(({ target, input }: { target: ReconcileTarget; input: ReconcileInput }) => {
    const path =
      target.kind === "checking"
        ? "/accounts/reconcile-checking"
        : target.kind === "savings"
          ? `/savings/${target.id}/reconcile`
          : `/debts/${target.id}/reconcile`;
    return send(path, "POST", input);
  });
