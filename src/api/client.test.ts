import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { server } from "../test/server";
import { api, ApiError } from "./client";

const assign = vi.fn();

beforeEach(() => {
  vi.stubGlobal("location", { ...window.location, assign });
  window.history.pushState({}, "", "/money/budgets?x=1");
});

afterEach(() => {
  vi.unstubAllGlobals();
  assign.mockClear();
});

// The CSRF token is cached in module scope, so tests that count token fetches reset modules.
async function freshClient() {
  vi.resetModules();
  return import("./client");
}

describe("api client", () => {
  test("GET sends no CSRF header and returns JSON", async () => {
    let csrf: string | null = "unset";
    server.use(
      http.get("/api/thing", ({ request }) => {
        csrf = request.headers.get("X-CSRF-TOKEN");
        return HttpResponse.json({ a: 1 });
      }),
    );
    await expect(api("/thing")).resolves.toEqual({ a: 1 });
    expect(csrf).toBeNull();
  });

  test("every request carries the browser's time zone", async () => {
    let zone: string | null = null;
    server.use(
      http.get("/api/thing", ({ request }) => {
        zone = request.headers.get("X-Time-Zone");
        return HttpResponse.json({});
      }),
    );
    await api("/thing");
    expect(zone).toBe(Intl.DateTimeFormat().resolvedOptions().timeZone);
    expect(zone).toBeTruthy();
  });

  test("POST fetches /api/antiforgery/token once and sends X-CSRF-TOKEN on every mutation, including bodyless DELETE", async () => {
    const { api: freshApi } = await freshClient();
    let tokenCalls = 0;
    const seen: (string | null)[] = [];
    server.use(
      http.get("/api/antiforgery/token", () => {
        tokenCalls++;
        return HttpResponse.json({ token: "tok-1" });
      }),
      http.post("/api/x", ({ request }) => {
        seen.push(request.headers.get("X-CSRF-TOKEN"));
        return HttpResponse.json({ ok: true });
      }),
      http.delete("/api/x/1", ({ request }) => {
        seen.push(request.headers.get("X-CSRF-TOKEN"));
        return new HttpResponse(null, { status: 204 });
      }),
    );
    await freshApi("/x", { method: "POST", body: { n: 1 } });
    await freshApi("/x/1", { method: "DELETE" });
    expect(tokenCalls).toBe(1);
    expect(seen).toEqual(["tok-1", "tok-1"]);
  });

  test("401 on GET calls redirectToLogin with ReturnUrl=/money/budgets?x=1", async () => {
    server.use(http.get("/api/thing", () => new HttpResponse(null, { status: 401 })));
    await expect(api("/thing")).rejects.toMatchObject({ status: 401 });
    expect(assign).toHaveBeenCalledWith("/Account/Login?ReturnUrl=%2Fmoney%2Fbudgets%3Fx%3D1");
  });

  test("401 on POST redirects and the promise rejects without a userMessage toast", async () => {
    const { api: freshApi } = await freshClient();
    server.use(
      http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
      http.post("/api/x", () => new HttpResponse(null, { status: 401 })),
    );
    const err = (await freshApi("/x", { method: "POST", body: {} }).catch((e) => e)) as ApiError;
    expect(err).toBeInstanceOf(Error);
    expect(err.status).toBe(401);
    expect(err.userMessage).toBe("");
    expect(assign).toHaveBeenCalledTimes(1);
  });

  test("400 ProblemDetails -> userMessage = detail", async () => {
    server.use(
      http.get("/api/thing", () =>
        HttpResponse.json({ title: "Bad", detail: "Budget can't be negative." }, { status: 400 }),
      ),
    );
    const err = (await api("/thing").catch((e) => e)) as ApiError;
    expect(err).toBeInstanceOf(ApiError);
    expect(err.status).toBe(400);
    expect(err.userMessage).toBe("Budget can't be negative.");
  });

  test("400 bare JSON string -> userMessage = that string", async () => {
    server.use(http.get("/api/thing", () => HttpResponse.json("Month must be 1–12.", { status: 400 })));
    const err = (await api("/thing").catch((e) => e)) as ApiError;
    expect(err.userMessage).toBe("Month must be 1–12.");
  });

  test("500 -> userMessage = 'Something went wrong. Please try again.'", async () => {
    const spy = vi.spyOn(console, "error").mockImplementation(() => {});
    server.use(http.get("/api/thing", () => HttpResponse.json({ detail: "boom internals" }, { status: 500 })));
    const err = (await api("/thing").catch((e) => e)) as ApiError;
    expect(err.status).toBe(500);
    expect(err.userMessage).toBe("Something went wrong. Please try again.");
    expect(spy).toHaveBeenCalled();
    spy.mockRestore();
  });

  test("204 resolves undefined", async () => {
    server.use(http.get("/api/thing", () => new HttpResponse(null, { status: 204 })));
    await expect(api("/thing")).resolves.toBeUndefined();
  });
});
