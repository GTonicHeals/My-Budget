import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { describe, expect, it } from "vitest";
import { emptyReportsFixture, reportsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { TrendCard } from "./TrendCard";

function track() {
  const seen: string[] = [];
  server.use(
    http.get("/api/reports", ({ request }) => {
      const m = new URL(request.url).searchParams.get("months") ?? "";
      seen.push(m);
      return HttpResponse.json(reportsFixture(Number(m)));
    }),
  );
  return seen;
}

describe("TrendCard", () => {
  it("requests 6 months by default and 12 on 1Y", async () => {
    const seen = track();
    renderWithProviders(<TrendCard isSelf />);
    expect(await screen.findByText("Spending by month")).toBeInTheDocument();
    await waitFor(() => expect(seen).toContain("6"));
    await userEvent.click(screen.getByRole("button", { name: "1Y" }));
    await waitFor(() => expect(seen).toContain("12"));
  });

  it("legend swatches use the category identity colour", async () => {
    track();
    const { container } = renderWithProviders(<TrendCard isSelf />);
    await screen.findByText("Spending by month");
    const swatches = Array.from(container.querySelectorAll<HTMLElement>("li > span[aria-hidden]"));
    expect(swatches.length).toBeGreaterThan(0);
    expect(swatches[0].getAttribute("style")).toMatch(/var\(--cat-\d+\)|#/);
  });

  it("is hidden when no month has spend", async () => {
    let asked = false;
    server.use(http.get("/api/reports", () => ((asked = true), HttpResponse.json(emptyReportsFixture()))));
    const { container } = renderWithProviders(<TrendCard isSelf />);
    await waitFor(() => expect(asked).toBe(true));
    await new Promise((r) => setTimeout(r, 30));
    expect(screen.queryByText("Spending by month")).toBeNull();
    expect(container.textContent).not.toMatch(/No spending/);
  });

  it("is hidden when fewer than 2 months have spend", async () => {
    server.use(
      http.get("/api/reports", ({ request }) => {
        const r = reportsFixture(Number(new URL(request.url).searchParams.get("months")));
        const last = r.trend.length - 1;
        return HttpResponse.json({
          ...r,
          categories: r.categories.map((c) => ({ ...c, monthlyMinor: c.monthlyMinor.map((v, i) => (i === last ? v : 0)) })),
        });
      }),
    );
    renderWithProviders(<TrendCard isSelf />);
    await new Promise((r) => setTimeout(r, 50));
    expect(screen.queryByText("Spending by month")).toBeNull();
    expect(screen.queryByRole("img")).toBeNull();
  });

  it("keeps the range chips when a narrow window has fewer than 2 spend months", async () => {
    server.use(
      http.get("/api/reports", ({ request }) => {
        const n = Number(new URL(request.url).searchParams.get("months"));
        const r = reportsFixture(n);
        if (n !== 3) return HttpResponse.json(r);
        const last = r.trend.length - 1;
        return HttpResponse.json({
          ...r,
          categories: r.categories.map((c) => ({ ...c, monthlyMinor: c.monthlyMinor.map((v, i) => (i === last ? v : 0)) })),
        });
      }),
    );
    renderWithProviders(<TrendCard isSelf />);
    await screen.findByText("Spending by month");
    await userEvent.click(screen.getByRole("button", { name: "3M" }));
    await waitFor(() => expect(screen.getByRole("button", { name: "3M" })).toHaveAttribute("aria-pressed", "true"));
    expect(screen.getByText("Spending by month")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "6M" }));
    expect(screen.getByRole("button", { name: "6M" })).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByRole("button", { name: "1Y" })).toBeEnabled();
  });

  it("still renders chart and chips when the 12-month query fails", async () => {
    server.use(
      http.get("/api/reports", ({ request }) => {
        const n = Number(new URL(request.url).searchParams.get("months"));
        if (n === 12) return HttpResponse.json("boom", { status: 500 });
        return HttpResponse.json(reportsFixture(n));
      }),
    );
    renderWithProviders(<TrendCard isSelf />);
    expect(await screen.findByText("Spending by month")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "3M" })).toBeInTheDocument();
  });

  it("renders nothing for a non-self owner", () => {
    track();
    const { container } = renderWithProviders(<TrendCard isSelf={false} />);
    expect(screen.queryByText("Spending by month")).toBeNull();
    expect(container.textContent).toBe("");
  });
});
