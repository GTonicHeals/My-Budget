import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { BudgetOwner, BudgetReport, CarryHistory } from "../../api/types";
import { budgetReportFixture, carryHistoryFixture, JOINT_OWNER, lockFixture, OTHER_OWNER } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { useMonth } from "../../shell/MonthContext";
import { PlanTab } from "./PlanTab";

type Body = Record<string, unknown>;

let reportRequests: URLSearchParams[];
let lockGets: number;
let caps: Body[];
let plans: Body[];
let history: () => CarryHistory;
let defaults: Body[];
let copies: Body[];
let locks: Body[];
let weekly: { path: string; body: Body }[];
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

/** A plan row's button; `hidden` finds it behind an open sheet. */
const rowBtn = (name: string) => screen.getByRole("button", { name: new RegExp(`^${name}`), hidden: true });
/** A row's item: its button plus the progress area under it. */
const rowOf = (name: string) => within(rowBtn(name).parentElement!);
/** The plan's own status line (Radix toasts also use role="status"). */
const statusLine = () => {
  const el = document.querySelector<HTMLElement>('p[role="status"]');
  if (!el) throw new Error("no status line");
  return el;
};
const input = (name: string) => screen.getByLabelText(`${name} budget`) as HTMLInputElement;
const loaded = () => screen.findByRole("heading", { name: "Monthly budget" });
const sheet = () => within(screen.getByRole("dialog"));
async function open(name: string) {
  await userEvent.click(rowBtn(name));
  await screen.findByRole("dialog", { name });
}
async function close() {
  await userEvent.keyboard("{Escape}");
  await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
}
/** Opens the row's sheet and types a new budget (without leaving the field). */
async function retype(name: string, value: string) {
  if (!screen.queryByRole("dialog", { name })) {
    if (screen.queryByRole("dialog")) await close();
    await open(name);
  }
  await userEvent.clear(input(name));
  await userEvent.type(input(name), value);
}

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
  reportRequests = [];
  lockGets = 0;
  caps = [];
  plans = [];
  history = () => carryHistoryFixture();
  defaults = [];
  copies = [];
  locks = [];
  weekly = [];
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
    http.get("/api/budget/carry-history", () => HttpResponse.json(history())),
    http.post("/api/budget/carry-plan", async ({ request }) => {
      plans.push((await request.json()) as Body);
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
    http.post("/api/categories/:id/weekly", async ({ request }) => {
      const body = (await request.json()) as Body;
      weekly.push({ path: new URL(request.url).pathname, body });
      // Keep the mock server consistent so the refetch after saving reflects the change.
      const id = Number(new URL(request.url).pathname.split("/")[3]);
      const before = report;
      report = () => {
        const r = before();
        return { ...r, rows: r.rows.map((x) => (x.categoryId === id ? { ...x, showWeekly: body.showWeekly === true } : x)) };
      };
      return new HttpResponse(null, { status: 204 });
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
  test("loads ?year=2026&month=11 without ownerId and shows the summary, rows and status line; no explanatory copy", async () => {
    setup();
    await loaded();
    const q = reportRequests[0];
    expect(q.get("year")).toBe("2026");
    expect(q.get("month")).toBe("11");
    expect(q.has("ownerId")).toBe(false);
    expect(screen.getByRole("region", { name: "Month summary" })).toBeInTheDocument();
    expect(rowBtn("Groceries")).toBeInTheDocument();
    expect(document.querySelector("input")).toBeNull();
    expect(document.querySelector('[aria-label="Legend"]')).toBeNull();
    expect(document.body.textContent).not.toMatch(/Changes save automatically|Pin = |Carry = /);
    expect(statusLine()).toBeInTheDocument();
  });

  test("tapping a row opens its sheet; typing 700 for Groceries and blurring posts { categoryId: 3, year: 2026, month: 11, limit: 700, enableCarryOver: false, ownerId: null }; status 'All changes saved'", async () => {
    setup();
    await loaded();
    await retype("Groceries", "700");
    await userEvent.tab();
    await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
    expect(caps).toEqual([{ categoryId: 3, year: 2026, month: 11, limit: 700, enableCarryOver: false, ownerId: null }]);
    expect(input("Groceries").value).toBe("700");
    expect(rowOf("Groceries").getByText("$412 of $700")).toBeInTheDocument();
  });

  test("tabbing through Transport (from default) without typing, then closing, posts nothing", async () => {
    setup();
    await loaded();
    await open("Transport");
    await userEvent.click(input("Transport"));
    await userEvent.tab();
    await userEvent.click(input("Transport"));
    await userEvent.keyboard("{Enter}");
    await close();
    await new Promise((r) => setTimeout(r, 50));
    expect(caps).toEqual([]);
    expect(statusLine()).toHaveTextContent("");
  });

  test("closing the sheet with an edited field saves it", async () => {
    setup();
    await loaded();
    await retype("Groceries", "650");
    await close();
    await waitFor(() => expect(caps).toHaveLength(1));
    expect(caps[0]).toMatchObject({ categoryId: 3, limit: 650 });
  });

  test("'-5' reverts the Dining input to 250 and posts nothing", async () => {
    setup();
    await loaded();
    await retype("Dining", "-5");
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
    await loaded();
    await retype("Groceries", "700");
    await retype("Dining", "3"); // closing Groceries' sheet -> save starts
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
    expect(rowOf("Groceries").getByText("$412 of $700")).toBeInTheDocument();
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
      await loaded();
      await retype("Groceries", "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await retype("Groceries", "800");
      await userEvent.tab();
      release();
      await waitFor(() => expect(caps).toHaveLength(2));
      expect(caps[1]).toEqual({ categoryId: 3, year: 2026, month: 11, limit: 800, enableCarryOver: false, ownerId: null });
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
      expect(input("Groceries").value).toBe("800");
    });

    test("Carry toggled mid-save waits for the save, then Turn on posts the new limit", async () => {
      const release = holdFirstCap();
      setup();
      await loaded();
      await retype("Groceries", "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await userEvent.click(sheet().getByRole("switch", { name: "Roll over leftover" }));
      await userEvent.click(await screen.findByRole("button", { name: "Turn on" }));
      expect(await screen.findByText("Saving your budget, try again in a moment.")).toBeInTheDocument();
      expect(plans).toEqual([]);
      release();
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
      await userEvent.click(screen.getByRole("button", { name: "Turn on" }));
      await waitFor(() => expect(plans).toHaveLength(1));
      expect(plans[0]).toMatchObject({ categoryId: 3, year: 2026, month: 11, limit: 700, mode: "Fresh", keepStart: false, ownerId: null });
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
    });

    test("switching month mid-save, then editing the same row, posts the new month", async () => {
      const release = holdFirstCap();
      setup();
      await loaded();
      await retype("Groceries", "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await close();
      await userEvent.click(screen.getByRole("button", { name: "test-next-month" }));
      await waitFor(() => expect(reportRequests.some((q) => q.get("month") === "12")).toBe(true));
      await screen.findByRole("button", { name: /^Groceries/ });
      await open("Groceries");
      await waitFor(() => expect(input("Groceries").value).toBe("600"));
      await retype("Groceries", "900");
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
      await loaded();
      await retype("Groceries", "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await retype("Groceries", "800");
      await userEvent.tab(); // requeued in November
      await close();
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
      await loaded();
      await retype("Groceries", "700");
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
      await loaded();
      await retype("Groceries", "700");
      await userEvent.tab();
      await retype("Dining", "300");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(2));
      releases[3]();
      await new Promise((r) => setTimeout(r, 50));
      expect(statusLine()).toHaveTextContent("Saving");
      expect(statusLine()).not.toHaveTextContent("All changes saved");
      releases[caps[1].categoryId as number]();
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
    });

    test("the sheet shows the same status while it is open", async () => {
      setup();
      await loaded();
      await retype("Groceries", "700");
      await userEvent.tab();
      await waitFor(() => expect(sheet().getByText("All changes saved")).toBeInTheDocument());
    });

    test("status resets to idle when the month changes", async () => {
      setup();
      await loaded();
      await retype("Groceries", "700");
      await userEvent.tab();
      await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
      await close();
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
      await loaded();
      await retype("Groceries", "700");
      await userEvent.tab();
      await waitFor(() => expect(caps).toHaveLength(1));
      await close();
      await userEvent.click(screen.getByRole("button", { name: "test-next-month" }));
      await waitFor(() => expect(reportRequests.some((q) => q.get("month") === "12")).toBe(true));
      releases[3]();
      await new Promise((r) => setTimeout(r, 50));
      expect(statusLine()).not.toHaveTextContent("Couldn't save");
    });
  });

  const rolloverDialog = () => screen.findByRole("dialog", { name: "Roll over leftover · Groceries" });

  test("switching roll-over on opens the history sheet; Cancel leaves it off and posts nothing", async () => {
    setup();
    await loaded();
    await open("Groceries");
    await userEvent.click(sheet().getByRole("switch", { name: "Roll over leftover" }));
    const dlg = within(await rolloverDialog());
    await userEvent.click(await dlg.findByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("dialog", { name: /Roll over leftover/ })).not.toBeInTheDocument());
    expect(sheet().getByRole("switch", { name: "Roll over leftover" })).toHaveAttribute("aria-checked", "false");
    expect(caps).toEqual([]);
    expect(plans).toEqual([]);
  });

  test("Turn on posts carry-plan with the limit and Fresh, closes, and the switch shows on", async () => {
    setup();
    await loaded();
    await open("Groceries");
    await userEvent.click(sheet().getByRole("switch", { name: "Roll over leftover" }));
    await userEvent.click(await screen.findByRole("button", { name: "Turn on" }));
    await waitFor(() => expect(plans).toHaveLength(1));
    expect(plans[0]).toMatchObject({ categoryId: 3, year: 2026, month: 11, limit: 600, mode: "Fresh", keepStart: false, ownerId: null });
    expect(caps).toEqual([]);
    await waitFor(() => expect(screen.queryByRole("dialog", { name: /Roll over leftover ·/ })).not.toBeInTheDocument());
    expect(sheet().getByRole("switch", { name: "Roll over leftover" })).toHaveAttribute("aria-checked", "true");
    await waitFor(() => expect(statusLine()).toHaveTextContent("All changes saved"));
  });

  test("Turn on twice posts once", async () => {
    server.use(
      http.post("/api/budget/carry-plan", async ({ request }) => {
        plans.push((await request.json()) as Body);
        await new Promise((r) => setTimeout(r, 50));
        return new HttpResponse(null, { status: 204 });
      }),
    );
    setup();
    await loaded();
    await open("Groceries");
    await userEvent.click(sheet().getByRole("switch", { name: "Roll over leftover" }));
    const turnOn = await screen.findByRole("button", { name: "Turn on" });
    await userEvent.click(turnOn);
    await userEvent.click(turnOn);
    await waitFor(() => expect(screen.queryByRole("dialog", { name: /Roll over leftover ·/ })).not.toBeInTheDocument());
    expect(plans).toHaveLength(1);
  });

  test("Change on a legacy row (roll-over on, no kept start) says Save", async () => {
    setup();
    await loaded();
    await open("Dining");
    await userEvent.click(sheet().getByRole("button", { name: /rolled over · Change/ }));
    expect(await screen.findByRole("button", { name: "Save" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Turn on" })).toBeNull();
  });

  test("Turn on while the row's cap save is in flight doesn't post and keeps the sheet open", async () => {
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
    await loaded();
    await retype("Groceries", "700");
    await userEvent.tab();
    await waitFor(() => expect(caps).toHaveLength(1));
    await userEvent.click(sheet().getByRole("switch", { name: "Roll over leftover" }));
    await userEvent.click(await screen.findByRole("button", { name: "Turn on" }));
    expect(await screen.findByText("Saving your budget, try again in a moment.")).toBeInTheDocument();
    expect(plans).toEqual([]);
    expect(screen.getByRole("dialog", { name: "Roll over leftover · Groceries" })).toBeInTheDocument();
    release();
  });

  test("Change opens the sheet in keepStart mode", async () => {
    history = () => {
      const h = carryHistoryFixture();
      return { ...h, prefill: { ...h.prefill, keepStart: true } };
    };
    setup();
    await loaded();
    await open("Dining");
    await userEvent.click(sheet().getByRole("button", { name: /rolled over · Change/ }));
    expect(await screen.findByRole("button", { name: "Save" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Turn on" })).toBeNull();
  });

  test("a 400 from carry-plan toasts its detail and keeps the sheet open", async () => {
    server.use(
      http.post("/api/budget/carry-plan", () =>
        HttpResponse.json({ detail: "Pick at least one month." }, { status: 400 }),
      ),
    );
    setup();
    await loaded();
    await open("Groceries");
    await userEvent.click(sheet().getByRole("switch", { name: "Roll over leftover" }));
    await userEvent.click(await screen.findByRole("button", { name: "Turn on" }));
    expect(await screen.findByText("Pick at least one month.")).toBeInTheDocument();
    expect(screen.getByRole("dialog", { name: "Roll over leftover · Groceries" })).toBeInTheDocument();
  });

  test("save 400 'Budget can't be negative.' toasts verbatim and shows 'Couldn't save'", async () => {
    server.use(
      http.post("/api/budget/cap", () =>
        HttpResponse.json({ title: "Bad Request", detail: "Budget can't be negative." }, { status: 400 }),
      ),
    );
    setup();
    await loaded();
    await retype("Groceries", "700");
    await userEvent.tab();
    expect(await screen.findByText("Budget can't be negative.")).toBeInTheDocument();
    expect(statusLine()).toHaveTextContent("Couldn't save. Edit to retry.");
    expect(input("Groceries").value).toBe("700");
  });

  test("pin Transport clears the default: posts amount 0, toast 'Cleared the default'", async () => {
    setup();
    await loaded();
    await open("Transport");
    const pin = sheet().getByRole("switch", { name: "Repeat every month" });
    expect(pin).toHaveAttribute("aria-checked", "true");
    await userEvent.click(pin);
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
    await loaded();
    await open("Groceries");
    const pin = sheet().getByRole("switch", { name: "Repeat every month" });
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
    await loaded();
    const copy = screen.getByRole("button", { name: "Copy October" });
    expect(copy).not.toHaveAttribute("title");
    await userEvent.click(copy);
    await waitFor(() => expect(copy).toBeDisabled());
    await userEvent.click(copy);
    release();
    expect(await screen.findByText("Copied 2 budgets from October")).toBeInTheDocument();
    expect(copies).toEqual([{ year: 2026, month: 11, ownerId: null }]);
    await waitFor(() => expect(copy).toBeEnabled());
  });

  test("copied 0 -> 'Nothing new to copy from October'", async () => {
    server.use(http.post("/api/budget/copy-previous", () => HttpResponse.json({ copied: 0 })));
    setup();
    await loaded();
    await userEvent.click(screen.getByRole("button", { name: "Copy October" }));
    expect(await screen.findByText("Nothing new to copy from October")).toBeInTheDocument();
  });

  test("lock banner shows only at ?m=2026-12; Lock it in posts { lock: true } and toasts 'Locked in December'", async () => {
    const first = setup();
    await loaded();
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

  test("Show weekly in the sheet posts { showWeekly } to /api/categories/:id/weekly and flips at once", async () => {
    setup();
    await loaded();
    await open("Clothing");
    const sw = sheet().getByRole("switch", { name: "Show weekly" });
    expect(sw).toHaveAttribute("aria-checked", "false");
    await userEvent.click(sw);
    await waitFor(() => expect(sheet().getByRole("switch", { name: "Show weekly" })).toHaveAttribute("aria-checked", "true"));
    await waitFor(() => expect(weekly).toEqual([{ path: "/api/categories/6/weekly", body: { showWeekly: true } }]));
    expect(caps).toEqual([]);
  });

  test("Show weekly rolls back and toasts when the save fails", async () => {
    server.use(
      http.post("/api/categories/:id/weekly", () => new HttpResponse(null, { status: 404 })),
    );
    setup();
    await loaded();
    await open("Groceries");
    await userEvent.click(sheet().getByRole("switch", { name: "Show weekly" }));
    expect(await screen.findByText("Something went wrong. Please try again.")).toBeInTheDocument();
    expect(sheet().getByRole("switch", { name: "Show weekly" })).toHaveAttribute("aria-checked", "true");
  });

  test("Show weekly is disabled for another owner's editable budget (JOINT_OWNER)", async () => {
    setup({ owner: JOINT_OWNER });
    await loaded();
    await open("Groceries");
    expect(sheet().getByRole("switch", { name: "Show weekly" })).toBeDisabled();
  });

  test("viewer (owner OTHER_OWNER, canEdit false): notice names Sam, sheet controls disabled, no Copy, zero mutations", async () => {
    const mutations: string[] = [];
    server.use(
      http.all("/api/*", ({ request }) => {
        if (request.method !== "GET") mutations.push(`${request.method} ${new URL(request.url).pathname}`);
      }),
    );
    report = () => budgetReportFixture({ canEdit: false });
    setup({ owner: OTHER_OWNER });
    await loaded();
    expect(reportRequests[0].get("ownerId")).toBe("u2");
    const notice = screen.getByText(/read-only$/);
    expect(notice).toHaveTextContent("Viewing Sam · read-only");
    expect(within(notice).getByText("Sam").tagName).toBe("STRONG");
    expect(screen.queryByRole("button", { name: /^Copy/ })).not.toBeInTheDocument();
    expect(document.querySelector('p[role="status"]')).not.toBeInTheDocument();

    for (const name of ["Groceries", "Transport", "Dining"]) {
      await open(name);
      expect(input(name)).toBeDisabled();
      const switches = sheet().getAllByRole("switch");
      expect(switches).toHaveLength(3);
      for (const sw of switches) {
        expect(sw).toBeDisabled();
        await userEvent.click(sw);
      }
      await userEvent.type(input(name), "9{Enter}");
      await close();
    }
    await new Promise((r) => setTimeout(r, 50));
    expect(mutations).toEqual([]);
    expect(caps).toEqual([]);
    expect(defaults).toEqual([]);
    expect(lockGets).toBe(0);
  });

  test("editor (JOINT_OWNER): request has ownerId=u3 and a save posts ownerId 'u3'", async () => {
    setup({ owner: JOINT_OWNER });
    await loaded();
    expect(reportRequests[0].get("ownerId")).toBe("u3");
    await retype("Groceries", "700");
    await userEvent.tab();
    await waitFor(() => expect(caps).toHaveLength(1));
    expect(caps[0].ownerId).toBe("u3");
    await new Promise((r) => setTimeout(r, 50));
    expect(lockGets).toBe(0);
  });

  test("search 'gro' shows only Groceries but the total still reads $847 of $900; 'zzz' shows 'No categories match \"zzz\".'", async () => {
    const first = setup({ search: "gro" });
    await loaded();
    expect(rowBtn("Groceries")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Dining/ })).not.toBeInTheDocument();
    expect(within(screen.getByTestId("cap-total")).getByText("$847 of $900")).toBeInTheDocument();
    first.unmount();

    setup({ search: "zzz" });
    expect(await screen.findByText('No categories match "zzz".')).toBeInTheDocument();
    expect(screen.getByRole("region", { name: "Month summary" })).toBeInTheDocument();
  });

  test("no rows: empty state and New category calls onNewCategory", async () => {
    report = () => budgetReportFixture({ rows: [] });
    const { onNewCategory } = setup();
    expect(await screen.findByText("No categories yet")).toBeInTheDocument();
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
      expect(await loaded()).toBeInTheDocument();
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
