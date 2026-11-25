import { screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import type { ChangelogResponse } from "../../api/types";
import { changelogFixture, launchChangelogFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { WhatsNewPage } from "./WhatsNewPage";

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => {
  server.events.removeAllListeners();
  vi.useRealTimers();
});

function setup(data: ChangelogResponse = changelogFixture()) {
  const paths: string[] = [];
  server.use(http.get("/api/changelog", () => HttpResponse.json(data)));
  server.events.on("request:start", ({ request }) => paths.push(new URL(request.url).pathname));
  return paths;
}
const renderPage = () => renderWithProviders(<WhatsNewPage />, { route: "/money/whats-new" });

test("lists finance items only", async () => {
  setup();
  renderPage();
  expect(await screen.findByText("The new Budget app now has Vault.")).toBeInTheDocument();
  expect(screen.getByRole("heading", { level: 1, name: "What's new" })).toBeInTheDocument();
  expect(screen.queryByText(/Classic-only/)).not.toBeInTheDocument();
  expect(screen.queryByText(/Classic layout/)).not.toBeInTheDocument();
  expect(screen.queryByRole("region", { name: "4.1.0" })).not.toBeInTheDocument();
  expect(screen.getByRole("region", { name: "4.2.0" })).toBeInTheDocument();
  expect(screen.getByText("Version 4.2.0")).toBeInTheDocument();
  expect(screen.getByText("In progress")).toBeInTheDocument();
});

test("detail expands", async () => {
  setup();
  renderPage();
  const btn = await screen.findByRole("button", { name: /The new Budget app now has Vault\./ });
  expect(btn).toHaveAttribute("aria-expanded", "false");
  expect(screen.queryByText("Keep account numbers encrypted.")).not.toBeInTheDocument();
  await userEvent.click(btn);
  expect(btn).toHaveAttribute("aria-expanded", "true");
  expect(screen.getByText("Keep account numbers encrypted.")).toBeInTheDocument();
  expect(screen.getByRole("button", { name: /Budgets save when you leave the field\./ })).toBeDisabled();
});

test("filters", async () => {
  setup();
  renderPage();
  await screen.findByText("The new Budget app now has Vault.");
  const group = screen.getByRole("group", { name: "Filter changes" });
  await userEvent.click(within(group).getByRole("button", { name: "Fixed" }));
  expect(within(group).getByRole("button", { name: "Fixed" })).toHaveAttribute("aria-pressed", "true");
  expect(screen.getByText("The old export button.")).toBeInTheDocument();
  expect(screen.queryByText("The new Budget app now has Vault.")).not.toBeInTheDocument();
  await userEvent.click(within(group).getByRole("button", { name: "Changed" }));
  expect(screen.getByText("Nothing to show for this filter.")).toBeInTheDocument();
});

test("changing the filter collapses expanded items", async () => {
  const d: ChangelogResponse = {
    currentVersion: "1.0.0",
    currentMoneyVersion: null,
    releases: [
      {
        version: "1.0.0",
        date: "2026-11-03",
        isUnreleased: false,
        moneyVersion: null,
        highlights: [],
        changes: [
          { kind: "Added", headline: "First thing", detail: "First detail", finance: true },
          { kind: "Fixed", headline: "Second thing", detail: "Second detail", finance: true },
        ],
      },
    ],
  };
  setup(d);
  renderPage();
  await userEvent.click(await screen.findByRole("button", { name: /First thing/ }));
  expect(screen.getByText("First detail")).toBeInTheDocument();
  const group = screen.getByRole("group", { name: "Filter changes" });
  await userEvent.click(within(group).getByRole("button", { name: "Fixed" }));
  expect(screen.getByRole("button", { name: /Second thing/ })).toHaveAttribute("aria-expanded", "false");
  expect(screen.queryByText("Second detail")).not.toBeInTheDocument();
});

test("no finance items", async () => {
  const d = changelogFixture();
  d.releases.forEach((r) => r.changes.forEach((c) => (c.finance = false)));
  setup(d);
  renderPage();
  expect(await screen.findByText("Nothing new yet.")).toBeInTheDocument();
  expect(screen.queryByText(/Classic/)).not.toBeInTheDocument();
});

test("tags read as text", async () => {
  setup();
  renderPage();
  await screen.findByText("The new Budget app now has Vault.");
  for (const t of ["New", "Fixed", "Removed"]) expect(screen.getAllByText(t).length).toBeGreaterThan(0);
});

test("shows an error with retry", async () => {
  server.use(http.get("/api/changelog", () => HttpResponse.json({ title: "Boom" }, { status: 500 })));
  renderPage();
  expect(await screen.findByText("Couldn't load what's new.", undefined, { timeout: 5000 })).toBeInTheDocument();
  expect(screen.getByRole("button", { name: "Retry" })).toBeInTheDocument();
});

test("only calls /api/changelog", async () => {
  const paths = setup();
  renderPage();
  await screen.findByText("The new Budget app now has Vault.");
  // /api/settings is the harness ThemeProvider, not the page.
  for (const p of paths.filter((x) => x.startsWith("/api"))) expect(p).toMatch(/^\/api\/(changelog|settings)$/);
  expect(paths).toContain("/api/changelog");
});

test("a Budget release shows its Budget version, older finance releases keep their 6.x label", async () => {
  setup(launchChangelogFixture());
  renderPage();
  expect(await screen.findByText("Version 1.0")).toBeInTheDocument();
  expect(screen.getByRole("region", { name: "1.0" })).toBeInTheDocument();
  expect(screen.getByRole("region", { name: "4.2.0" })).toBeInTheDocument();
  expect(screen.queryByRole("region", { name: "6.6.0" })).not.toBeInTheDocument();
});
