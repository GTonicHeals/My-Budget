import type { ReactNode } from "react";
import { http, HttpResponse } from "msw";
import { renderHook, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, test } from "vitest";
import { server } from "../test/server";
import { useSettings } from "./queries";
import { useSetAutoLock, useSetDefaultBudgetView, useSetDefaultTxnBudget } from "./settingsQueries";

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

describe("settings queries", () => {
  test("autolock stores the lock and refreshes settings", async () => {
    csrf();
    let gets = 0;
    let body: unknown;
    const lock = { year: 2026, month: 12, monthLabel: "December 2026", locked: false, autoLockEnabled: true };
    server.use(
      http.get("/api/settings", () => {
        gets++;
        return HttpResponse.json({});
      }),
      http.post("/api/settings/budget-autolock", async ({ request }) => {
        body = await request.json();
        return HttpResponse.json(lock);
      }),
    );
    const { client, wrapper } = setup();
    const { result } = renderHook(() => ({ s: useSettings(), m: useSetAutoLock() }), { wrapper });
    await waitFor(() => expect(result.current.s.isSuccess).toBe(true));
    await result.current.m.mutateAsync(true);
    expect(body).toEqual({ enabled: true });
    expect(client.getQueryData(["budgetLock"])).toEqual(lock);
    await waitFor(() => expect(gets).toBe(2));
  });

  test("default views send null for self", async () => {
    csrf();
    const bodies: unknown[] = [];
    const rec = async ({ request }: { request: Request }) => {
      bodies.push(await request.json());
      return new HttpResponse(null, { status: 204 });
    };
    server.use(
      http.post("/api/settings/default-budget-view", rec),
      http.post("/api/settings/default-transaction-budget", rec),
    );
    const { wrapper } = setup();
    const a = renderHook(() => useSetDefaultBudgetView(), { wrapper });
    const b = renderHook(() => useSetDefaultTxnBudget(), { wrapper });
    await a.result.current.mutateAsync(null);
    await b.result.current.mutateAsync("u3");
    expect(bodies).toEqual([{ ownerId: null }, { ownerId: "u3" }]);
  });
});
