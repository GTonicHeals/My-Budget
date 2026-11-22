import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { ThemeChoice } from "../../api/types";
import { settingsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { ThemePicker } from "./ThemePicker";

function setup(theme: ThemeChoice = "BudgetDark", postResponse?: () => Response) {
  const posts: unknown[] = [];
  const assign = vi.fn();
  vi.stubGlobal("location", { ...window.location, assign });
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/settings", () => HttpResponse.json({ ...settingsFixture(), theme })),
    http.post("/api/settings/theme", async ({ request }) => {
      posts.push(await request.json());
      return postResponse ? postResponse() : new HttpResponse(null, { status: 204 });
    }),
  );
  const view = renderWithProviders(<ThemePicker />, { route: "/money/settings" });
  return { posts, assign, ...view };
}

const tile = (name: string) => screen.findByRole("button", { name: new RegExp(name) });

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => {
  delete document.documentElement.dataset.theme;
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe("ThemePicker", () => {
  test("marks the saved theme", async () => {
    setup("BudgetDark");
    const dark = await tile("Budget · Dark");
    await waitFor(() => expect(dark).toHaveAttribute("aria-pressed", "true"));
    for (const n of ["Budget · Light", "Daytime", "Midnight"]) {
      expect(await tile(n)).toHaveAttribute("aria-pressed", "false");
    }
    expect(screen.getByRole("group", { name: "Budget" })).toBeInTheDocument();
    expect(screen.getByRole("group", { name: "Classic app" })).toBeInTheDocument();
  });

  test("budget choice saves without navigating", async () => {
    const { posts, assign } = setup("BudgetDark");
    await userEvent.click(await tile("Budget · Light"));
    await waitFor(() => expect(posts).toEqual([{ theme: "BudgetLight" }]));
    await waitFor(() => expect(document.documentElement.dataset.theme).toBe("light"));
    expect(assign).not.toHaveBeenCalled();
  });

  test("classic choice saves then opens /app", async () => {
    const { posts, assign } = setup("BudgetDark");
    await userEvent.click(await tile("Midnight"));
    await waitFor(() => expect(assign).toHaveBeenCalledWith("/app"));
    expect(posts).toEqual([{ theme: "PokeMidnight" }]);
  });

  test("pressed tile does not post", async () => {
    const { posts } = setup("BudgetDark");
    const dark = await tile("Budget · Dark");
    await waitFor(() => expect(dark).toHaveAttribute("aria-pressed", "true"));
    await userEvent.click(dark);
    await new Promise((r) => setTimeout(r, 50));
    expect(posts).toEqual([]);
  });

  test("server error is shown verbatim", async () => {
    const { assign } = setup("BudgetDark", () => HttpResponse.json({ detail: "Unknown theme." }, { status: 400 }));
    await userEvent.click(await tile("Budget · Light"));
    expect(await screen.findByText("Unknown theme.")).toBeInTheDocument();
    expect(assign).not.toHaveBeenCalled();
  });

  test("copy has no game words", async () => {
    const { container } = setup("BudgetDark");
    await tile("Midnight");
    expect(container.textContent).not.toMatch(new RegExp(["po" + "k", "masc" + "ot", "companion"].join("|"), "i"));
    expect(container).toHaveTextContent("Opens the classic app");
  });
});
