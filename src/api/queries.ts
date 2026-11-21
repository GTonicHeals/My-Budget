import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "./client";
import type {
  BudgetMonth,
  SettingsState,
  SpendingAnalysis,
  ThemeChoice,
  TransactionPage,
  UpcomingBill,
} from "./types";
import { isBudgetFamily, themeMode } from "../theme/theme";

export function useSettings() {
  return useQuery({ queryKey: ["settings"], queryFn: () => api<SettingsState>("/settings") });
}

export function useSetTheme() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (theme: ThemeChoice) => api<void>("/settings/theme", { method: "POST", body: { theme } }),
    onSuccess: async (_data, theme) => {
      if (isBudgetFamily(theme)) {
        document.documentElement.dataset.theme = themeMode(theme);
        await queryClient.invalidateQueries({ queryKey: ["settings"] });
      } else {
        // Non-Budget themes live in the /app SPA.
        window.location.assign("/app");
      }
    },
  });
}

export function useBudgetMonth(year: number, month: number, ownerId: string | null) {
  return useQuery({
    queryKey: ["budgetMonth", year, month, ownerId ?? "self"],
    queryFn: () =>
      api<BudgetMonth>(
        `/budget/month?year=${year}&month=${month}${ownerId ? `&ownerId=${encodeURIComponent(ownerId)}` : ""}`,
      ),
  });
}

export function useUpcomingBills(enabled: boolean) {
  return useQuery({
    queryKey: ["upcomingBills"],
    queryFn: () => api<UpcomingBill[]>("/budget/upcoming-bills?days=45"),
    enabled,
  });
}

export function useReports(months: 3 | 6 | 12) {
  return useQuery({
    queryKey: ["reports", months],
    queryFn: () => api<SpendingAnalysis>(`/reports?months=${months}`),
  });
}

function pad2(n: number) {
  return String(n).padStart(2, "0");
}

export function useCategoryActivity(
  categoryId: number | null,
  year: number,
  month: number,
  ownerId: string | null,
) {
  return useQuery({
    queryKey: ["categoryActivity", categoryId, year, month, ownerId ?? "self"],
    enabled: categoryId !== null,
    queryFn: () => {
      const last = new Date(year, month, 0).getDate();
      const qs =
        `categoryId=${categoryId}&dateFrom=${year}-${pad2(month)}-01&dateTo=${year}-${pad2(month)}-${pad2(last)}` +
        `&pageSize=100${ownerId ? `&ownerId=${encodeURIComponent(ownerId)}` : ""}`;
      return api<TransactionPage>(`/transactions?${qs}`);
    },
  });
}

export interface SetCapInput {
  categoryId: number;
  year: number;
  month: number;
  limitDollars: number;
  enableCarryOver: boolean;
  ownerId: string | null;
}

export function useSetCap() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ limitDollars, ...rest }: SetCapInput) =>
      api<void>("/budget/cap", { method: "POST", body: { ...rest, limit: limitDollars } }),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ["budgetMonth"] }),
        queryClient.invalidateQueries({ queryKey: ["reports"] }),
        queryClient.invalidateQueries({ queryKey: ["categoryActivity"] }),
      ]);
    },
  });
}
