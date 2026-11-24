import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { VaultEntry } from "../../api/types";
import { vaultFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { VaultPage } from "./VaultPage";

interface Rec {
  method: string;
  path: string;
}

function setup(entries: VaultEntry[] = vaultFixture(), opts: { vaultStatus?: number; saveError?: boolean } = {}) {
  const calls: Rec[] = [];
  let vaultGets = 0;
  const noContent = () => new HttpResponse(null, { status: 204 });
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/vault", () => {
      vaultGets++;
      return opts.vaultStatus && vaultGets === 1
        ? HttpResponse.json({ title: "Boom" }, { status: opts.vaultStatus })
        : HttpResponse.json(entries);
    }),
    http.post("/api/vault", () => (opts.saveError ? HttpResponse.error() : noContent())),
    http.put("/api/vault/:id", () => (opts.saveError ? HttpResponse.error() : noContent())),
    http.delete("/api/vault/:id", noContent),
  );
  server.events.on("request:start", ({ request }) => {
    calls.push({ method: request.method, path: new URL(request.url).pathname });
  });
  return { calls, vaultGets: () => vaultGets };
}

const renderPage = () => renderWithProviders(<VaultPage />, { route: "/money/vault" });
const card = (name: string) => screen.getByRole("article", { name });

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => {
  server.events.removeAllListeners();
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe("VaultPage", () => {
  test("renders cards masked", async () => {
    setup();
    renderPage();
    expect(await screen.findAllByRole("article")).toHaveLength(3);
    expect(screen.getByRole("heading", { name: "Vault", level: 1 })).toBeInTheDocument();
    expect(screen.getByText("Encrypted")).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "Add account" })).toHaveLength(1);
    expect(within(card("Home account")).getByText("•••• 6789")).toBeInTheDocument();
    expect(document.body.textContent).not.toContain("123456789");
    expect(document.body.textContent).not.toContain("Billing on the 15th");
  });

  test("reveal is per card and resets on remount", async () => {
    setup();
    const u = userEvent.setup();
    const first = renderPage();
    await screen.findAllByRole("article");
    await u.click(within(card("Home account")).getByRole("button", { name: "Reveal secrets" }));
    expect(within(card("Home account")).getByText("123456789")).toBeInTheDocument();
    expect(within(card("Cottage")).getByText("•••• 98")).toBeInTheDocument();
    await u.click(within(card("Home account")).getByRole("button", { name: "Hide secrets" }));
    expect(document.body.textContent).not.toContain("123456789");
    await u.click(within(card("Home account")).getByRole("button", { name: "Reveal secrets" }));
    expect(within(card("Home account")).getByText("123456789")).toBeInTheDocument();
    first.unmount();
    renderPage();
    expect(await screen.findByText("•••• 6789")).toBeInTheDocument();
    expect(document.body.textContent).not.toContain("123456789");
  });

  test("copy writes the clipboard", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(within(card("Home account")).getByRole("button", { name: "Copy Account #" }));
    expect(await navigator.clipboard.readText()).toBe("123456789");
    expect(await screen.findByText("Copied to clipboard")).toBeInTheDocument();
    expect(document.body.textContent).not.toContain("123456789");

    const log = vi.spyOn(console, "error").mockImplementation(() => {});
    vi.spyOn(navigator.clipboard, "writeText").mockRejectedValueOnce(new Error("denied"));
    await u.click(within(card("Home account")).getByRole("button", { name: "Copy Contract #" }));
    expect(await screen.findByText("Couldn't access the clipboard.")).toBeInTheDocument();
    expect(log).not.toHaveBeenCalled();
  });

  test("search filters and shows no-match copy", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    const search = screen.getByLabelText("Search vault");
    await u.type(search, "cottage");
    expect(screen.getAllByRole("article")).toHaveLength(1);
    expect(card("Cottage")).toBeInTheDocument();
    await u.clear(search);
    await u.type(search, "zzz");
    expect(screen.queryAllByRole("article")).toHaveLength(0);
    expect(screen.getByText('No entry matches "zzz".')).toBeInTheDocument();
  });

  test("empty vault shows one Add account and no search", async () => {
    setup([]);
    renderPage();
    expect(await screen.findByText("Vault is empty")).toBeInTheDocument();
    expect(screen.getAllByRole("button", { name: "Add account" })).toHaveLength(1);
    expect(screen.queryByLabelText("Search vault")).not.toBeInTheDocument();
    expect(screen.getByText("Encrypted")).toBeInTheDocument();
  });

  test("add flow refreshes the list", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    const before = rec.vaultGets();
    await u.click(screen.getByRole("button", { name: "Add account" }));
    const dlg = await screen.findByRole("dialog", { name: "Add account" });
    await u.type(within(dlg).getByLabelText("Provider"), "Gas Co");
    await u.type(within(dlg).getByLabelText("Label"), "Gas");
    await u.type(within(dlg).getByLabelText("Account number"), "555");
    await u.click(within(dlg).getByRole("button", { name: "Add account" }));
    expect(await screen.findByText("Added Gas")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "POST" && c.path === "/api/vault")).toBe(true);
    await waitFor(() => expect(rec.vaultGets()).toBeGreaterThan(before));
  });

  test("delete confirms first", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    const del = () => u.click(screen.getByRole("button", { name: "Delete Home account" }));
    await del();
    let dlg = await screen.findByRole("alertdialog");
    expect(within(dlg).getByText('Delete "Home account" (Hydro-Québec)? This cannot be undone.')).toBeInTheDocument();
    await u.click(within(dlg).getByRole("button", { name: "Cancel" }));
    expect(rec.calls.some((c) => c.method === "DELETE")).toBe(false);
    await del();
    dlg = await screen.findByRole("alertdialog");
    await u.click(within(dlg).getByRole("button", { name: "Delete" }));
    expect(await screen.findByText("Deleted")).toBeInTheDocument();
    expect(rec.calls.some((c) => c.method === "DELETE" && c.path === "/api/vault/1")).toBe(true);
  });

  test("locked entry offers re-enter and delete only", async () => {
    setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    const locked = card("Closed card");
    expect(within(locked).queryByRole("button", { name: "Reveal secrets" })).not.toBeInTheDocument();
    expect(within(locked).queryByRole("button", { name: /^Copy/ })).not.toBeInTheDocument();
    expect(within(locked).getByRole("button", { name: "Delete Closed card" })).toBeInTheDocument();
    await u.click(within(locked).getByRole("button", { name: "Re-enter Closed card" }));
    const dlg = await screen.findByRole("dialog", { name: "Edit account" });
    expect(within(dlg).getByLabelText("Account number")).toHaveValue("");
  });

  test("a failed save never logs a secret", async () => {
    setup(vaultFixture(), { saveError: true });
    const err = vi.spyOn(console, "error").mockImplementation(() => {});
    const log = vi.spyOn(console, "log").mockImplementation(() => {});
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Edit Home account" }));
    const dlg = await screen.findByRole("dialog", { name: "Edit account" });
    await u.click(within(dlg).getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Something went wrong. Please try again.")).toBeInTheDocument();
    expect(err).toHaveBeenCalled();
    for (const args of [...err.mock.calls, ...log.mock.calls]) {
      for (const a of args) {
        const text = a instanceof Error ? `${a.message} ${a.stack ?? ""}` : typeof a === "string" ? a : (JSON.stringify(a) ?? "");
        expect(text).not.toContain("123456789");
      }
    }
  });

  test("500 shows the error and Retry refetches", async () => {
    const rec = setup(vaultFixture(), { vaultStatus: 500 });
    const u = userEvent.setup();
    vi.spyOn(console, "error").mockImplementation(() => {});
    renderPage();
    expect(await screen.findByText("Couldn't load your vault.")).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Retry" }));
    expect(await screen.findAllByRole("article")).toHaveLength(3);
    expect(rec.vaultGets()).toBeGreaterThanOrEqual(2);
  });

  test("a 401 keeps the skeleton while the login redirect is in flight", async () => {
    const assign = vi.fn();
    vi.stubGlobal("location", { ...window.location, assign });
    try {
      setup(vaultFixture(), { vaultStatus: 401 });
      const { container } = renderPage();
      await waitFor(() => expect(assign).toHaveBeenCalled());
      expect(screen.queryByText("Couldn't load your vault.")).not.toBeInTheDocument();
      expect(screen.queryByRole("button", { name: "Retry" })).not.toBeInTheDocument();
      expect(container.querySelector('[aria-busy="true"]')).not.toBeNull();
    } finally {
      vi.unstubAllGlobals();
    }
  });

  test("only calls vault endpoints", async () => {
    const rec = setup();
    const u = userEvent.setup();
    renderPage();
    await screen.findAllByRole("article");
    await u.click(screen.getByRole("button", { name: "Delete Cottage" }));
    await u.click(within(await screen.findByRole("alertdialog")).getByRole("button", { name: "Delete" }));
    await screen.findByText("Deleted");
    const paths = rec.calls.map((c) => c.path);
    expect(paths.length).toBeGreaterThan(0);
    // /api/settings is the harness's ThemeProvider, not the page (same allowance as GoalsPage.test).
    for (const p of paths) expect(p.startsWith("/api/vault") || p.startsWith("/api/antiforgery") || p === "/api/settings").toBe(true);
    for (const p of paths) expect(p).not.toContain("123456789");
  });
});
