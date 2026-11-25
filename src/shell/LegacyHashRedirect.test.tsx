import { screen } from "@testing-library/react";
import { http, HttpResponse } from "msw";
import { useLocation } from "react-router";
import { beforeEach, describe, expect, test } from "vitest";
import App from "../App";
import {
  emptySavingsFixture,
  settingsFixture,
  monthFixture,
  reportsFixture,
  billsFixture,
} from "../test/fixtures";
import { renderWithProviders } from "../test/render";
import { server } from "../test/server";

function Loc() {
  const l = useLocation();
  return <output data-testid="loc">{l.pathname + l.search + l.hash}</output>;
}

beforeEach(() => {
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/settings", () => HttpResponse.json(settingsFixture())),
    http.get("/api/savings", () => HttpResponse.json(emptySavingsFixture())),
    http.get("/api/budget/month", () => HttpResponse.json(monthFixture())),
    http.get("/api/reports", ({ request }) =>
      HttpResponse.json(
        reportsFixture(Number(new URL(request.url).searchParams.get("months"))),
      ),
    ),
    http.get("/api/budget/upcoming-bills", () =>
      HttpResponse.json(billsFixture()),
    ),
    http.get("/api/transactions", () =>
      HttpResponse.json({ items: [], total: 0, page: 1, pageSize: 100 }),
    ),
    http.get("/api/*", () => HttpResponse.json({})),
  );
});

describe("LegacyHashRedirect", () => {
  test("redirects a legacy hash on load", async () => {
    renderWithProviders(
      <>
        <App />
        <Loc />
      </>,
      { route: "/money/#savings" },
    );
    expect(
      await screen.findByRole("heading", { name: "Goals" }),
    ).toBeInTheDocument();
    expect(screen.getByTestId("loc")).toHaveTextContent(/^\/goals$/);
    expect(window.location.hash).toBe("");
  });

  test("leaves an unknown hash alone", async () => {
    renderWithProviders(
      <>
        <App />
        <Loc />
      </>,
      { route: "/money/#nope" },
    );
    expect(await screen.findByRole("link", { name: "Budget" })).toBeInTheDocument();
    expect(screen.getByTestId("loc")).toHaveTextContent("/#nope");
    expect(
      screen.queryByRole("heading", { name: "Goals" }),
    ).not.toBeInTheDocument();
  });
});
