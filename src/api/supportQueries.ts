import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "./client";
import type { BugReport, BugReportInput, ChangelogResponse } from "./types";

/** Static per deploy, so it never goes stale within a session. */
export function useChangelog() {
  return useQuery({
    queryKey: ["changelog"],
    queryFn: () => api<ChangelogResponse>("/changelog"),
    staleTime: Infinity,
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
