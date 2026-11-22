import { keepPreviousData, useMutation, useQuery, useQueryClient, type QueryClient } from "@tanstack/react-query";
import { api } from "./client";
import type {
  BudgetMonth,
  Category,
  CategoryKind,
  RecurringState,
  SaveRecurringInput,
  SettingsState,
  SpendingAnalysis,
  ThemeChoice,
  TransactionInput,
  TransactionPage,
  UpcomingBill,
} from "./types";
import { monthBounds } from "../ui/dates";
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
      const { from, to } = monthBounds(year, month);
      const qs =
        `categoryId=${categoryId}&dateFrom=${from}&dateTo=${to}` +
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

export type SortColumn = "Date" | "Description" | "Amount";
export type SortDir = "asc" | "desc";

export interface TxnQuery {
  page: number;
  pageSize: number;
  sort: SortColumn;
  dir: SortDir;
  search: string;
  categoryId: number | null;
  kind: CategoryKind | null;
  dateFrom: string;
  dateTo: string;
  ownerId: string | null;
}

export function transactionsPath(q: TxnQuery): string {
  let p = `/transactions?page=${q.page}&pageSize=${q.pageSize}&sort=${q.sort}&dir=${q.dir}`;
  if (q.search) p += `&search=${encodeURIComponent(q.search)}`;
  if (q.categoryId !== null) p += `&categoryId=${q.categoryId}`;
  if (q.kind) p += `&kind=${q.kind}`;
  if (q.dateFrom) p += `&dateFrom=${q.dateFrom}`;
  if (q.dateTo) p += `&dateTo=${q.dateTo}`;
  if (q.ownerId) p += `&ownerId=${encodeURIComponent(q.ownerId)}`;
  return p;
}

export function useCategories(ownerId: string | null) {
  return useQuery({
    queryKey: ["categories", ownerId ?? "self"],
    queryFn: () => api<Category[]>(`/categories${ownerId ? `?ownerId=${encodeURIComponent(ownerId)}` : ""}`),
    staleTime: 60_000,
  });
}

export function useTransactions(q: TxnQuery) {
  const path = transactionsPath(q);
  return useQuery({
    queryKey: ["transactions", path],
    queryFn: () => api<TransactionPage>(path),
    placeholderData: keepPreviousData,
  });
}

export async function invalidateLedger(qc: QueryClient): Promise<void> {
  await Promise.all([
    qc.invalidateQueries({ queryKey: ["transactions"] }),
    qc.invalidateQueries({ queryKey: ["budgetMonth"] }),
    qc.invalidateQueries({ queryKey: ["reports"] }),
    qc.invalidateQueries({ queryKey: ["categoryActivity"] }),
  ]);
}

export function useSaveTransaction() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, input }: { id: number | null; input: TransactionInput }) =>
      id
        ? api<void>(`/transactions/${id}`, { method: "PUT", body: input })
        : api<void>("/transactions", { method: "POST", body: input }),
    onSuccess: () => invalidateLedger(qc),
  });
}

export function useDeleteTransaction() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, ownerId }: { id: number; ownerId: string | null }) =>
      api<void>(`/transactions/${id}${ownerId ? `?ownerId=${encodeURIComponent(ownerId)}` : ""}`, {
        method: "DELETE",
      }),
    onSuccess: () => invalidateLedger(qc),
  });
}

async function invalidateRecurring(qc: QueryClient): Promise<void> {
  await Promise.all([
    qc.invalidateQueries({ queryKey: ["recurring"] }),
    qc.invalidateQueries({ queryKey: ["upcomingBills"] }),
    invalidateLedger(qc),
  ]);
}

export function useRecurring() {
  return useQuery({ queryKey: ["recurring"], queryFn: () => api<RecurringState>("/recurring") });
}

export function useSaveRecurring() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, input }: { id: number | null; input: SaveRecurringInput }) =>
      id
        ? api<void>(`/recurring/${id}`, { method: "PUT", body: input })
        : api<void>("/recurring", { method: "POST", body: input }),
    onSuccess: () => invalidateRecurring(qc),
  });
}

export function useToggleRecurring() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, isActive }: { id: number; isActive: boolean }) =>
      api<void>(`/recurring/${id}/toggle`, { method: "POST", body: { isActive } }),
    // onSettled so a failed toggle snaps the switch back to the server state.
    onSettled: () => invalidateRecurring(qc),
  });
}

export function useDeleteRecurring() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => api<void>(`/recurring/${id}`, { method: "DELETE" }),
    onSuccess: () => invalidateRecurring(qc),
  });
}
