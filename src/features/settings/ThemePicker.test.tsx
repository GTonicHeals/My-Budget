import { screen, waitFor, within } from "@testing-library/react";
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

const seg = (name: "Light" | "Dark") => screen.findByRole("button", { name });
const group = () => screen.findByRole("group", { name: "Appearance" });
async function openClassic() {
  await userEvent.click(await screen.findByRole("button", { name: /Switch to classic app/ }));
  return screen.findByRole("dialog");
}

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
  test("segmented Light | Dark marks the saved Budget theme", async () => {
    setup("BudgetDark");
    const dark = await seg("Dark");
    await waitFor(() => expect(dark).toHaveAttribute("aria-pressed", "true"));
    expect(await seg("Light")).toHaveAttribute("aria-pressed", "false");
    expect(within(await group()).getAllByRole("button").map((b) => b.textContent)).toEqual(["Light", "Dark"]);
  });

  test("a classic theme leaves neither Light nor Dark pressed", async () => {
    setup("PokeMidnight");
    const light = await seg("Light");
    await waitFor(() => expect(document.body).toHaveTextContent("Switch to classic app"));
    expect(light).toHaveAttribute("aria-pressed", "false");
    expect(await seg("Dark")).toHaveAttribute("aria-pressed", "false");
  });

  test("budget choice saves without navigating", async () => {
    const { posts, assign } = setup("BudgetDark");
    await userEvent.click(await seg("Light"));
    await waitFor(() => expect(posts).toEqual([{ theme: "BudgetLight" }]));
    await waitFor(() => expect(document.documentElement.dataset.theme).toBe("light"));
    expect(assign).not.toHaveBeenCalled();
  });

  test("classic row opens a Daytime / Midnight chooser; Midnight saves then opens /app", async () => {
    const { posts, assign } = setup("BudgetDark");
    const dialog = await openClassic();
    expect(within(dialog).getAllByRole("button").map((b) => b.textContent).filter((t) => t === "Daytime" || t === "Midnight")).toEqual(["Daytime", "Midnight"]);
    await userEvent.click(within(dialog).getByRole("button", { name: "Midnight" }));
    await waitFor(() => expect(assign).toHaveBeenCalledWith("/app"));
    expect(posts).toEqual([{ theme: "PokeMidnight" }]);
  });

  test("Daytime saves PokeDaylight", async () => {
    const { posts, assign } = setup("BudgetDark");
    const dialog = await openClassic();
    await userEvent.click(within(dialog).getByRole("button", { name: "Daytime" }));
    await waitFor(() => expect(assign).toHaveBeenCalledWith("/app"));
    expect(posts).toEqual([{ theme: "PokeDaylight" }]);
  });

  test("pressed segment does not post", async () => {
    const { posts } = setup("BudgetDark");
    const dark = await seg("Dark");
    await waitFor(() => expect(dark).toHaveAttribute("aria-pressed", "true"));
    await userEvent.click(dark);
    await new Promise((r) => setTimeout(r, 50));
    expect(posts).toEqual([]);
  });

  test("server error is shown verbatim", async () => {
    const { assign } = setup("BudgetDark", () => HttpResponse.json({ detail: "Unknown theme." }, { status: 400 }));
    await userEvent.click(await seg("Light"));
    expect(await screen.findByText("Unknown theme.")).toBeInTheDocument();
    expect(assign).not.toHaveBeenCalled();
  });

  test("classic sheet stays open when the save fails", async () => {
    const { assign } = setup("BudgetDark", () => HttpResponse.json({ detail: "Unknown theme." }, { status: 400 }));
    const dialog = await openClassic();
    await userEvent.click(within(dialog).getByRole("button", { name: "Midnight" }));
    expect(await screen.findByText("Unknown theme.")).toBeInTheDocument();
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(assign).not.toHaveBeenCalled();
  });

  test("no taglines, no game words", async () => {
    const { container } = setup("BudgetDark");
    await seg("Dark");
    const dialog = await openClassic();
    const text = container.textContent + (dialog.textContent ?? "");
    expect(text).not.toMatch(new RegExp(["po" + "k", "masc" + "ot", "companion"].join("|"), "i"));
    for (const gone of ["Clean & professional", "Refined after dark", "Bright morning sky", "Calm starry night", "Opens the classic app"]) {
      expect(text).not.toContain(gone);
    }
  });
});
