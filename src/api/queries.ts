import { keepPreviousData, useMutation, useQuery, useQueryClient, type QueryClient } from "@tanstack/react-query";
import { api } from "./client";
import type {
  BudgetGroup,
  BudgetMonth,
  BudgetReport,
  Category,
  CategoryAdmin,
  CarryHistory,
  CategoryKind,
  CreateCategoryInput,
  NextMonthLock,
  RecurringState,
  SaveCarryPlanInput,
  SaveRecurringInput,
  SettingsState,
  SpendingAnalysis,
  ThemeChoice,
  TransactionInput,
  TransactionPage,
  UpcomingBill,
  UpdateCategoryInput,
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
    placeholderData: keepPreviousData,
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
        queryClient.invalidateQueries({ queryKey: ["budgetReport"] }),
        queryClient.invalidateQueries({ queryKey: ["reports"] }),
        queryClient.invalidateQueries({ queryKey: ["categoryActivity"] }),
      ]);
    },
  });
}

export function budgetReportKey(year: number, month: number, ownerId: string | null) {
  return ["budgetReport", year, month, ownerId ?? "self"] as const;
}

export function useBudgetReport(year: number, month: number, ownerId: string | null) {
  return useQuery({
    queryKey: budgetReportKey(year, month, ownerId),
    queryFn: () =>
      api<BudgetReport>(
        `/budget/report?year=${year}&month=${month}${ownerId ? `&ownerId=${encodeURIComponent(ownerId)}` : ""}`,
      ),
  });
}

export function carryHistoryKey(
  categoryId: number,
  year: number,
  month: number,
  ownerId: string | null,
  before: string | null,
) {
  return ["carryHistory", categoryId, year, month, ownerId ?? "self", before ?? "latest"] as const;
}

export function useCarryHistory(
  categoryId: number | null,
  year: number,
  month: number,
  ownerId: string | null,
  before: string | null,
) {
  return useQuery({
    queryKey: categoryId === null ? ["carryHistory", null] : carryHistoryKey(categoryId, year, month, ownerId, before),
    enabled: categoryId !== null,
    queryFn: () =>
      api<CarryHistory>(
        `/budget/carry-history?categoryId=${categoryId}&year=${year}&month=${month}` +
          `${ownerId ? `&ownerId=${encodeURIComponent(ownerId)}` : ""}` +
          `${before ? `&before=${encodeURIComponent(before)}` : ""}`,
      ),
  });
}

export function useSaveCarryPlan() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: ({ limitDollars, ...rest }: SaveCarryPlanInput) =>
      api<void>("/budget/carry-plan", { method: "POST", body: { ...rest, limit: limitDollars } }),
    onSuccess: async () => {
      await Promise.all([
        queryClient.invalidateQueries({ queryKey: ["budgetMonth"] }),
        queryClient.invalidateQueries({ queryKey: ["budgetReport"] }),
        queryClient.invalidateQueries({ queryKey: ["carryHistory"] }),
        queryClient.invalidateQueries({ queryKey: ["reports"] }),
        queryClient.invalidateQueries({ queryKey: ["categoryActivity"] }),
      ]);
    },
  });
}

export function useSetDefault() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({
      amountDollars,
      ...rest
    }: {
      categoryId: number;
      amountDollars: number;
      enableCarryOver: boolean;
      ownerId: string | null;
    }) => api<void>("/budget/default", { method: "POST", body: { ...rest, amount: amountDollars } }),
    onSuccess: () =>
      Promise.all([
        qc.invalidateQueries({ queryKey: ["budgetReport"] }),
        qc.invalidateQueries({ queryKey: ["budgetMonth"] }),
        qc.invalidateQueries({ queryKey: ["reports"] }),
        qc.invalidateQueries({ queryKey: ["categoryActivity"] }),
      ]),
  });
}

export function useCopyPrevious() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (input: { year: number; month: number; ownerId: string | null }) =>
      api<{ copied: number }>("/budget/copy-previous", { method: "POST", body: input }),
    onSuccess: () =>
      Promise.all([
        qc.invalidateQueries({ queryKey: ["budgetReport"] }),
        qc.invalidateQueries({ queryKey: ["budgetMonth"] }),
        qc.invalidateQueries({ queryKey: ["reports"] }),
        qc.invalidateQueries({ queryKey: ["categoryActivity"] }),
      ]),
  });
}

export function useBudgetLock(enabled: boolean) {
  return useQuery({ queryKey: ["budgetLock"], queryFn: () => api<NextMonthLock>("/budget/lock"), enabled });
}

export function useSetBudgetLock() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (lock: boolean) => api<NextMonthLock>("/budget/lock", { method: "POST", body: { lock } }),
    onSuccess: async (data) => {
      qc.setQueryData(["budgetLock"], data);
      await qc.invalidateQueries({ queryKey: ["settings"] });
    },
  });
}

export async function invalidateCategories(qc: QueryClient): Promise<void> {
  await Promise.all([
    qc.invalidateQueries({ queryKey: ["categoriesAll"] }),
    qc.invalidateQueries({ queryKey: ["categories"] }),
    qc.invalidateQueries({ queryKey: ["budgetReport"] }),
    qc.invalidateQueries({ queryKey: ["budgetMonth"] }),
    qc.invalidateQueries({ queryKey: ["transactions"] }),
    qc.invalidateQueries({ queryKey: ["recurring"] }),
  ]);
}

export function useAllCategories() {
  return useQuery({ queryKey: ["categoriesAll"], queryFn: () => api<CategoryAdmin[]>("/categories/all") });
}

export function useCreateCategory() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (input: CreateCategoryInput) => api<unknown>("/categories", { method: "POST", body: input }),
    onSuccess: () => invalidateCategories(qc),
  });
}

export function useUpdateCategory() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, input }: { id: number; input: UpdateCategoryInput }) =>
      api<void>(`/categories/${id}`, { method: "PUT", body: input }),
    onSuccess: () => invalidateCategories(qc),
  });
}

export function useArchiveCategory() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => api<void>(`/categories/${id}/archive`, { method: "POST" }),
    onSuccess: () => invalidateCategories(qc),
  });
}

export function useRestoreCategory() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => api<void>(`/categories/${id}/restore`, { method: "POST" }),
    onSuccess: () => invalidateCategories(qc),
  });
}

/** The budget sheet's "Show weekly" switch: flips at once in every cached report, rolls back on failure. */
export function useSetCategoryWeekly() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, showWeekly }: { id: number; showWeekly: boolean }) =>
      api<void>(`/categories/${id}/weekly`, { method: "POST", body: { showWeekly } }),
    onMutate: async ({ id, showWeekly }) => {
      await qc.cancelQueries({ queryKey: ["budgetReport"] });
      const prev = qc.getQueriesData<BudgetReport>({ queryKey: ["budgetReport"] });
      qc.setQueriesData<BudgetReport>({ queryKey: ["budgetReport"] }, (old) =>
        old && { ...old, rows: old.rows.map((r) => (r.categoryId === id ? { ...r, showWeekly } : r)) },
      );
      return { prev };
    },
    onError: (_err, _vars, ctx) => {
      for (const [key, data] of ctx?.prev ?? []) qc.setQueryData(key, data);
    },
    // The weekly numbers themselves are server-computed, so refetch either way.
    onSettled: () => invalidateCategories(qc),
  });
}

export function useSetCategoryGroup() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, group }: { id: number; group: BudgetGroup }) =>
      api<void>(`/categories/${id}/group`, { method: "POST", body: { group } }),
    onMutate: async ({ id, group }) => {
      await qc.cancelQueries({ queryKey: ["categoriesAll"] });
      const prev = qc.getQueryData<CategoryAdmin[]>(["categoriesAll"]);
      if (prev) {
        qc.setQueryData<CategoryAdmin[]>(
          ["categoriesAll"],
          prev.map((c) => (c.id === id ? { ...c, group } : c)),
        );
      }
      return { prev };
    },
    onError: (_err, _vars, ctx) => {
      if (ctx?.prev) qc.setQueryData(["categoriesAll"], ctx.prev);
    },
    onSettled: () => invalidateCategories(qc),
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
    qc.invalidateQueries({ queryKey: ["budgetReport"] }),
    qc.invalidateQueries({ queryKey: ["reports"] }),
    qc.invalidateQueries({ queryKey: ["categoryActivity"] }),
    // A transaction moves checking, which Goals and Accounts display.
    qc.invalidateQueries({ queryKey: ["accounts"] }),
    qc.invalidateQueries({ queryKey: ["savings"] }),
    qc.invalidateQueries({ queryKey: ["savingsHistory"] }),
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
