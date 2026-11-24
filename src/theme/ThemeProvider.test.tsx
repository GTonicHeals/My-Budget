import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, renderHook, screen, waitFor } from "@testing-library/react";
import { http, HttpResponse, delay } from "msw";
import { server } from "../test/server";
import { renderWithProviders } from "../test/render";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import type { ReactNode } from "react";
import { ThemeProvider } from "./ThemeProvider";
import { useSetTheme } from "../api/queries";
import type { SettingsState, ThemeChoice } from "../api/types";

function settings(theme: ThemeChoice): SettingsState {
  return {
    displayName: null, email: null, version: "1", defaultBudgetOwnerId: null, owners: [],
    theme, autoLockNextMonth: false, defaultTransactionBudgetOwnerId: null, jointBudgets: null, joint: null,
  };
}

function clearCookie() {
  document.cookie = "pm-theme=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/";
}

beforeEach(() => {
  delete document.documentElement.dataset.theme;
  delete document.documentElement.dataset.app;
  clearCookie();
});
afterEach(() => {
  vi.unstubAllGlobals();
  clearCookie();
});

describe("ThemeProvider", () => {
  it("applies the DB theme once settings load", async () => {
    server.use(http.get("/api/settings", () => HttpResponse.json(settings("BudgetDark"))));
    renderWithProviders(<ThemeProvider><p>hi</p></ThemeProvider>);
    await waitFor(() => expect(document.documentElement.dataset.theme).toBe("dark"));
    expect(document.documentElement.dataset.app).toBe("money");
    expect(document.documentElement.dataset.skin).toBeUndefined();
    expect(screen.getByText("hi")).toBeInTheDocument();
  });

  it("uses the pm-theme cookie while settings are pending", async () => {
    document.cookie = "pm-theme=PokeDaylight; path=/";
    server.use(
      http.get("/api/settings", async () => {
        await delay("infinite");
        return HttpResponse.json(settings("BudgetDark"));
      }),
    );
    renderWithProviders(<ThemeProvider><p>hi</p></ThemeProvider>);
    expect(document.documentElement.dataset.theme).toBe("light");
  });
});

describe("useSetTheme", () => {
  function wrapper({ children }: { children: ReactNode }) {
    const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
    return <QueryClientProvider client={client}>{children}</QueryClientProvider>;
  }

  beforeEach(() => {
    server.use(
      http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
      http.get("/api/settings", () => HttpResponse.json(settings("BudgetDark"))),
    );
  });

  it("Non-budget choice posts then navigates to /app", async () => {
    let body: unknown;
    server.use(http.post("/api/settings/theme", async ({ request }) => {
      body = await request.json();
      return new HttpResponse(null, { status: 204 });
    }));
    const assign = vi.fn();
    vi.stubGlobal("location", { ...window.location, assign });
    const { result } = renderHook(() => useSetTheme(), { wrapper });
    await act(async () => { await result.current.mutateAsync("PokeMidnight"); });
    expect(body).toEqual({ theme: "PokeMidnight" });
    expect(assign).toHaveBeenCalledWith("/app");
  });

  it("Budget choice sets data-theme without navigating", async () => {
    server.use(http.post("/api/settings/theme", () => new HttpResponse(null, { status: 204 })));
    const assign = vi.fn();
    vi.stubGlobal("location", { ...window.location, assign });
    const { result } = renderHook(() => useSetTheme(), { wrapper });
    await act(async () => { await result.current.mutateAsync("BudgetLight"); });
    expect(assign).not.toHaveBeenCalled();
    expect(document.documentElement.dataset.theme).toBe("light");
  });
});
