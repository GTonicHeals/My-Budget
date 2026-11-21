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
    expect(screen.getByText("Spending by month")).toBeInTheDocument();
    await waitFor(() => expect(seen).toContain("6"));
    await userEvent.click(screen.getByRole("button", { name: "1Y" }));
    await waitFor(() => expect(seen).toContain("12"));
  });

  it("shows the empty message", async () => {
    server.use(http.get("/api/reports", () => HttpResponse.json(emptyReportsFixture())));
    renderWithProviders(<TrendCard isSelf />);
    expect(await screen.findByText("No spending yet in this period.")).toBeInTheDocument();
  });

  it("notes that trends are the user's own when not self", async () => {
    track();
    renderWithProviders(<TrendCard isSelf={false} />);
    expect(screen.getByText("Trends show your own spending.")).toBeInTheDocument();
  });
});
