import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { Route, Routes, useLocation } from "react-router";
import { emptyReportsFixture, reportsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { AnalyzePage } from "./AnalyzePage";

const ROUTE = "/money/analyze?m=2026-11";

function Probe() {
  const loc = useLocation();
  return <div data-testid="loc">{loc.pathname + loc.search}</div>;
}

function renderPage(route = ROUTE) {
  return renderWithProviders(
    <>
      <Routes>
        <Route path="/analyze" element={<AnalyzePage />} />
        <Route path="/activity" element={<p data-testid="activity">{"activity"}</p>} />
      </Routes>
      <Probe />
    </>,
    { route },
  );
}

function recordReports(seen: string[], build = reportsFixture) {
  server.use(
    http.get("/api/reports", ({ request }) => {
      const months = new URL(request.url).searchParams.get("months") ?? "";
      seen.push(months);
      return HttpResponse.json(build(Number(months)));
    }),
  );
}

describe("AnalyzePage", () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date(2026, 10, 21));
  });
  afterEach(() => vi.useRealTimers());

  it("requests 6 months by default and renders every section", async () => {
    const seen: string[] = [];
    recordReports(seen);
    renderPage();
    expect(await screen.findByRole("heading", { level: 1, name: "Analyze" })).toBeInTheDocument();
    expect(await screen.findByText("Jun 2026 – Nov 2026")).toBeInTheDocument();
    for (const name of ["This month", "Insights", "Where it goes", "Top merchants", "By weekday", "Subscriptions", "Habits"]) {
      expect(screen.getByRole("heading", { level: 2, name })).toBeInTheDocument();
    }
    expect(screen.getByRole("button", { name: "6 months" })).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByRole("button", { name: "3 months" })).toHaveAttribute("aria-pressed", "false");
    expect(seen).toEqual(["6"]);
  });

  it("12 months writes ?months=12, keeps ?view=month and shows the old content while loading", async () => {
    let release: () => void = () => {};
    const gate = new Promise<void>((r) => (release = r));
    server.use(
      http.get("/api/reports", async ({ request }) => {
        const months = Number(new URL(request.url).searchParams.get("months"));
        if (months === 12) await gate;
        return HttpResponse.json(reportsFixture(months));
      }),
    );
    renderPage("/money/analyze?m=2026-11&view=month");
    expect(await screen.findByText("Jun 2026 – Nov 2026")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "12 months" }));
    await waitFor(() => expect(screen.getByTestId("loc").textContent).toContain("months=12"));
    expect(screen.getByText("Jun 2026 – Nov 2026")).toBeInTheDocument();
    expect(document.querySelector('[aria-busy="true"]')).not.toBeNull();
    release();
    expect(await screen.findByText("Dec 2025 – Nov 2026")).toBeInTheDocument();
    expect(document.querySelector('[aria-busy="true"]')).toBeNull();
    const loc = screen.getByTestId("loc").textContent ?? "";
    expect(loc).toContain("months=12");
    expect(loc).toContain("view=month");
  });

  it("?months=3 and ?view=month are read from the URL", async () => {
    const seen: string[] = [];
    recordReports(seen);
    renderPage("/money/analyze?m=2026-11&months=3&view=month");
    expect(await screen.findByRole("img", { name: "Income versus spending by month" })).toBeInTheDocument();
    expect(seen).toEqual(["3"]);
    expect(screen.getByRole("button", { name: "3 months" })).toHaveAttribute("aria-pressed", "true");
  });

  it("tapping a category row opens Activity filtered for the window", async () => {
    recordReports([]);
    renderPage();
    await userEvent.click(await screen.findByRole("link", { name: /^Dining,/ }));
    expect(screen.getByTestId("activity")).toBeInTheDocument();
    expect(screen.getByTestId("loc").textContent).toBe(
      "/activity?categoryId=5&from=2026-06-01&m=2026-11",
    );
  });

  it("brand-new account shows every empty copy and no NaN", async () => {
    recordReports([], emptyReportsFixture);
    renderPage();
    expect(await screen.findByText("No spending yet this month.")).toBeInTheDocument();
    expect(screen.getByText(/Nothing stands out/)).toBeInTheDocument();
    expect(screen.getByText("Add a merchant or note to your transactions to see who you pay most.")).toBeInTheDocument();
    expect(screen.getAllByText("No spending in this window yet.").length).toBeGreaterThanOrEqual(1);
    expect(screen.getByText("No active recurring expenses.")).toBeInTheDocument();
    expect(screen.getByText("No repeat-purchase habits detected.")).toBeInTheDocument();
    expect(document.body.innerHTML).not.toMatch(/NaN|Infinity/);
  });

  it("500 shows the error and Retry refetches", async () => {
    let calls = 0;
    server.use(
      http.get("/api/reports", () => {
        calls += 1;
        return new HttpResponse(null, { status: 500 });
      }),
    );
    renderPage();
    expect(await screen.findByText("Couldn't load your analysis.")).toBeInTheDocument();
    expect(calls).toBe(1);
    await userEvent.click(screen.getByRole("button", { name: "Retry" }));
    await waitFor(() => expect(calls).toBe(2));
  });

  it("never calls a non-reports endpoint", async () => {
    const seen: string[] = [];
    recordReports(seen);
    renderPage();
    await screen.findByText("Jun 2026 – Nov 2026");
    expect(seen).toEqual(["6"]);
  });
});
