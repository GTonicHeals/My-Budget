import type { ReactNode } from "react";
import { http, HttpResponse } from "msw";
import { renderHook, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, test } from "vitest";
import { server } from "../test/server";
import { contributionsFixture, savingsFixture } from "../test/fixtures";
import {
  useAdjustGoal,
  useCreateDebt,
  useReconcile,
  useSavings,
  useSavingsHistory,
  useTransfer,
} from "./balanceQueries";
import { ApiError } from "./client";

function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: ReactNode }) => (
    <QueryClientProvider client={client}>{children}</QueryClientProvider>
  );
  return { client, wrapper };
}

function csrf() {
  server.use(http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })));
}

describe("balance queries", () => {
  test("useSavings reads /api/savings", async () => {
    server.use(http.get("/api/savings", () => HttpResponse.json(savingsFixture())));
    const { result } = renderHook(() => useSavings(), { wrapper: setup().wrapper });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(result.current.data?.checkingMinor).toBe(245000);
  });

  test("useSavingsHistory is lazy", async () => {
    let gets = 0;
    server.use(
      http.get("/api/savings/1/contributions", () => {
        gets++;
        return HttpResponse.json(contributionsFixture());
      }),
    );
    const { wrapper } = setup();
    const { result, rerender } = renderHook(({ on }) => useSavingsHistory(1, on), {
      wrapper,
      initialProps: { on: false },
    });
    await new Promise((r) => setTimeout(r, 30));
    expect(gets).toBe(0);
    rerender({ on: true });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(gets).toBe(1);
  });

  test("useAdjustGoal posts dollars with the CSRF header", async () => {
    csrf();
    let body: unknown;
    let header: string | null = null;
    server.use(
      http.post("/api/savings/1/adjust", async ({ request }) => {
        header = request.headers.get("X-CSRF-TOKEN");
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { result } = renderHook(() => useAdjustGoal(), { wrapper: setup().wrapper });
    await result.current.mutateAsync({
      id: 1,
      input: { amount: 25.5, date: "2026-11-21", isWithdrawal: false, note: null },
    });
    expect(body).toEqual({ amount: 25.5, date: "2026-11-21", isWithdrawal: false, note: null });
    expect(header).toBe("t");
  });

  test("useTransfer posts the transfer body", async () => {
    csrf();
    let body: unknown;
    server.use(
      http.post("/api/savings/transfer", async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { result } = renderHook(() => useTransfer(), { wrapper: setup().wrapper });
    await result.current.mutateAsync({
      sourceKind: "Checking",
      fromAccountId: 0,
      toAccountId: 2,
      amount: 10,
      memo: null,
    });
    expect(body).toEqual({ sourceKind: "Checking", fromAccountId: 0, toAccountId: 2, amount: 10, memo: null });
  });

  test("useCreateDebt sends a null current balance", async () => {
    csrf();
    let body: unknown;
    server.use(
      http.post("/api/debts", async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { result } = renderHook(() => useCreateDebt(), { wrapper: setup().wrapper });
    await result.current.mutateAsync({ name: "Car loan", originalPrincipal: 12000, currentBalance: null });
    expect(body).toEqual({ name: "Car loan", originalPrincipal: 12000, currentBalance: null });
  });

  test("useReconcile routes by kind", async () => {
    csrf();
    const hits: { url: string; body: unknown }[] = [];
    const handler = async ({ request }: { request: Request }) => {
      hits.push({ url: new URL(request.url).pathname, body: await request.json() });
      return new HttpResponse(null, { status: 204 });
    };
    server.use(
      http.post("/api/accounts/reconcile-checking", handler),
      http.post("/api/savings/1/reconcile", handler),
      http.post("/api/debts/1/reconcile", handler),
    );
    const { result } = renderHook(() => useReconcile(), { wrapper: setup().wrapper });
    const input = { actualBalance: -120.5, date: "2026-11-21" };
    await result.current.mutateAsync({ target: { kind: "checking", currentMinor: 0 }, input });
    await result.current.mutateAsync({
      target: { kind: "savings", id: 1, name: "Emergency fund", currentMinor: 0 },
      input,
    });
    await result.current.mutateAsync({
      target: { kind: "debt", id: 1, name: "Car loan", currentMinor: 0 },
      input,
    });
    expect(hits.map((h) => h.url)).toEqual([
      "/api/accounts/reconcile-checking",
      "/api/savings/1/reconcile",
      "/api/debts/1/reconcile",
    ]);
    for (const h of hits) expect(h.body).toEqual(input);
  });

  test("a deposit invalidates goals, history, accounts, ledger and recurring", async () => {
    csrf();
    server.use(
      http.post("/api/savings/1/adjust", () => new HttpResponse(null, { status: 204 })),
    );
    const { client, wrapper } = setup();
    const keys: unknown[][] = [
      ["savings"],
      ["savingsHistory", 1],
      ["accounts"],
      ["transactions", "/transactions?x"],
      ["recurring"],
      ["upcomingBills"],
      ["debts"],
    ];
    for (const k of keys) client.setQueryData(k, {});
    const { result } = renderHook(() => useAdjustGoal(), { wrapper });
    await result.current.mutateAsync({
      id: 1,
      input: { amount: 5, date: "2026-11-21", isWithdrawal: false, note: null },
    });
    for (const k of keys) expect(client.getQueryState(k)?.isInvalidated).toBe(true);
  });

  test("a 400 rejects with the server message", async () => {
    csrf();
    const detail = "Couldn't record that — the pot may be read-only or unavailable.";
    server.use(
      http.post("/api/savings/1/adjust", () =>
        HttpResponse.json({ detail }, { status: 400, headers: { "Content-Type": "application/problem+json" } }),
      ),
    );
    const { result } = renderHook(() => useAdjustGoal(), { wrapper: setup().wrapper });
    const err = await result.current
      .mutateAsync({ id: 1, input: { amount: 5, date: "2026-11-21", isWithdrawal: false, note: null } })
      .catch((e: unknown) => e);
    expect(err).toBeInstanceOf(ApiError);
    expect((err as ApiError).userMessage).toBe(detail);
  });
});
