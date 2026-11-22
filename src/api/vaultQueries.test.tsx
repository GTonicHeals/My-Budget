import type { ReactNode } from "react";
import { http, HttpResponse } from "msw";
import { renderHook, waitFor } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { describe, expect, test } from "vitest";
import { server } from "../test/server";
import { vaultFixture } from "../test/fixtures";
import { useDeleteVaultEntry, useSaveVaultEntry, useVault } from "./vaultQueries";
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

const input = { provider: "P", label: "L", accountNumber: "1", contractNumber: null, notes: null };

describe("vault queries", () => {
  test("useVault reads /api/vault", async () => {
    server.use(http.get("/api/vault", () => HttpResponse.json(vaultFixture())));
    const { result } = renderHook(() => useVault(), { wrapper: setup().wrapper });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    expect(result.current.data?.[0].label).toBe("Home account");
  });

  test("vault data leaves the cache on unmount", async () => {
    server.use(http.get("/api/vault", () => HttpResponse.json(vaultFixture())));
    const { client, wrapper } = setup();
    const { result, unmount } = renderHook(() => useVault(), { wrapper });
    await waitFor(() => expect(result.current.isSuccess).toBe(true));
    unmount();
    await new Promise((r) => setTimeout(r, 20));
    expect(client.getQueryData(["vault"])).toBeUndefined();
  });

  test("save posts a new entry and puts an existing one", async () => {
    csrf();
    const seen: { method: string; url: string; body: unknown; header: string | null }[] = [];
    const rec = async ({ request }: { request: Request }) => {
      seen.push({
        method: request.method,
        url: new URL(request.url).pathname,
        body: await request.json(),
        header: request.headers.get("X-CSRF-TOKEN"),
      });
      return new HttpResponse(null, { status: 204 });
    };
    server.use(http.post("/api/vault", rec), http.put("/api/vault/1", rec));
    const { result } = renderHook(() => useSaveVaultEntry(), { wrapper: setup().wrapper });
    await result.current.mutateAsync({ id: null, input });
    await result.current.mutateAsync({ id: 1, input });
    expect(seen.map((s) => `${s.method} ${s.url}`)).toEqual(["POST /api/vault", "PUT /api/vault/1"]);
    expect(seen[0].body).toEqual(input);
    expect(seen[1].header).toBe("t");
  });

  test("delete sends DELETE with the CSRF header", async () => {
    csrf();
    let header: string | null = null;
    server.use(
      http.delete("/api/vault/2", ({ request }) => {
        header = request.headers.get("X-CSRF-TOKEN");
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const { result } = renderHook(() => useDeleteVaultEntry(), { wrapper: setup().wrapper });
    await result.current.mutateAsync(2);
    expect(header).toBe("t");
  });

  test("a 400 rejects with the server message", async () => {
    csrf();
    server.use(
      http.post("/api/vault", () =>
        HttpResponse.json({ detail: "Provider, label, and account number are required." }, { status: 400 }),
      ),
    );
    const { result } = renderHook(() => useSaveVaultEntry(), { wrapper: setup().wrapper });
    const err = await result.current.mutateAsync({ id: null, input }).catch((e) => e);
    expect(err).toBeInstanceOf(ApiError);
    expect((err as ApiError).userMessage).toBe("Provider, label, and account number are required.");
  });
});
