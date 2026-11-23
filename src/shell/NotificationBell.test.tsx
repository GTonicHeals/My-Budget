import { act, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { afterEach, describe, expect, it, vi } from "vitest";
import { http, HttpResponse } from "msw";
import { NotificationBell } from "./NotificationBell";
import { notificationFeed } from "../test/fixtures";
import { renderWithProviders } from "../test/render";
import { server } from "../test/server";

afterEach(() => vi.useRealTimers());

const item = (id: number, read = false) => ({
  id,
  kind: "CapChanged",
  text: `Sam changed Groceries to $${id}00`,
  createdAt: new Date(Date.now() - 5 * 60_000).toISOString(),
  read,
});

function feed(f: ReturnType<typeof notificationFeed>) {
  server.use(http.get("/api/notifications", () => HttpResponse.json(f)));
}

describe("NotificationBell", () => {
  it("shows the unread badge and an accessible label", async () => {
    feed(notificationFeed({ unread: 3, items: [item(1), item(2), item(3)] }));
    renderWithProviders(<NotificationBell />);
    const btn = await screen.findByRole("button", { name: "Notifications, 3 unread" });
    expect(btn).toHaveTextContent("3");
  });

  it("has a plain label and no badge at zero", async () => {
    feed(notificationFeed());
    renderWithProviders(<NotificationBell />);
    const btn = await screen.findByRole("button", { name: "Notifications" });
    expect(btn).not.toHaveTextContent(/\d/);
  });

  it("caps the badge at 9+", async () => {
    feed(notificationFeed({ unread: 14, items: [item(1)] }));
    renderWithProviders(<NotificationBell />);
    expect(await screen.findByText("9+")).toBeInTheDocument();
  });

  it("opens the sheet with item text and marks all read", async () => {
    let unread = 2;
    let body: unknown;
    server.use(
      http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
      http.get("/api/notifications", () =>
        HttpResponse.json(notificationFeed({ unread, items: [item(1, unread === 0), item(2, unread === 0)] })),
      ),
      http.post("/api/notifications/read", async ({ request }) => {
        body = await request.json();
        unread = 0;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderWithProviders(<NotificationBell />);
    await userEvent.click(await screen.findByRole("button", { name: "Notifications, 2 unread" }));
    expect(await screen.findByText("Sam changed Groceries to $100")).toBeInTheDocument();
    expect(screen.getAllByText("5 min ago")).toHaveLength(2);
    expect(body).toBeUndefined(); // opening does not auto-mark
    await userEvent.click(screen.getByRole("button", { name: "Mark all read" }));
    await waitFor(() => expect(body).toEqual({ ids: null }));
    await waitFor(() => expect(screen.getByRole("button", { name: "Mark all read" })).toBeDisabled());
    // The bell sits behind the modal (aria-hidden); its badge is gone.
    expect(screen.getByRole("button", { name: "Notifications", hidden: true })).toBeInTheDocument();
  });

  it("shows the empty state", async () => {
    feed(notificationFeed());
    renderWithProviders(<NotificationBell />);
    await userEvent.click(await screen.findByRole("button", { name: "Notifications" }));
    expect(
      await screen.findByText("Nothing new. When your partner changes the plan, it shows up here."),
    ).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Mark all read" })).toBeDisabled();
  });

  it("polls every 60s", async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true });
    let gets = 0;
    server.use(
      http.get("/api/notifications", () => {
        gets++;
        return HttpResponse.json(notificationFeed());
      }),
    );
    renderWithProviders(<NotificationBell />);
    await waitFor(() => expect(gets).toBe(1));
    await act(async () => {
      await vi.advanceTimersByTimeAsync(60_000);
    });
    await waitFor(() => expect(gets).toBe(2));
  });
});
