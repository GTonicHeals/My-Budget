import type { ReactNode } from "react";
import { http, HttpResponse } from "msw";
import { renderHook, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, test } from "vitest";
import { server } from "../test/server";
import { changelogFixture } from "../test/fixtures";
import { useBugReports, useChangelog, useCreateBugReport, useMarkWhatsNewSeen, useMoneyWhatsNew } from "./supportQueries";

function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: ReactNode }) => (
    <QueryClientProvider client={client}>{children}</QueryClientProvider>
  );
  return { client, wrapper };
}

describe("support queries", () => {
  test("useChangelog reads /api/changelog", async () => {
    server.use(http.get("/api/changelog", () => HttpResponse.json(changelogFixture())));
    const { result } = renderHook(() => useChangelog(), { wrapper: setup().wrapper });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(result.current.data?.currentVersion).toBe("4.2.0");
  });

  test("marking the launch card seen posts with the CSRF header and flips seen", async () => {
    let header: string | null = null;
    let posts = 0;
    server.use(
      http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "csrf-1" })),
      http.get("/api/money/whats-new", () => HttpResponse.json({ currentVersion: "1.0", seen: false })),
      http.post("/api/money/whats-new/seen", ({ request }) => {
        posts++;
        header = request.headers.get("X-CSRF-TOKEN");
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { result } = renderHook(() => ({ q: useMoneyWhatsNew(), m: useMarkWhatsNewSeen() }), {
      wrapper: setup().wrapper,
    });
    await waitFor(() => expect(result.current.q.data?.seen).toBe(false));
    await result.current.m.mutateAsync();
    expect(posts).toBe(1);
    expect(header).toBe("csrf-1");
    await waitFor(() => expect(result.current.q.data?.seen).toBe(true));
    expect(result.current.q.data?.currentVersion).toBe("1.0");
  });

  test("create bug report posts the body", async () => {
    server.use(http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })));
    let gets = 0;
    let body: unknown;
    server.use(
      http.get("/api/bugreports", () => {
        gets++;
        return HttpResponse.json([]);
      }),
      http.post("/api/bugreports", async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { result } = renderHook(() => ({ l: useBugReports(), m: useCreateBugReport() }), {
      wrapper: setup().wrapper,
    });
    await waitFor(() => expect(result.current.l.isSuccess).toBe(true));
    const input = { title: "T", description: "D", severity: "Medium" as const, page: "/money" };
    await result.current.m.mutateAsync(input);
    expect(body).toEqual(input);
    await waitFor(() => expect(gets).toBe(2));
  });
});
