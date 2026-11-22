import type { ReactNode } from "react";
import { http, HttpResponse } from "msw";
import { renderHook, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, test } from "vitest";
import { server } from "../test/server";
import { categoriesFixture, recurringFixture, txnPageFixture } from "../test/fixtures";
import {
  transactionsPath,
  useCategories,
  useDeleteRecurring,
  useDeleteTransaction,
  useRecurring,
  useSaveRecurring,
  useSaveTransaction,
  useToggleRecurring,
  useTransactions,
  type TxnQuery,
} from "./queries";
import type { TransactionInput } from "./types";

function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: ReactNode }) => (
    <QueryClientProvider client={client}>{children}</QueryClientProvider>
  );
  return wrapper;
}

const base: TxnQuery = {
  page: 0,
  pageSize: 25,
  sort: "Date",
  dir: "desc",
  search: "",
  categoryId: null,
  kind: null,
  dateFrom: "2026-11-01",
  dateTo: "2026-11-30",
  ownerId: null,
};

const input: TransactionInput = {
  amount: 12.5,
  categoryId: 3,
  date: "2026-11-21",
  description: null,
  merchant: null,
  ownerId: null,
};

function csrf() {
  server.use(http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "tok" })));
}

describe("activity queries", () => {
  test("transactionsPath omits empty filters and keeps the fixed order", () => {
    expect(transactionsPath(base)).toBe(
      "/transactions?page=0&pageSize=25&sort=Date&dir=desc&dateFrom=2026-11-01&dateTo=2026-11-30",
    );
    expect(
      transactionsPath({ ...base, search: "x", categoryId: 3, kind: "Income", ownerId: "u3" }),
    ).toBe(
      "/transactions?page=0&pageSize=25&sort=Date&dir=desc&search=x&categoryId=3&kind=Income&dateFrom=2026-11-01&dateTo=2026-11-30&ownerId=u3",
    );
  });

  test("transactionsPath encodes search and ownerId", () => {
    const p = transactionsPath({ ...base, search: "a&b", ownerId: "u 3", dateFrom: "", dateTo: "" });
    expect(p).toBe("/transactions?page=0&pageSize=25&sort=Date&dir=desc&search=a%26b&ownerId=u%203");
  });

  test("useCategories(null) hits /api/categories; ('u3') adds ?ownerId=u3", async () => {
    const searches: string[] = [];
    server.use(
      http.get("/api/categories", ({ request }) => {
        searches.push(new URL(request.url).search);
        return HttpResponse.json(categoriesFixture());
      }),
    );
    const own = renderHook(() => useCategories(null), { wrapper: setup() });
    await waitFor(() => expect(own.result.current.isSuccess).toBe(true));
    const joint = renderHook(() => useCategories("u3"), { wrapper: setup() });
    await waitFor(() => expect(joint.result.current.isSuccess).toBe(true));
    expect(searches).toEqual(["", "?ownerId=u3"]);
  });

  test("useSaveTransaction POSTs when id is null and PUTs /api/transactions/101 otherwise, with X-CSRF-TOKEN", async () => {
    csrf();
    const seen: Array<{ method: string; path: string; token: string | null; body: unknown }> = [];
    const record = async ({ request }: { request: Request }) => {
      seen.push({
        method: request.method,
        path: new URL(request.url).pathname,
        token: request.headers.get("X-CSRF-TOKEN"),
        body: await request.json(),
      });
      return HttpResponse.json({});
    };
    server.use(http.post("/api/transactions", record), http.put("/api/transactions/101", record));
    const { result } = renderHook(() => useSaveTransaction(), { wrapper: setup() });
    await result.current.mutateAsync({ id: null, input });
    await result.current.mutateAsync({ id: 101, input });
    expect(seen.map((s) => [s.method, s.path, s.token])).toEqual([
      ["POST", "/api/transactions", "tok"],
      ["PUT", "/api/transactions/101", "tok"],
    ]);
    expect(seen[0].body).toEqual(input);
  });

  test("useDeleteTransaction sends ?ownerId=u3 for a joint row and nothing for own", async () => {
    csrf();
    const searches: string[] = [];
    server.use(
      http.delete("/api/transactions/:id", ({ request }) => {
        searches.push(new URL(request.url).search);
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { result } = renderHook(() => useDeleteTransaction(), { wrapper: setup() });
    await result.current.mutateAsync({ id: 5, ownerId: "u3" });
    await result.current.mutateAsync({ id: 6, ownerId: null });
    expect(searches).toEqual(["?ownerId=u3", ""]);
  });

  test("a successful save refetches an active transactions query", async () => {
    csrf();
    let gets = 0;
    server.use(
      http.get("/api/transactions", () => {
        gets++;
        return HttpResponse.json(txnPageFixture());
      }),
      http.post("/api/transactions", () => HttpResponse.json({})),
    );
    const wrapper = setup();
    const list = renderHook(() => useTransactions(base), { wrapper });
    await waitFor(() => expect(list.result.current.isSuccess).toBe(true));
    expect(gets).toBe(1);
    const save = renderHook(() => useSaveTransaction(), { wrapper });
    await save.result.current.mutateAsync({ id: null, input });
    await waitFor(() => expect(gets).toBe(2));
  });

  test("useRecurring reads /api/recurring", async () => {
    server.use(http.get("/api/recurring", () => HttpResponse.json(recurringFixture())));
    const { result } = renderHook(() => useRecurring(), { wrapper: setup() });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(result.current.data?.items).toHaveLength(4);
  });

  test("useSaveRecurring POSTs new and PUTs existing", async () => {
    csrf();
    const seen: string[] = [];
    server.use(
      http.post("/api/recurring", () => {
        seen.push("POST");
        return HttpResponse.json({});
      }),
      http.put("/api/recurring/2", () => {
        seen.push("PUT");
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { result } = renderHook(() => useSaveRecurring(), { wrapper: setup() });
    const rec = {
      categoryId: 11,
      amount: 80,
      frequency: "Monthly" as const,
      startDate: "2026-11-22",
      description: null,
      savingsAccountId: null,
      savingsAllocationAmount: null,
      savingsAllocationPercentage: null,
      debtId: null,
      debtAllocationAmount: null,
    };
    await result.current.mutateAsync({ id: null, input: rec });
    await result.current.mutateAsync({ id: 2, input: rec });
    expect(seen).toEqual(["POST", "PUT"]);
  });

  test("useDeleteRecurring DELETEs and refetches /api/recurring", async () => {
    csrf();
    let gets = 0;
    let deleted = "";
    server.use(
      http.get("/api/recurring", () => {
        gets++;
        return HttpResponse.json(recurringFixture());
      }),
      http.delete("/api/recurring/:id", ({ params }) => {
        deleted = String(params.id);
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const wrapper = setup();
    const list = renderHook(() => useRecurring(), { wrapper });
    await waitFor(() => expect(list.result.current.isSuccess).toBe(true));
    const del = renderHook(() => useDeleteRecurring(), { wrapper });
    await del.result.current.mutateAsync(3);
    expect(deleted).toBe("3");
    await waitFor(() => expect(gets).toBe(2));
  });

  test("useToggleRecurring posts { isActive: false } to /api/recurring/2/toggle and refetches /api/recurring even on 400", async () => {
    csrf();
    let gets = 0;
    let body: unknown = null;
    server.use(
      http.get("/api/recurring", () => {
        gets++;
        return HttpResponse.json(recurringFixture());
      }),
      http.post("/api/recurring/2/toggle", async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ error: "nope" }, { status: 400 });
      }),
    );
    const wrapper = setup();
    const list = renderHook(() => useRecurring(), { wrapper });
    await waitFor(() => expect(list.result.current.isSuccess).toBe(true));
    const toggle = renderHook(() => useToggleRecurring(), { wrapper });
    await expect(toggle.result.current.mutateAsync({ id: 2, isActive: false })).rejects.toBeDefined();
    expect(body).toEqual({ isActive: false });
    await waitFor(() => expect(gets).toBe(2));
  });
});
