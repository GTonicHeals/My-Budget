import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

// Every page renders the shell, whose bell polls the feed; default to an empty one.
export const server = setupServer(http.get("/api/notifications", () => HttpResponse.json({ unread: 0, items: [] })));
