import type { ReactNode } from "react";
import { http, HttpResponse } from "msw";
import { renderHook, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, test } from "vitest";
import { server } from "../test/server";
import { notificationFeed } from "../test/fixtures";
import { useMarkNotificationsRead, useNotifications } from "./notificationQueries";

function setup() {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  const wrapper = ({ children }: { children: ReactNode }) => (
    <QueryClientProvider client={client}>{children}</QueryClientProvider>
  );
  return { client, wrapper };
}

describe("notification queries", () => {
  test("useNotifications reads the latest 50", async () => {
    let url = "";
    server.use(
      http.get("/api/notifications", ({ request }) => {
        url = request.url;
        return HttpResponse.json(notificationFeed({ unread: 2 }));
      }),
    );
    const { result } = renderHook(() => useNotifications(), { wrapper: setup().wrapper });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(new URL(url).search).toBe("?take=50");
    expect(result.current.data?.unread).toBe(2);
  });

  test("mark read posts ids (null = all) and refetches the feed", async () => {
    server.use(http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })));
    let body: unknown;
    let gets = 0;
    server.use(
      http.get("/api/notifications", () => {
        gets++;
        return HttpResponse.json(notificationFeed());
      }),
      http.post("/api/notifications/read", async ({ request }) => {
        body = await request.json();
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { wrapper } = setup();
    const { result } = renderHook(() => ({ q: useNotifications(), m: useMarkNotificationsRead() }), { wrapper });
    await waitFor(() => expect(gets).toBe(1));
    await result.current.m.mutateAsync(null);
    expect(body).toEqual({ ids: null });
    await waitFor(() => expect(gets).toBe(2));
  });
});
