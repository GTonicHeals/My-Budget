import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useLocation } from "react-router";
import { useMonth } from "../../shell/MonthContext";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { BudgetOwner } from "../../api/types";
import {
  categoriesFixture,
  JOINT_OWNER,
  OTHER_OWNER,
  SELF_OWNER,
  settingsFixture,
  txnPageFixture,
} from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { resetNotesBootstrapForTests } from "./notes";
import { TransactionsTab } from "./TransactionsTab";

let txnRequests: URLSearchParams[];
let deletes: string[];
let owners: BudgetOwner[];

function Probe() {
  const l = useLocation();
  return <output data-testid="loc">{l.search}</output>;
}

function setup(route: string) {
  return renderWithProviders(
    <>
      <TransactionsTab />
      <Probe />
    </>,
    { route },
  );
}
const loc = () => screen.getByTestId("loc").textContent ?? "";
const last = () => txnRequests[txnRequests.length - 1];

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
  localStorage.clear();
  resetNotesBootstrapForTests();
  txnRequests = [];
  deletes = [];
  owners = [SELF_OWNER, JOINT_OWNER];
  server.use(
    http.get("/api/settings", () => HttpResponse.json(settingsFixture({ owners, jointBudgets: owners.filter((o) => !o.isSelf && o.canEdit) }))),
    http.get("/api/categories", () => HttpResponse.json(categoriesFixture())),
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/transactions", ({ request }) => {
      txnRequests.push(new URL(request.url).searchParams);
      return HttpResponse.json(txnPageFixture());
    }),
    http.delete("/api/transactions/:id", ({ request, params }) => {
      deletes.push(`${params.id}${new URL(request.url).search}`);
      return new HttpResponse(null, { status: 204 });
    }),
  );
});
afterEach(() => vi.useRealTimers());

describe("TransactionsTab", () => {
  test("loads November by default: dateFrom=2026-11-01&dateTo=2026-11-30, sort=Date, dir=desc, page=0, pageSize=25", async () => {
    setup("/money/activity?m=2026-11");
    await screen.findByText("Weekly shop");
    const q = last();
    expect(q.get("dateFrom")).toBe("2026-11-01");
    expect(q.get("dateTo")).toBe("2026-11-30");
    expect(q.get("sort")).toBe("Date");
    expect(q.get("dir")).toBe("desc");
    expect(q.get("page")).toBe("0");
    expect(q.get("pageSize")).toBe("25");
    expect(q.has("ownerId")).toBe(false);
  });

  test("typing a search queries all time and the date button reads 'All time (search)'", async () => {
    setup("/money/activity?m=2026-11");
    await screen.findByText("Weekly shop");
    await userEvent.type(screen.getByLabelText("Search transactions"), "coffee");
    await waitFor(() => expect(last().get("search")).toBe("coffee"));
    expect(last().has("dateFrom")).toBe(false);
    expect(last().has("dateTo")).toBe(false);
    expect(screen.getByRole("button", { name: /All time \(search\)/ })).toBeInTheDocument();
  });

  test("removing the search chip returns to the month window", async () => {
    setup("/money/activity?m=2026-11&search=coffee");
    await screen.findByText("Weekly shop");
    expect(last().has("dateFrom")).toBe(false);
    await userEvent.click(screen.getByRole("button", { name: /Remove filter .*coffee/i }));
    await waitFor(() => expect(last().get("dateFrom")).toBe("2026-11-01"));
    expect(last().has("search")).toBe(false);
  });

  test("Home deep link /activity?categoryId=3&owner=u3&m=2026-11 opens Jo's ledger filtered to Groceries", async () => {
    setup("/money/activity?categoryId=3&owner=u3&m=2026-11");
    await screen.findByText("Weekly shop");
    expect(last().get("ownerId")).toBe("u3");
    expect(last().get("categoryId")).toBe("3");
    expect(screen.getByLabelText("Whose ledger")).toHaveDisplayValue("Jo · joint");
  });

  test("switching ledger clears category and page and requests ?ownerId=u3", async () => {
    setup("/money/activity?categoryId=3&page=1&m=2026-11");
    await screen.findByText("Weekly shop");
    await userEvent.selectOptions(screen.getByLabelText("Whose ledger"), "u3");
    await waitFor(() => expect(last().get("ownerId")).toBe("u3"));
    expect(last().has("categoryId")).toBe(false);
    expect(last().get("page")).toBe("0");
    expect(loc()).toContain("owner=u3");
    expect(loc()).not.toContain("categoryId");
    expect(loc()).not.toContain("page");
  });

  test("403 on a shared ledger falls back to your own ledger without an error", async () => {
    server.use(
      http.get("/api/transactions", ({ request }) => {
        const p = new URL(request.url).searchParams;
        txnRequests.push(p);
        if (p.get("ownerId")) return HttpResponse.json({ message: "Forbidden" }, { status: 403 });
        return HttpResponse.json(txnPageFixture());
      }),
    );
    setup("/money/activity?owner=u3&categoryId=3&m=2026-11");
    await screen.findByText("Weekly shop");
    expect(loc()).not.toContain("owner");
    expect(loc()).not.toContain("categoryId");
    expect(last().has("ownerId")).toBe(false);
    expect(screen.queryByText("Couldn't load transactions.")).not.toBeInTheDocument();
  });

  test("delete: confirm dialog shows the row, DELETE /api/transactions/105, toast 'Transaction deleted', list refetches", async () => {
    setup("/money/activity?m=2026-11");
    await screen.findByText("Milk");
    await userEvent.click(screen.getByRole("button", { name: "Edit Milk" }));
    await userEvent.click(await screen.findByRole("button", { name: "Delete" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(within(dialog).getByText("Delete transaction?")).toBeInTheDocument();
    expect(
      within(dialog).getByText("This permanently removes it from your ledger and can't be undone."),
    ).toBeInTheDocument();
    expect(within(dialog).getByText("Milk")).toBeInTheDocument();
    expect(within(dialog).getByText(/Groceries · /)).toBeInTheDocument();
    const before = txnRequests.length;
    await userEvent.click(within(dialog).getByRole("button", { name: "Delete transaction" }));
    expect(await screen.findByText("Transaction deleted")).toBeInTheDocument();
    expect(deletes).toEqual(["105"]);
    await waitFor(() => expect(txnRequests.length).toBeGreaterThan(before));
  });

  test("joint delete uses the joint copy and ?ownerId=u3", async () => {
    setup("/money/activity?owner=u3&m=2026-11");
    await screen.findByText("Milk");
    await userEvent.click(screen.getByRole("button", { name: "Edit Milk" }));
    await userEvent.click(await screen.findByRole("button", { name: "Delete" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(
      within(dialog).getByText("This permanently removes it from the joint budget's ledger and can't be undone."),
    ).toBeInTheDocument();
    await userEvent.click(within(dialog).getByRole("button", { name: "Delete transaction" }));
    await screen.findByText("Transaction deleted");
    expect(deletes).toEqual(["105?ownerId=u3"]);
  });

  test("deleting the last row on page 3 steps back to page 2", async () => {
    let deleted = false;
    server.use(
      http.get("/api/transactions", ({ request }) => {
        const p = new URL(request.url).searchParams;
        txnRequests.push(p);
        if (p.get("page") === "2") {
          return HttpResponse.json(
            deleted
              ? { items: [], totalItems: 50, page: 2, pageSize: 25, canEdit: true }
              : txnPageFixture({ items: [txnPageFixture().items[4]], totalItems: 51, page: 2 }),
          );
        }
        return HttpResponse.json(txnPageFixture({ totalItems: 50, page: Number(p.get("page")) }));
      }),
      http.delete("/api/transactions/:id", () => {
        deleted = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    setup("/money/activity?page=2&m=2026-11");
    await userEvent.click(await screen.findByRole("button", { name: "Edit Milk" }));
    await userEvent.click(await screen.findByRole("button", { name: "Delete" }));
    await userEvent.click(await screen.findByRole("button", { name: "Delete transaction" }));
    await waitFor(() => expect(last().get("page")).toBe("1"));
    expect(loc()).toContain("page=1");
  });

  test("?add=1 opens the add sheet and removes add from the URL", async () => {
    setup("/money/activity?add=1&m=2026-11");
    expect(await screen.findByRole("dialog", { name: "Add transaction" })).toBeInTheDocument();
    await waitFor(() => expect(loc()).not.toContain("add="));
    expect(loc()).toContain("m=2026-11");
  });

  test("view-only ledger: + Add sheet targets Mine", async () => {
    owners = [SELF_OWNER, OTHER_OWNER];
    const posts: unknown[] = [];
    server.use(
      http.post("/api/transactions", async ({ request }) => {
        posts.push(await request.json());
        return new HttpResponse(null, { status: 204 });
      }),
      http.get("/api/transactions", ({ request }) => {
        txnRequests.push(new URL(request.url).searchParams);
        return HttpResponse.json(txnPageFixture({ canEdit: false }));
      }),
    );
    setup("/money/activity?owner=u2&add=1&m=2026-11");
    const dialog = await screen.findByRole("dialog", { name: "Add transaction" });
    expect(within(dialog).queryByLabelText("Budget")).not.toBeInTheDocument();
    await userEvent.type(within(dialog).getByLabelText("Amount"), "5");
    await userEvent.click(within(dialog).getByRole("button", { name: /^(Add|Save)/ }));
    await waitFor(() => expect(posts).toHaveLength(1));
    expect(posts[0]).toMatchObject({ ownerId: null });
  });

  test("changing the month resets the page to 0 while following the month", async () => {
    function NextMonth() {
      return <button onClick={useMonth().next}>next-month</button>;
    }
    renderWithProviders(
      <>
        <TransactionsTab />
        <Probe />
        <NextMonth />
      </>,
      { route: "/money/activity?page=2&m=2026-11" },
    );
    await screen.findByText("Weekly shop");
    expect(loc()).toContain("page=2");
    await userEvent.click(screen.getByRole("button", { name: "next-month" }));
    await waitFor(() => expect(loc()).not.toContain("page="));
    expect(loc()).toContain("m=2026-12");
  });

  test("500 shows Couldn't load transactions. and Retry refetches", async () => {
    let fail = true;
    server.use(
      http.get("/api/transactions", ({ request }) => {
        txnRequests.push(new URL(request.url).searchParams);
        return fail ? HttpResponse.json({ message: "boom" }, { status: 500 }) : HttpResponse.json(txnPageFixture());
      }),
    );
    setup("/money/activity?m=2026-11");
    expect(await screen.findByText("Couldn't load transactions.")).toBeInTheDocument();
    fail = false;
    await userEvent.click(screen.getByRole("button", { name: "Retry" }));
    expect(await screen.findByText("Weekly shop")).toBeInTheDocument();
  });

  test("401 keeps the skeleton while the login redirect is in flight (no error card)", async () => {
    const assign = vi.fn();
    vi.stubGlobal("location", { ...window.location, assign });
    try {
      server.use(
        http.get("/api/transactions", ({ request }) => {
          txnRequests.push(new URL(request.url).searchParams);
          return new HttpResponse(null, { status: 401 });
        }),
      );
      const { container } = setup("/money/activity?m=2026-11");
      await waitFor(() => expect(assign).toHaveBeenCalled());
      await waitFor(() => expect(txnRequests.length).toBeGreaterThan(0));
      expect(screen.queryByText(/Couldn't load/)).not.toBeInTheDocument();
      expect(screen.getByTestId("txn-skeleton")).toHaveAttribute("aria-busy", "true");
      expect(container.querySelector('[aria-busy="true"]')).not.toBeNull();
    } finally {
      vi.unstubAllGlobals();
    }
  });
});

describe("TransactionsTab on a phone", () => {
  const realMatchMedia = window.matchMedia;
  beforeEach(() => {
    window.matchMedia = ((q: string) => ({
      matches: true, media: q, onchange: null, addEventListener: () => {}, removeEventListener: () => {},
      addListener: () => {}, removeListener: () => {}, dispatchEvent: () => false,
    })) as typeof window.matchMedia;
  });
  afterEach(() => {
    window.matchMedia = realMatchMedia;
  });

  test("without a joint ledger the Filter sheet has no Ledger control or label", async () => {
    owners = [SELF_OWNER];
    setup("/money/activity?m=2026-11");
    await userEvent.click(await screen.findByRole("button", { name: "Filter" }));
    const dialog = await screen.findByRole("dialog", { name: "Filter" });
    expect(within(dialog).queryByText("Ledger")).toBeNull();
    expect(within(dialog).queryByLabelText("Whose ledger")).toBeNull();
  });

  test("with a joint ledger Reset returns to your own ledger and the badge to zero", async () => {
    setup("/money/activity?owner=u3&kind=Income&m=2026-11");
    const btn = await screen.findByRole("button", { name: "Filter, 2 active" });
    await userEvent.click(btn);
    const dialog = await screen.findByRole("dialog", { name: "Filter" });
    expect(within(dialog).getByLabelText("Whose ledger")).toBeInTheDocument();
    await userEvent.click(within(dialog).getByRole("button", { name: "Reset" }));
    await waitFor(() => expect(loc()).not.toContain("owner"));
    expect(loc()).not.toContain("kind");
    expect(await screen.findByRole("button", { name: "Filter", hidden: true })).toBeInTheDocument();
  });
});
