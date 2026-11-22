import type { ReactNode } from "react";
import { http, HttpResponse } from "msw";
import { renderHook, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, test } from "vitest";
import { server } from "../test/server";
import { categoriesFixture, txnPageFixture } from "../test/fixtures";
import {
  transactionsPath,
  useCategories,
  useDeleteTransaction,
  useSaveTransaction,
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
});
