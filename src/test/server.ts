import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

// Every page renders the shell, whose bell polls the feed; default to an empty one.
// The launch card (mounted in the shell) asks whether Budget 1.0 was seen; default to yes so it never opens.
export const server = setupServer(
  http.get("/api/notifications", () => HttpResponse.json({ unread: 0, items: [] })),
  http.get("/api/money/whats-new", () => HttpResponse.json({ currentVersion: "1.0", seen: true })),
);
