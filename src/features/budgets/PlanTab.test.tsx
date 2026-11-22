import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { BudgetOwner, BudgetReport } from "../../api/types";
import { budgetReportFixture, JOINT_OWNER, lockFixture, OTHER_OWNER } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { useMonth } from "../../shell/MonthContext";
import { PlanTab } from "./PlanTab";

type Body = Record<string, unknown>;

let reportRequests: URLSearchParams[];
let lockGets: number;
let caps: Body[];
let defaults: Body[];
let copies: Body[];
let locks: Body[];
let report: () => BudgetReport;

function NextMonth() {
  const { next } = useMonth();
  return (
    <button type="button" onClick={next}>
      test-next-month
    </button>
  );
}

function setup({
  owner,
  search = "",
  route = "/money/budgets?m=2026-11",
}: { owner?: BudgetOwner; search?: string; route?: string } = {}) {
  const onNewCategory = vi.fn();
  const utils = renderWithProviders(
    <>
      <PlanTab owner={owner} search={search} onNewCategory={onNewCategory} />
      <NextMonth />
    </>,
    { route },
  );
  return { ...utils, onNewCategory };
}

const rowOf = (id: number) => {
  const el = document.querySelector<HTMLElement>(`[data-cap="${id}"]`);
  if (!el) throw new Error(`no row ${id}`);
  return within(el);
};
/** The plan's own status line (Radix toasts also use role="status"). */
const statusLine = () => {
  const el = document.querySelector<HTMLElement>('p[role="status"]');
  if (!el) throw new Error("no status line");
  return el;
};
const input = (name: string) => screen.getByLabelText(`${name} budget`) as HTMLInputElement;

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
  reportRequests = [];
  lockGets = 0;
  caps = [];
  defaults = [];
  copies = [];
  locks = [];
  report = () => budgetReportFixture();
  server.use(
    http.get("/api/budget/report", ({ request }) => {
      reportRequests.push(new URL(request.url).searchParams);
      return HttpResponse.json(report());
    }),
    http.get("/api/budget/lock", () => {
      lockGets++;
      return HttpResponse.json(lockFixture());
    }),
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.post("/api/budget/cap", async ({ request }) => {
      caps.push((await request.json()) as Body);
      return new HttpResponse(null, { status: 204 });
    }),
    http.post("/api/budget/default", async ({ request }) => {
      defaults.push((await request.json()) as Body);
      return new HttpResponse(null, { status: 204 });
    }),
    http.post("/api/budget/copy-previous", async ({ request }) => {
      copies.push((await request.json()) as Body);
      return HttpResponse.json({ copied: 2 });
    }),
    http.post("/api/budget/lock", async ({ request }) => {
      const body = (await request.json()) as Body;
      locks.push(body);
      return HttpResponse.json(lockFixture({ locked: body.lock === true }));
    }),
  );
});
afterEach(() => vi.useRealTimers());

describe("PlanTab", () => {
  test("loads ?year=2026&month=11 without ownerId and shows the meter, table and note", async () => {
    setup();
    expect(await screen.findByRole("table", { name: "Monthly budgets" })).toBeInTheDocument();
    const q = reportRequests[0];
    expect(q.get("year")).toBe("2026");
    expect(q.get("month")).toBe("11");
    expect(q.has("ownerId")).toBe(false);
    expect(screen.getByRole("region", { name: "Month summary" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { name: "Monthly budget" })).toBeInTheDocument();
    expect(
      screen.getByText(
        "Changes save automatically. Pin a budget to repeat it every month; turn on Carry to roll unspent money (or overspending) into next month.",
      ),
    ).toBeInTheDocument();
    expect(statusLine()).toBeInTheDocument();
  });

  test("typing 700 for Groceries and blurring posts { categoryId: 3, year: 2026, month: 11, limit: 700, enableCarryOver: false, ownerId: null }; status 'All changes saved'", async () => {
    setup();
    await screen.findByRole("table");
    await userEvent.clear(input("Groceries"));
    await userEvent.type(input("Groceries"), "700");
    await userEvent.tab();
    await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
    expect(caps).toEqual([{ categoryId: 3, year: 2026, month: 11, limit: 700, enableCarryOver: false, ownerId: null }]);
    expect(input("Groceries").value).toBe("700");
  });

  test("tabbing through Transport (from default) without typing posts nothing", async () => {
    setup();
    await screen.findByRole("table");
    await userEvent.click(input("Transport"));
    await userEvent.tab();
    await userEvent.click(input("Transport"));
    await userEvent.keyboard("{Enter}");
    await new Promise((r) => setTimeout(r, 50));
    expect(caps).toEqual([]);
    expect(statusLine()).toHaveTextContent("");
  });

  test("'-5' reverts the Dining input to 250 and posts nothing", async () => {
    setup();
    await screen.findByRole("table");
    await userEvent.clear(input("Dining"));
    await userEvent.type(input("Dining"), "-5");
    await userEvent.tab();
    expect(input("Dining").value).toBe("250");
    await new Promise((r) => setTimeout(r, 50));
    expect(caps).toEqual([]);
  });

  test("a refetch after saving Groceries keeps the half-typed Dining draft", async () => {
    let release!: () => void;
    const held = new Promise<void>((r) => (release = r));
    server.use(
      http.post("/api/budget/cap", async ({ request }) => {
        caps.push((await request.json()) as Body);
        await held;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    setup();
    await screen.findByRole("table");
    await userEvent.clear(input("Groceries"));
    await userEvent.type(input("Groceries"), "700");
    await userEvent.clear(input("Dining")); // blurs Groceries -> save starts
    await userEvent.type(input("Dining"), "3");
    await waitFor(() => expect(statusLine()).toHaveTextContent("Saving…"));
    // The server now reports Groceries at $700.
    report = () => {
      const r = budgetReportFixture();
      r.rows = r.rows.map((x) =>
        x.categoryId === 3 ? { ...x, templateLimitMinor: 70000, limitMinor: 70000 } : x,
      );
      return r;
    };
    release();
    await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
    await waitFor(() => expect(reportRequests.length).toBe(2));
    expect(input("Dining").value).toBe("3");
    expect(input("Groceries").value).toBe("700");
    expect(caps).toHaveLength(1);
  });

  describe("editing a row again while its save is in flight saves the newer value afterwards", () => {
    function holdFirstCap() {
      let release!: () => void;
      const held = new Promise<void>((r) => (release = r));
      server.use(
        http.post("/api/budget/cap", async ({ request }) => {
          caps.push((await request.json()) as Body);
          if (caps.length === 1) await held;
          return new HttpResponse(null, { status: 204 });
        }),
      );
      return () => release();
    }

    test("re-typed value", async () => {
      const release = holdFirstCap();
      setup();
      await screen.findByRole("table");
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "800");
      await userEvent.tab();
      release();
      await waitFor(() => expect(caps).toHaveLength(2));
      expect(caps[1]).toEqual({ categoryId: 3, year: 2026, month: 11, limit: 800, enableCarryOver: false, ownerId: null });
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
      expect(input("Groceries").value).toBe("800");
    });

    test("Carry toggled", async () => {
      const release = holdFirstCap();
      setup();
      await screen.findByRole("table");
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await userEvent.click(rowOf(3).getByRole("switch"));
      release();
      await waitFor(() => expect(caps).toHaveLength(2));
      expect(caps[1]).toEqual({ categoryId: 3, year: 2026, month: 11, limit: 700, enableCarryOver: true, ownerId: null });
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
      expect(rowOf(3).getByRole("switch")).toHaveAttribute("aria-checked", "true");
    });

    test("switching month mid-save, then editing the same row, posts the new month", async () => {
      const release = holdFirstCap();
      setup();
      await screen.findByRole("table");
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await userEvent.click(screen.getByRole("button", { name: "test-next-month" }));
      await waitFor(() => expect(reportRequests.some((q) => q.get("month") === "12")).toBe(true));
      await waitFor(() => expect(input("Groceries").value).toBe("600"));
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "900");
      await userEvent.tab();
      release();
      await waitFor(() => expect(caps).toHaveLength(2));
      expect(caps[1]).toEqual({ categoryId: 3, year: 2026, month: 12, limit: 900, enableCarryOver: false, ownerId: null });
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
      expect(input("Groceries").value).toBe("900");
    });

    test("an edit requeued in November is not posted after switching to December", async () => {
      const release = holdFirstCap();
      setup();
      await screen.findByRole("table");
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "800");
      await userEvent.tab(); // requeued in November
      await userEvent.click(screen.getByRole("button", { name: "test-next-month" }));
      await waitFor(() => expect(reportRequests.some((q) => q.get("month") === "12")).toBe(true));
      release();
      await new Promise((r) => setTimeout(r, 50));
      expect(caps).toHaveLength(1);
      expect(statusLine()).not.toHaveTextContent("All changes saved");
    });

    test("re-typed back to the value being saved posts once", async () => {
      const release = holdFirstCap();
      setup();
      await screen.findByRole("table");
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await userEvent.click(input("Groceries"));
      await userEvent.tab();
      release();
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
      await new Promise((r) => setTimeout(r, 50));
      expect(caps).toHaveLength(1);
    });
  });

  describe("save status line", () => {
    function holdCaps() {
      const releases: Record<number, () => void> = {};
      server.use(
        http.post("/api/budget/cap", async ({ request }) => {
          const body = (await request.json()) as Body;
          caps.push(body);
          await new Promise<void>((r) => (releases[body.categoryId as number] = r));
          return new HttpResponse(null, { status: 204 });
        }),
      );
      return releases;
    }

    test("with two rows saving, the first finishing does not show 'All changes saved'", async () => {
      const releases = holdCaps();
      setup();
      await screen.findByRole("table");
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "700");
      await userEvent.tab();
      await userEvent.clear(input("Dining"));
      await userEvent.type(input("Dining"), "300");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(2));
      releases[3]();
      await new Promise((r) => setTimeout(r, 50));
      expect(statusLine()).toHaveTextContent("Saving");
      expect(statusLine()).not.toHaveTextContent("All changes saved");
      releases[caps[1].categoryId as number]();
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
    });

    test("status resets to idle when the month changes", async () => {
      setup();
      await screen.findByRole("table");
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "700");
      await userEvent.tab();
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
      await userEvent.click(screen.getByRole("button", { name: "test-next-month" }));
      await waitFor(() => expect(statusLine()).not.toHaveTextContent("All changes saved"));
    });

    test("a save failing after a month switch does not show the error on the new month", async () => {
      const releases = holdCaps();
      server.use(
        http.post("/api/budget/cap", async ({ request }) => {
          const body = (await request.json()) as Body;
          caps.push(body);
          await new Promise<void>((r) => (releases[body.categoryId as number] = r));
          return HttpResponse.json({ title: "Nope", detail: "Budget can't be negative." }, { status: 400 });
        }),
      );
      setup();
      await screen.findByRole("table");
      await userEvent.clear(input("Groceries"));
      await userEvent.type(input("Groceries"), "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await userEvent.click(screen.getByRole("button", { name: "test-next-month" }));
      await waitFor(() => expect(reportRequests.some((q) => q.get("month") === "12")).toBe(true));
      releases[3]();
      await new Promise((r) => setTimeout(r, 50));
      expect(statusLine()).not.toHaveTextContent("Couldn't save");
    });
  });

  test("toggling Carry on Groceries posts enableCarryOver true", async () => {
    setup();
    await screen.findByRole("table");
    await userEvent.click(rowOf(3).getByRole("switch"));
    await waitFor(() => expect(caps).toHaveLength(1));
    expect(caps[0]).toEqual({ categoryId: 3, year: 2026, month: 11, limit: 600, enableCarryOver: true, ownerId: null });
    await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
    expect(rowOf(3).getByRole("switch")).toHaveAttribute("aria-checked", "true");
  });

  test("save 400 'Budget can't be negative.' toasts verbatim and shows 'Couldn't save — change it again to retry'", async () => {
    server.use(
      http.post("/api/budget/cap", () =>
        HttpResponse.json({ title: "Bad Request", detail: "Budget can't be negative." }, { status: 400 }),
      ),
    );
    setup();
    await screen.findByRole("table");
    await userEvent.clear(input("Groceries"));
    await userEvent.type(input("Groceries"), "700");
    await userEvent.tab();
    expect(await screen.findByText("Budget can't be negative.")).toBeInTheDocument();
    expect(statusLine()).toHaveTextContent("Couldn't save — change it again to retry");
    expect(input("Groceries").value).toBe("700");
  });

  test("pin Transport clears the default: posts amount 0, toast 'Cleared the default'", async () => {
    setup();
    await screen.findByRole("table");
    await userEvent.click(rowOf(4).getByRole("button", { name: /is this category's default/ }));
    expect(await screen.findByText("Cleared the default")).toBeInTheDocument();
    expect(defaults).toEqual([{ categoryId: 4, amount: 0, enableCarryOver: false, ownerId: null }]);
  });

  test("pin Groceries pins $600.00 and a second click while pending does nothing", async () => {
    let release!: () => void;
    const held = new Promise<void>((r) => (release = r));
    server.use(
      http.post("/api/budget/default", async ({ request }) => {
        defaults.push((await request.json()) as Body);
        await held;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    setup();
    await screen.findByRole("table");
    const pin = rowOf(3).getByRole("button", { name: /Pin \$600\.00/ });
    await userEvent.click(pin);
    await waitFor(() => expect(pin).toBeDisabled());
    await userEvent.click(pin);
    release();
    expect(await screen.findByText("Pinned $600.00 as the default")).toBeInTheDocument();
    expect(defaults).toEqual([{ categoryId: 3, amount: 600, enableCarryOver: false, ownerId: null }]);
  });

  test("Copy October posts { year: 2026, month: 11, ownerId: null }, toasts 'Copied 2 budgets from October' and is disabled while pending", async () => {
    let release!: () => void;
    const held = new Promise<void>((r) => (release = r));
    server.use(
      http.post("/api/budget/copy-previous", async ({ request }) => {
        copies.push((await request.json()) as Body);
        await held;
        return HttpResponse.json({ copied: 2 });
      }),
    );
    setup();
    await screen.findByRole("table");
    const copy = screen.getByRole("button", { name: "Copy October" });
    expect(copy).toHaveAttribute("title", "Fill categories without a budget this month from October");
    await userEvent.click(copy);
    await waitFor(() => expect(copy).toBeDisabled());
    await userEvent.click(copy);
    release();
    expect(await screen.findByText("Copied 2 budgets from October")).toBeInTheDocument();
    expect(copies).toEqual([{ year: 2026, month: 11, ownerId: null }]);
    await waitFor(() => expect(copy).toBeEnabled());
  });

  test("copied 0 -> 'Nothing new to copy from October — those categories already have budgets this month'", async () => {
    server.use(http.post("/api/budget/copy-previous", () => HttpResponse.json({ copied: 0 })));
    setup();
    await screen.findByRole("table");
    await userEvent.click(screen.getByRole("button", { name: "Copy October" }));
    expect(
      await screen.findByText("Nothing new to copy from October — those categories already have budgets this month"),
    ).toBeInTheDocument();
  });

  test("lock banner shows only at ?m=2026-12; Lock it in posts { lock: true } and toasts 'Locked in December'", async () => {
    const first = setup();
    await screen.findByRole("table");
    await waitFor(() => expect(lockGets).toBe(1));
    expect(screen.queryByRole("region", { name: "Next month plan" })).not.toBeInTheDocument();
    first.unmount();

    setup({ route: "/money/budgets?m=2026-12" });
    const banner = await screen.findByRole("region", { name: "Next month plan" });
    await userEvent.click(within(banner).getByRole("button", { name: "Lock it in" }));
    expect(await screen.findByText("Locked in December")).toBeInTheDocument();
    expect(locks).toEqual([{ lock: true }]);
    expect(within(banner).getByRole("button", { name: "Unlock" })).toBeInTheDocument();
  });

  test("viewer (owner OTHER_OWNER, canEdit false): notice names Sam, inputs disabled, no Copy, no pin, no /budget/lock request", async () => {
    report = () => budgetReportFixture({ canEdit: false });
    setup({ owner: OTHER_OWNER });
    await screen.findByRole("table");
    expect(reportRequests[0].get("ownerId")).toBe("u2");
    const notice = screen.getByText(/as a viewer — budgets are read-only\./);
    expect(notice).toHaveTextContent("You're viewing Sam as a viewer — budgets are read-only.");
    expect(within(notice).getByText("Sam").tagName).toBe("STRONG");
    expect(input("Groceries")).toBeDisabled();
    expect(rowOf(3).getByRole("switch")).toBeDisabled();
    expect(screen.queryByRole("button", { name: /^Copy/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Pin|default/ })).not.toBeInTheDocument();
    expect(screen.queryByText(/Changes save automatically/)).not.toBeInTheDocument();
    expect(document.querySelector("p[role=\"status\"]")).not.toBeInTheDocument();
    await new Promise((r) => setTimeout(r, 50));
    expect(lockGets).toBe(0);
  });

  test("editor (JOINT_OWNER): request has ownerId=u3 and a save posts ownerId 'u3'", async () => {
    setup({ owner: JOINT_OWNER });
    await screen.findByRole("table");
    expect(reportRequests[0].get("ownerId")).toBe("u3");
    await userEvent.clear(input("Groceries"));
    await userEvent.type(input("Groceries"), "700");
    await userEvent.tab();
    await waitFor(() => expect(caps).toHaveLength(1));
    expect(caps[0].ownerId).toBe("u3");
    await new Promise((r) => setTimeout(r, 50));
    expect(lockGets).toBe(0);
  });

  test("search 'gro' shows only Groceries but the footer still totals $847.00; 'zzz' shows 'No categories match \"zzz\".'", async () => {
    const first = setup({ search: "gro" });
    await screen.findByRole("table");
    expect(screen.getByLabelText("Groceries budget")).toBeInTheDocument();
    expect(screen.queryByLabelText("Dining budget")).not.toBeInTheDocument();
    expect(within(screen.getByTestId("cap-total")).getByText("$847.00")).toBeInTheDocument();
    first.unmount();

    setup({ search: "zzz" });
    expect(await screen.findByText('No categories match "zzz".')).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Month summary" })).toBeInTheDocument();
  });

  test("no rows: empty copy and New category calls onNewCategory", async () => {
    report = () => budgetReportFixture({ rows: [] });
    const { onNewCategory } = setup();
    expect(
      await screen.findByText("No expense categories yet — add your first category to start budgeting."),
    ).toBeInTheDocument();
    expect(screen.queryByRole("region", { name: "Month summary" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Copy/ })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "New category" }));
    expect(onNewCategory).toHaveBeenCalledTimes(1);
  });

  test("500 shows 'Couldn't load budgets.' and Retry refetches", async () => {
    let calls = 0;
    server.use(
      http.get("/api/budget/report", () => {
        calls++;
        return calls === 1
          ? HttpResponse.json({ title: "boom" }, { status: 500 })
          : HttpResponse.json(budgetReportFixture());
      }),
    );
    const spy = vi.spyOn(console, "error").mockImplementation(() => {});
    try {
      setup();
      expect(await screen.findByText("Couldn't load budgets.")).toBeInTheDocument();
      await userEvent.click(screen.getByRole("button", { name: "Retry" }));
      expect(await screen.findByRole("table")).toBeInTheDocument();
      expect(calls).toBe(2);
    } finally {
      spy.mockRestore();
    }
  });

  test("401 keeps the skeleton (no error card)", async () => {
    const assign = vi.fn();
    vi.stubGlobal("location", { ...window.location, assign });
    server.use(http.get("/api/budget/report", () => new HttpResponse(null, { status: 401 })));
    try {
      const { container } = setup();
      await waitFor(() => expect(assign).toHaveBeenCalled());
      expect(screen.queryByText("Couldn't load budgets.")).not.toBeInTheDocument();
      expect(container.querySelector('[aria-busy="true"]')).not.toBeNull();
    } finally {
      vi.unstubAllGlobals();
    }
  });
});
