import type { ReactNode } from "react";
import { http, HttpResponse } from "msw";
import { act, renderHook, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, test, vi } from "vitest";
import { server } from "../test/server";
import { budgetReportFixture, carryHistoryFixture, categoriesAllFixture, lockFixture } from "../test/fixtures";
import {
  invalidateCategories,
  invalidateLedger,
  useBudgetReport,
  useCarryHistory,
  useCopyPrevious,
  useCreateCategory,
  useSaveCarryPlan,
  useSetBudgetLock,
  useSetCap,
  useSetCategoryGroup,
  useSetDefault,
  useAllCategories,
} from "./queries";
import type { CategoryAdmin, CreateCategoryInput, NextMonthLock } from "./types";

function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: ReactNode }) => (
    <QueryClientProvider client={client}>{children}</QueryClientProvider>
  );
  return { client, wrapper };
}

function csrf() {
  server.use(http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "tok" })));
}

describe("budget queries", () => {
  test("useBudgetReport hits /api/budget/report?year=2026&month=11 and adds &ownerId=u3 for a shared owner", async () => {
    const searches: string[] = [];
    server.use(
      http.get("/api/budget/report", ({ request }) => {
        searches.push(new URL(request.url).search);
        return HttpResponse.json(budgetReportFixture());
      }),
    );
    const own = renderHook(() => useBudgetReport(2026, 11, null), { wrapper: setup().wrapper });
    await waitFor(() => expect(own.result.current.isSuccess).toBe(true));
    const joint = renderHook(() => useBudgetReport(2026, 11, "u3"), { wrapper: setup().wrapper });
    await waitFor(() => expect(joint.result.current.isSuccess).toBe(true));
    expect(searches).toEqual(["?year=2026&month=11", "?year=2026&month=11&ownerId=u3"]);
  });

  test("useSetCap also refetches an active budget report", async () => {
    csrf();
    let gets = 0;
    server.use(
      http.get("/api/budget/report", () => {
        gets++;
        return HttpResponse.json(budgetReportFixture());
      }),
      http.post("/api/budget/cap", () => new HttpResponse(null, { status: 204 })),
    );
    const { wrapper } = setup();
    const report = renderHook(() => useBudgetReport(2026, 11, null), { wrapper });
    await waitFor(() => expect(report.result.current.isSuccess).toBe(true));
    expect(gets).toBe(1);
    const cap = renderHook(() => useSetCap(), { wrapper });
    await cap.result.current.mutateAsync({
      categoryId: 3,
      year: 2026,
      month: 11,
      limitDollars: 500,
      enableCarryOver: false,
      ownerId: null,
    });
    await waitFor(() => expect(gets).toBe(2));
  });

  test("useCarryHistory requests categoryId/year/month/ownerId/before", async () => {
    const searches: string[] = [];
    server.use(
      http.get("/api/budget/carry-history", ({ request }) => {
        searches.push(new URL(request.url).search);
        return HttpResponse.json(carryHistoryFixture());
      }),
    );
    const own = renderHook(() => useCarryHistory(3, 2026, 11, null, null), { wrapper: setup().wrapper });
    await waitFor(() => expect(own.result.current.isSuccess).toBe(true));
    const joint = renderHook(() => useCarryHistory(3, 2026, 11, "u3", "2026-07"), { wrapper: setup().wrapper });
    await waitFor(() => expect(joint.result.current.isSuccess).toBe(true));
    expect(searches).toEqual([
      "?categoryId=3&year=2026&month=11",
      "?categoryId=3&year=2026&month=11&ownerId=u3&before=2026-07",
    ]);
    const idle = renderHook(() => useCarryHistory(null, 2026, 11, null, null), { wrapper: setup().wrapper });
    expect(idle.result.current.fetchStatus).toBe("idle");
  });

  test("useSaveCarryPlan posts limit (not limitDollars) and invalidates budgetReport", async () => {
    csrf();
    let body: unknown = null;
    server.use(
      http.post("/api/budget/carry-plan", async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { client, wrapper } = setup();
    const spy = vi.spyOn(client, "invalidateQueries");
    const { result } = renderHook(() => useSaveCarryPlan(), { wrapper });
    await result.current.mutateAsync({
      categoryId: 3,
      year: 2026,
      month: 11,
      mode: "Pick",
      rangeFrom: null,
      rangeTo: null,
      months: [{ year: 2026, month: 10, treatment: "Count" }],
      limitDollars: 500,
      keepStart: true,
      ownerId: null,
    });
    expect(body).toEqual({
      categoryId: 3,
      year: 2026,
      month: 11,
      mode: "Pick",
      rangeFrom: null,
      rangeTo: null,
      months: [{ year: 2026, month: 10, treatment: "Count" }],
      limit: 500,
      keepStart: true,
      ownerId: null,
    });
    const keys = spy.mock.calls.map((c) => (c[0] as { queryKey: string[] }).queryKey[0]);
    expect(keys).toEqual(
      expect.arrayContaining(["budgetReport", "budgetMonth", "carryHistory", "reports", "categoryActivity"]),
    );
  });

  test("useSetDefault posts { categoryId: 4, amount: 0, enableCarryOver: false, ownerId: null } with X-CSRF-TOKEN", async () => {
    csrf();
    let seen: { token: string | null; body: unknown } | null = null;
    server.use(
      http.post("/api/budget/default", async ({ request }) => {
        seen = { token: request.headers.get("X-CSRF-TOKEN"), body: await request.json() };
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { result } = renderHook(() => useSetDefault(), { wrapper: setup().wrapper });
    await result.current.mutateAsync({ categoryId: 4, amountDollars: 0, enableCarryOver: false, ownerId: null });
    expect(seen).toEqual({
      token: "tok",
      body: { categoryId: 4, amount: 0, enableCarryOver: false, ownerId: null },
    });
  });

  test("useCopyPrevious posts { year: 2026, month: 11, ownerId: 'u3' } and returns { copied: 2 }", async () => {
    csrf();
    let body: unknown = null;
    server.use(
      http.post("/api/budget/copy-previous", async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ copied: 2 });
      }),
    );
    const { result } = renderHook(() => useCopyPrevious(), { wrapper: setup().wrapper });
    const res = await result.current.mutateAsync({ year: 2026, month: 11, ownerId: "u3" });
    expect(body).toEqual({ year: 2026, month: 11, ownerId: "u3" });
    expect(res).toEqual({ copied: 2 });
  });

  test("useSetBudgetLock(true) writes the returned lock into the ['budgetLock'] cache", async () => {
    csrf();
    let body: unknown = null;
    server.use(
      http.post("/api/budget/lock", async ({ request }) => {
        body = await request.json();
        return HttpResponse.json(lockFixture({ locked: true }));
      }),
    );
    const { client, wrapper } = setup();
    const { result } = renderHook(() => useSetBudgetLock(), { wrapper });
    await result.current.mutateAsync(true);
    expect(body).toEqual({ lock: true });
    expect(client.getQueryData<NextMonthLock>(["budgetLock"])).toEqual(lockFixture({ locked: true }));
  });

  test("useSetCategoryGroup moves the card in the cache at once and restores it on a 404", async () => {
    csrf();
    let release: () => void = () => {};
    const gate = new Promise<void>((r) => (release = r));
    server.use(
      http.get("/api/categories/all", () => HttpResponse.json(categoriesAllFixture())),
      http.post("/api/categories/5/group", async () => {
        await gate;
        return HttpResponse.json({ error: "gone" }, { status: 404 });
      }),
    );
    const { client, wrapper } = setup();
    const all = renderHook(() => useAllCategories(), { wrapper });
    await waitFor(() => expect(all.result.current.isSuccess).toBe(true));
    const group = () => client.getQueryData<CategoryAdmin[]>(["categoriesAll"])?.find((c) => c.id === 5)?.group;
    const mut = renderHook(() => useSetCategoryGroup(), { wrapper });
    let pending!: Promise<unknown>;
    act(() => {
      pending = mut.result.current.mutateAsync({ id: 5, group: "Goals" }).catch(() => undefined);
    });
    await waitFor(() => expect(group()).toBe("Goals"));
    release();
    await act(async () => {
      await pending;
    });
    await waitFor(() => expect(group()).toBe("Lifestyle"));
  });

  test("useCreateCategory posts the input and refetches ['categoriesAll']", async () => {
    csrf();
    let gets = 0;
    let body: unknown = null;
    server.use(
      http.get("/api/categories/all", () => {
        gets++;
        return HttpResponse.json(categoriesAllFixture());
      }),
      http.post("/api/categories", async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ id: 30 });
      }),
    );
    const { wrapper } = setup();
    const all = renderHook(() => useAllCategories(), { wrapper });
    await waitFor(() => expect(all.result.current.isSuccess).toBe(true));
    const input: CreateCategoryInput = {
      name: "Pets",
      kind: "Expense",
      group: "Lifestyle",
      colorHex: "#1baf7a",
      showWeekly: false,
    };
    const create = renderHook(() => useCreateCategory(), { wrapper });
    await create.result.current.mutateAsync(input);
    expect(body).toEqual(input);
    await waitFor(() => expect(gets).toBe(2));
  });

  describe("cache invalidation", () => {
    const keysOf = (spy: { mock: { calls: unknown[][] } }) =>
      spy.mock.calls.map((c) => (c[0] as { queryKey: string[] }).queryKey[0]);

    test("useSetDefault also invalidates reports and categoryActivity", async () => {
      csrf();
      server.use(http.post("/api/budget/default", () => new HttpResponse(null, { status: 204 })));
      const { client, wrapper } = setup();
      const spy = vi.spyOn(client, "invalidateQueries");
      const { result } = renderHook(() => useSetDefault(), { wrapper });
      await result.current.mutateAsync({ categoryId: 4, amountDollars: 5, enableCarryOver: false, ownerId: null });
      expect(keysOf(spy)).toEqual(expect.arrayContaining(["budgetReport", "budgetMonth", "reports", "categoryActivity"]));
    });

    test("useCopyPrevious also invalidates categoryActivity", async () => {
      csrf();
      server.use(http.post("/api/budget/copy-previous", () => HttpResponse.json({ copied: 1 })));
      const { client, wrapper } = setup();
      const spy = vi.spyOn(client, "invalidateQueries");
      const { result } = renderHook(() => useCopyPrevious(), { wrapper });
      await result.current.mutateAsync({ year: 2026, month: 11, ownerId: null });
      expect(keysOf(spy)).toEqual(expect.arrayContaining(["budgetReport", "budgetMonth", "reports", "categoryActivity"]));
    });

    test("invalidateLedger includes budgetReport; invalidateCategories includes recurring", async () => {
      const { client } = setup();
      const spy = vi.spyOn(client, "invalidateQueries");
      await invalidateLedger(client);
      expect(keysOf(spy)).toContain("budgetReport");
      expect(keysOf(spy)).toEqual(expect.arrayContaining(["accounts", "savings", "savingsHistory"]));
      spy.mockClear();
      await invalidateCategories(client);
      expect(keysOf(spy)).toContain("recurring");
    });
  });
});
