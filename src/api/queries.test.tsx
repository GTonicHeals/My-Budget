import type { ReactNode } from "react";
import { http, HttpResponse } from "msw";
import { renderHook, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, test } from "vitest";
import { server } from "../test/server";
import { monthFixture, reportsFixture } from "../test/fixtures";
import { useBudgetMonth, useReports, useSetCap } from "./queries";

function wrapper() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return ({ children }: { children: ReactNode }) => (
    <QueryClientProvider client={client}>{children}</QueryClientProvider>
  );
}

describe("home queries", () => {
  test("useBudgetMonth omits ownerId for self", async () => {
    let url = "";
    server.use(
      http.get("/api/budget/month", ({ request }) => {
        url = request.url;
        return HttpResponse.json(monthFixture());
      }),
    );
    const { result } = renderHook(() => useBudgetMonth(2026, 11, null), { wrapper: wrapper() });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    const u = new URL(url);
    expect(u.search).toBe("?year=2026&month=11");
  });

  test("useBudgetMonth adds ownerId for another owner", async () => {
    let search = "";
    server.use(
      http.get("/api/budget/month", ({ request }) => {
        search = new URL(request.url).search;
        return HttpResponse.json(monthFixture());
      }),
    );
    const { result } = renderHook(() => useBudgetMonth(2026, 11, "u2"), { wrapper: wrapper() });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(search).toBe("?year=2026&month=11&ownerId=u2");
  });

  test("useReports requests the chosen window", async () => {
    let search = "";
    server.use(
      http.get("/api/reports", ({ request }) => {
        search = new URL(request.url).search;
        return HttpResponse.json(reportsFixture(3));
      }),
    );
    const { result } = renderHook(() => useReports(3), { wrapper: wrapper() });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(search).toBe("?months=3");
    expect(result.current.data?.categories[0].monthlyMinor).toHaveLength(3);
  });

  test("useSetCap posts limit in dollars then refetches the month", async () => {
    let monthCalls = 0;
    let body: unknown = null;
    server.use(
      http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
      http.get("/api/budget/month", () => {
        monthCalls++;
        return HttpResponse.json(monthFixture());
      }),
      http.post("/api/budget/cap", async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { result } = renderHook(() => ({ month: useBudgetMonth(2026, 11, null), cap: useSetCap() }), {
      wrapper: wrapper(),
    });
    await waitFor(() => expect(result.current.month.isSuccess).toBe(true));
    expect(monthCalls).toBe(1);
    result.current.cap.mutate({
      categoryId: 3,
      year: 2026,
      month: 11,
      limitDollars: 600,
      enableCarryOver: false,
      ownerId: null,
    });
    await waitFor(() => expect(monthCalls).toBe(2));
    expect(body).toEqual({ categoryId: 3, year: 2026, month: 11, limit: 600, enableCarryOver: false, ownerId: null });
  });
});
