import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "./client";
import type { NextMonthLock } from "./types";

export function useSetAutoLock() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (enabled: boolean) =>
      api<NextMonthLock>("/settings/budget-autolock", { method: "POST", body: { enabled } }),
    onSuccess: async (data) => {
      qc.setQueryData(["budgetLock"], data);
      await qc.invalidateQueries({ queryKey: ["settings"] });
    },
  });
}

/** Refetches settings on success and on error so the select snaps back to the server value. */
function useOwnerSetting(path: string) {
  const qc = useQueryClient();
  const refresh = () => qc.invalidateQueries({ queryKey: ["settings"] });
  return useMutation({
    mutationFn: (ownerId: string | null) => api<void>(path, { method: "POST", body: { ownerId } }),
    onSuccess: refresh,
    onError: refresh,
  });
}

export const useSetDefaultBudgetView = () => useOwnerSetting("/settings/default-budget-view");
export const useSetDefaultTxnBudget = () => useOwnerSetting("/settings/default-transaction-budget");
