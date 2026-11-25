import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useLocation } from "react-router";
import { afterEach, describe, expect, it } from "vitest";
import { launchChangelogFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { LaunchCard } from "./LaunchCard";

afterEach(() => server.events.removeAllListeners());

function Probe() {
  const l = useLocation();
  return <output data-testid="loc">{l.pathname + l.search}</output>;
}

interface Opts {
  seen?: boolean;
  highlights?: boolean;
  seenStatus?: number;
  postStatus?: number;
}

function setup({ seen = false, highlights = true, seenStatus = 200, postStatus = 204 }: Opts = {}) {
  const counts = { posts: 0, changelog: 0 };
  const changelog = launchChangelogFixture();
  if (!highlights) changelog.releases[0].highlights = [];
  server.use(
    http.get("/api/money/whats-new", () =>
      seenStatus === 200
        ? HttpResponse.json({ currentVersion: "1.0", seen })
        : HttpResponse.json({ title: "Boom" }, { status: seenStatus }),
    ),
    http.get("/api/changelog", () => {
      counts.changelog++;
      return HttpResponse.json(changelog);
    }),
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.post("/api/money/whats-new/seen", () => {
      counts.posts++;
      return new HttpResponse(null, { status: postStatus });
    }),
  );
  return counts;
}

const renderCard = () =>
  renderWithProviders(
    <>
      <LaunchCard />
      <Probe />
    </>,
    { route: "/money/?m=2026-10" },
  );

describe("LaunchCard", () => {
  it("opens with the version title, welcome line and six highlights when unseen", async () => {
    setup();
    renderCard();
    const dialog = await screen.findByRole("dialog", { name: "Budget 1.0" });
    expect(within(dialog).getByText("Your budget, rebuilt for your phone.")).toBeInTheDocument();
    expect(within(dialog).getAllByRole("listitem")).toHaveLength(6);
    expect(within(dialog).getByText("Goals and debts")).toBeInTheDocument();
    expect(within(dialog).getByText("One shared plan with your partner.")).toBeInTheDocument();
  });

  it("focuses Got it when it opens", async () => {
    setup();
    renderCard();
    const dialog = await screen.findByRole("dialog", { name: "Budget 1.0" });
    await waitFor(() => expect(within(dialog).getByRole("button", { name: "Got it" })).toHaveFocus());
  });

  it("stays closed when already seen, without fetching the changelog", async () => {
    const counts = setup({ seen: true });
    renderCard();
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    expect(counts.changelog).toBe(0);
  });

  it("stays closed when the release has no highlights", async () => {
    const counts = setup({ highlights: false });
    renderCard();
    await waitFor(() => expect(counts.changelog).toBe(1));
    await new Promise((r) => setTimeout(r, 50));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("stays closed when the seen check fails", async () => {
    setup({ seenStatus: 500 });
    renderCard();
    await new Promise((r) => setTimeout(r, 100));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("Got it posts seen once and closes", async () => {
    const counts = setup();
    renderCard();
    await screen.findByRole("dialog", { name: "Budget 1.0" });
    await userEvent.click(screen.getByRole("button", { name: "Got it" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    await waitFor(() => expect(counts.posts).toBe(1));
    expect(screen.getByTestId("loc")).toHaveTextContent("/?m=2026-10");
  });

  it("the Close button also marks seen", async () => {
    const counts = setup();
    renderCard();
    await screen.findByRole("dialog", { name: "Budget 1.0" });
    await userEvent.click(screen.getByRole("button", { name: "Close" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    await waitFor(() => expect(counts.posts).toBe(1));
  });

  it("Escape also marks seen", async () => {
    const counts = setup();
    renderCard();
    await screen.findByRole("dialog", { name: "Budget 1.0" });
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    await waitFor(() => expect(counts.posts).toBe(1));
  });

  it("See everything new marks seen and navigates to /whats-new, keeping the month", async () => {
    const counts = setup();
    renderCard();
    await screen.findByRole("dialog", { name: "Budget 1.0" });
    await userEvent.click(screen.getByRole("button", { name: "See everything new" }));
    await waitFor(() => expect(screen.getByTestId("loc")).toHaveTextContent("/whats-new?m=2026-10"));
    await waitFor(() => expect(counts.posts).toBe(1));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("closes even when the seen POST fails, with no alert and no retry loop", async () => {
    const counts = setup({ postStatus: 500 });
    renderCard();
    await screen.findByRole("dialog", { name: "Budget 1.0" });
    await userEvent.click(screen.getByRole("button", { name: "Got it" }));
    await waitFor(() => expect(counts.posts).toBe(1));
    await new Promise((r) => setTimeout(r, 100));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(counts.posts).toBe(1);
  });
});
