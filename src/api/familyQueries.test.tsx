import type { ReactNode } from "react";
import { http, HttpResponse } from "msw";
import { renderHook, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, test } from "vitest";
import { server } from "../test/server";
import { familyFixture } from "../test/fixtures";
import {
  BUDGET_CONTEXT_KEYS,
  removeAllAccess,
  useFamily,
  useGrantSavings,
  useInvite,
  useLeaveJoint,
  useSetBudgetRole,
} from "./familyQueries";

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

describe("family queries", () => {
  test("useFamily reads /api/family", async () => {
    server.use(http.get("/api/family", () => HttpResponse.json(familyFixture())));
    const { result } = renderHook(() => useFamily(), { wrapper: setup().wrapper });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(result.current.data?.members[0].memberDisplay).toBe("Sam Lee");
  });

  test("grant savings always asks for Editor", async () => {
    csrf();
    let body: unknown;
    server.use(
      http.post("/api/family/savings-grant", async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ status: "Granted" });
      }),
    );
    const { result } = renderHook(() => useGrantSavings(), { wrapper: setup().wrapper });
    const res = await result.current.mutateAsync({ savingsAccountId: 2, memberUserId: "u2" });
    expect(body).toEqual({ savingsAccountId: 2, memberUserId: "u2", role: "Editor" });
    expect(res).toEqual({ status: "Granted" });
  });

  test("invite posts the email and returns the status", async () => {
    csrf();
    let body: unknown;
    server.use(
      http.post("/api/family/invite", async ({ request }) => {
        body = await request.json();
        return HttpResponse.json({ status: "Sent" });
      }),
    );
    const { result } = renderHook(() => useInvite(), { wrapper: setup().wrapper });
    const res = await result.current.mutateAsync("pat@example.test");
    expect(body).toEqual({ email: "pat@example.test" });
    expect(res).toEqual({ status: "Sent" });
  });

  test("leaving the joint budget invalidates every budget-context query", async () => {
    csrf();
    server.use(http.post("/api/family/joint/leave", () => new HttpResponse(null, { status: 204 })));
    const { client, wrapper } = setup();
    const invalidated: unknown[] = [];
    const original = client.invalidateQueries.bind(client);
    client.invalidateQueries = ((filters?: { queryKey?: unknown[] }) => {
      invalidated.push(filters?.queryKey?.[0]);
      return original(filters);
    }) as typeof client.invalidateQueries;
    const { result } = renderHook(() => useLeaveJoint(), { wrapper });
    await result.current.mutateAsync();
    expect(BUDGET_CONTEXT_KEYS).toEqual(
      expect.arrayContaining(["reports", "categoryActivity", "upcomingBills", "budgetLock", "accounts", "savings"]),
    );
    expect(invalidated).toEqual(expect.arrayContaining(["family", ...BUDGET_CONTEXT_KEYS]));
  });

  test("a failed role change still refetches the family", async () => {
    csrf();
    let gets = 0;
    server.use(
      http.get("/api/family", () => {
        gets++;
        return HttpResponse.json(familyFixture());
      }),
      http.post("/api/family/budget-role", () => new HttpResponse(null, { status: 403 })),
    );
    const { result } = renderHook(() => ({ f: useFamily(), m: useSetBudgetRole() }), {
      wrapper: setup().wrapper,
    });
    await waitFor(() => expect(result.current.f.isSuccess).toBe(true));
    await result.current.m.mutateAsync({ memberUserId: "u2", role: "Viewer" }).catch(() => {});
    await waitFor(() => expect(gets).toBe(2));
  });

  test("removeAllAccess revokes everything and reports partial failure", async () => {
    csrf();
    const calls: string[] = [];
    let savingsStatus = 204;
    const rec = (name: string, status: () => number = () => 204) =>
      http.post(`/api/family/${name}`, async ({ request }) => {
        calls.push(`${name} ${JSON.stringify(await request.json())}`);
        return new HttpResponse(null, { status: status() });
      });
    server.use(rec("budget-revoke"), rec("savings-revoke", () => savingsStatus), rec("debt-revoke"));
    const [sam, jo] = familyFixture().members;
    expect(await removeAllAccess(sam)).toBe(true);
    expect(calls).toEqual([
      `budget-revoke {"memberUserId":"u2"}`,
      `savings-revoke {"savingsAccountId":1,"memberUserId":"u2"}`,
      `debt-revoke {"debtId":1,"memberUserId":"u2"}`,
    ]);
    calls.length = 0;
    savingsStatus = 500;
    expect(await removeAllAccess(sam)).toBe(false);
    expect(calls.some((c) => c.startsWith("debt-revoke"))).toBe(true);
    calls.length = 0;
    expect(await removeAllAccess(jo)).toBe(true);
    expect(calls).toEqual([]);
  });
});
