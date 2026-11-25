import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "./client";
import type { BugReport, BugReportInput, ChangelogResponse, MoneyWhatsNew } from "./types";

/** Static per deploy, so it never goes stale within a session. */
export function useChangelog() {
  return useQuery({
    queryKey: ["changelog"],
    queryFn: () => api<ChangelogResponse>("/changelog"),
    staleTime: Infinity,
  });
}

/** Has this account dismissed the current Budget version's launch card? Failure just means no card. */
export function useMoneyWhatsNew() {
  return useQuery({
    queryKey: ["moneyWhatsNew"],
    queryFn: () => api<MoneyWhatsNew>("/money/whats-new"),
    staleTime: Infinity,
    retry: false,
  });
}

export function useMarkWhatsNewSeen() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: () => api<void>("/money/whats-new/seen", { method: "POST" }),
    onSuccess: () =>
      qc.setQueryData<MoneyWhatsNew>(["moneyWhatsNew"], (old) => (old ? { ...old, seen: true } : old)),
  });
}

export function useBugReports() {
  return useQuery({ queryKey: ["bugReports"], queryFn: () => api<BugReport[]>("/bugreports") });
}

export function useCreateBugReport() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (input: BugReportInput) => api<void>("/bugreports", { method: "POST", body: input }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["bugReports"] }),
  });
}

export function useDeleteBugReport() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => api<void>(`/bugreports/${id}`, { method: "DELETE" }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["bugReports"] }),
  });
}
