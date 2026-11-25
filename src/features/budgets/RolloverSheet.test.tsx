import { screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { http, HttpResponse } from "msw";
import { beforeEach, describe, expect, it, vi } from "vitest";
import type { CarryHistory, CarryHistoryMonth } from "../../api/types";
import { carryHistoryFixture, settingsFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { RolloverSheet } from "./RolloverSheet";

const fact = (year: number, month: number, budgetMinor: number | null, spentMinor: number): CarryHistoryMonth => ({
  year,
  month,
  budgetMinor,
  spentMinor,
  leftoverMinor: (budgetMinor ?? 0) - spentMinor,
  hasBudget: budgetMinor !== null,
  carryOn: true,
});

function setup({ history = carryHistoryFixture(), pages, carryOn }: { history?: CarryHistory; pages?: Record<string, CarryHistory>; carryOn?: boolean } = {}) {
  const requests: URLSearchParams[] = [];
  server.use(
    http.get("/api/budget/carry-history", ({ request }) => {
      const params = new URL(request.url).searchParams;
      requests.push(params);
      const before = params.get("before");
      return HttpResponse.json(before && pages ? pages[before] : history);
    }),
  );
  const onCancel = vi.fn();
  const onConfirm = vi.fn();
  renderWithProviders(
    <RolloverSheet
      open
      categoryId={3}
      categoryName="Groceries"
      year={2026}
      month={11}
      ownerId={null}
      busy={false}
      carryOn={carryOn}
      onCancel={onCancel}
      onConfirm={onConfirm}
    />,
  );
  return { requests, onCancel, onConfirm };
}

const sheet = () => within(screen.getByRole("dialog", { name: "Roll over leftover · Groceries" }));
const loaded = () => screen.findByRole("button", { name: "Start fresh" });
const box = (name: string) => sheet().getByRole("checkbox", { name });
const prompt = () => screen.findByRole("alertdialog");

async function pickMode() {
  await userEvent.click(await loaded());
  await userEvent.click(sheet().getByRole("button", { name: "Pick months" }));
}

describe("RolloverSheet", () => {
  // The theme provider reads settings.
  beforeEach(() => server.use(http.get("/api/settings", () => HttpResponse.json(settingsFixture()))));

  it("defaults to Start fresh with Brings in $0", async () => {
    setup();
    expect(await loaded()).toHaveAttribute("aria-pressed", "true");
    expect(sheet().getByText("How much history should count?")).toBeInTheDocument();
    expect(sheet().getByText("Only this month onward. Leftover starts at $0.")).toBeInTheDocument();
    expect(sheet().getByText("Brings in: $0")).toBeInTheDocument();
    expect(sheet().getByRole("button", { name: "Turn on" })).toBeEnabled();
  });

  it("pick months shows each month's leftover and updates Brings in", async () => {
    setup();
    await pickMode();
    expect(within(box("Oct 2026").closest("li")!).getByText("+$80")).toBeInTheDocument();
    expect(within(box("Sep 2026").closest("li")!).getByText("+$400")).toBeInTheDocument();
    expect(within(box("Aug 2026").closest("li")!).getByText("−$35")).toBeInTheDocument();
    const jul = within(box("Jul 2026").closest("li")!);
    expect(jul.getByText("−$210")).toBeInTheDocument();
    expect(jul.getByText("No budget")).toBeInTheDocument();
    await userEvent.click(box("Oct 2026"));
    expect(box("Oct 2026")).toHaveAttribute("aria-checked", "true");
    expect(sheet().getByText("Brings in: +$80")).toBeInTheDocument();
    await userEvent.click(box("Aug 2026"));
    expect(sheet().getByText("Brings in: +$45")).toBeInTheDocument();
  });

  it("ticking a no-budget month asks; Go negative counts −$210", async () => {
    setup();
    await pickMode();
    await userEvent.click(box("Jul 2026"));
    const dlg = within(await prompt());
    expect(dlg.getByText("Jul 2026 had no budget. You spent $210.")).toBeInTheDocument();
    await userEvent.click(dlg.getByRole("button", { name: "Go negative" }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    expect(box("Jul 2026")).toHaveAttribute("aria-checked", "true");
    expect(within(box("Jul 2026").closest("li")!).getByText("−$210 · counted")).toBeInTheDocument();
    expect(sheet().getByText("Brings in: −$210")).toBeInTheDocument();
  });

  it("Ignore keeps it ticked at $0 · ignored", async () => {
    setup();
    await pickMode();
    await userEvent.click(box("Jul 2026"));
    await userEvent.click(within(await prompt()).getByRole("button", { name: "Ignore" }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    expect(box("Jul 2026")).toHaveAttribute("aria-checked", "true");
    expect(within(box("Jul 2026").closest("li")!).getByText("$0 · ignored")).toBeInTheDocument();
    expect(sheet().getByText("Brings in: $0")).toBeInTheDocument();
  });

  it("All ignore applies to later no-budget picks without asking", async () => {
    const base = carryHistoryFixture();
    setup({ history: { ...base, months: [...base.months, fact(2026, 6, null, 5000)] } });
    await pickMode();
    await userEvent.click(box("Jul 2026"));
    await userEvent.click(within(await prompt()).getByRole("button", { name: "All ignore" }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    await userEvent.click(box("Jun 2026"));
    expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument();
    expect(box("Jun 2026")).toHaveAttribute("aria-checked", "true");
    expect(within(box("Jun 2026").closest("li")!).getByText("$0 · ignored")).toBeInTheDocument();
    expect(within(box("Jul 2026").closest("li")!).getByText("$0 · ignored")).toBeInTheDocument();
  });

  it("All negative counts every selected no-budget month", async () => {
    const base = carryHistoryFixture();
    setup({ history: { ...base, months: [...base.months, fact(2026, 6, null, 5000)] } });
    await pickMode();
    await userEvent.click(box("Jul 2026"));
    await userEvent.click(within(await prompt()).getByRole("button", { name: "Ignore" }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    await userEvent.click(box("Jun 2026"));
    await userEvent.click(within(await prompt()).getByRole("button", { name: "All negative" }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    expect(within(box("Jul 2026").closest("li")!).getByText("−$210 · counted")).toBeInTheDocument();
    expect(within(box("Jun 2026").closest("li")!).getByText("−$50 · counted")).toBeInTheDocument();
    expect(sheet().getByText("Brings in: −$260")).toBeInTheDocument();
  });

  it("a no-budget month with no spend is ticked as Ignore without asking", async () => {
    const base = carryHistoryFixture();
    setup({ history: { ...base, months: [...base.months, fact(2026, 6, null, 0)] } });
    await pickMode();
    await userEvent.click(box("Jun 2026"));
    expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument();
    expect(box("Jun 2026")).toHaveAttribute("aria-checked", "true");
  });

  it("dismissing the prompt unticks the month", async () => {
    setup();
    await pickMode();
    await userEvent.click(box("Jul 2026"));
    await prompt();
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    expect(screen.getByRole("dialog", { name: "Roll over leftover · Groceries" })).toBeInTheDocument();
    expect(box("Jul 2026")).toHaveAttribute("aria-checked", "false");
    expect(sheet().getByText("Brings in: $0")).toBeInTheDocument();
  });

  it("range selects the months between and prompts for no-budget ones", async () => {
    const { onConfirm } = setup();
    await userEvent.click(await loaded());
    await userEvent.click(sheet().getByRole("button", { name: "Month range" }));
    expect(sheet().getByText("Brings in: +$80")).toBeInTheDocument();
    await userEvent.selectOptions(sheet().getByLabelText("From"), "Aug 2026");
    expect(sheet().getByText("Brings in: +$445")).toBeInTheDocument();
    await userEvent.selectOptions(sheet().getByLabelText("From"), "Jul 2026");
    const dlg = within(await prompt());
    expect(dlg.getByText("Jul 2026 had no budget. You spent $210.")).toBeInTheDocument();
    await userEvent.click(dlg.getByRole("button", { name: "Go negative" }));
    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    expect(sheet().getByText("Brings in: +$235")).toBeInTheDocument();
    await userEvent.click(sheet().getByRole("button", { name: "Turn on" }));
    expect(onConfirm).toHaveBeenCalledWith({
      mode: "Range",
      keepStart: false,
      rangeFrom: { year: 2026, month: 7 },
      rangeTo: { year: 2026, month: 10 },
      months: [
        { year: 2026, month: 7, treatment: "Count" },
        { year: 2026, month: 8, treatment: "Count" },
        { year: 2026, month: 9, treatment: "Count" },
        { year: 2026, month: 10, treatment: "Count" },
      ],
    });
  });

  it("dismissing a range prompt ignores the month", async () => {
    setup();
    await userEvent.click(await loaded());
    await userEvent.click(sheet().getByRole("button", { name: "Month range" }));
    await userEvent.selectOptions(sheet().getByLabelText("From"), "Jul 2026");
    await prompt();
    await userEvent.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument());
    expect(sheet().getByText("$0 · ignored")).toBeInTheDocument();
    expect(sheet().getByText("Brings in: +$445")).toBeInTheDocument();
  });

  it("Show older requests before=oldest loaded", async () => {
    const older: CarryHistory = { ...carryHistoryFixture(), months: [fact(2026, 6, 30000, 10000), fact(2026, 5, 30000, 30000)], hasOlder: false };
    const { requests } = setup({ history: { ...carryHistoryFixture(), hasOlder: true }, pages: { "2026-07": older } });
    await pickMode();
    await userEvent.click(sheet().getByRole("button", { name: "Show older" }));
    expect(await sheet().findByRole("checkbox", { name: "Jun 2026" })).toBeInTheDocument();
    expect(requests.map((r) => r.get("before"))).toEqual([null, "2026-07"]);
    expect(box("May 2026")).toBeInTheDocument();
    expect(box("Oct 2026")).toBeInTheDocument();
    expect(sheet().queryByRole("button", { name: "Show older" })).not.toBeInTheDocument();
  });

  it("keepStart lists auto months read-only and says Save", async () => {
    const base = carryHistoryFixture();
    const [oct, sep, aug, jul] = base.months;
    setup({
      history: {
        months: [aug, jul],
        hasOlder: false,
        prefill: { ...base.prefill, start: { year: 2026, month: 9 }, keepStart: true, autoMonths: [oct, sep] },
      },
    });
    await loaded();
    expect(sheet().getAllByText("Counting automatically")).toHaveLength(2);
    expect(sheet().getByText("Brings in: +$480")).toBeInTheDocument();
    expect(sheet().getByRole("button", { name: "Save" })).toBeInTheDocument();
    expect(sheet().queryByRole("button", { name: "Turn on" })).not.toBeInTheDocument();
    await userEvent.click(sheet().getByRole("button", { name: "Pick months" }));
    expect(sheet().queryByRole("checkbox", { name: "Oct 2026" })).not.toBeInTheDocument();
    expect(box("Aug 2026")).toBeInTheDocument();
  });

  it("says Save when roll-over is already on, even without a kept start (legacy Change)", async () => {
    setup({ carryOn: true });
    await loaded();
    expect(sheet().getByRole("button", { name: "Save" })).toBeInTheDocument();
    expect(sheet().queryByRole("button", { name: "Turn on" })).not.toBeInTheDocument();
  });

  it("Cancel calls onCancel and sends nothing", async () => {
    const { onCancel, onConfirm } = setup();
    await pickMode();
    await userEvent.click(box("Oct 2026"));
    await userEvent.click(sheet().getByRole("button", { name: "Cancel" }));
    expect(onCancel).toHaveBeenCalledTimes(1);
    expect(onConfirm).not.toHaveBeenCalled();
  });

  it("saving re-sends unloaded picks", async () => {
    const base = carryHistoryFixture();
    const jun25 = fact(2025, 6, 20000, 19000);
    const { onConfirm } = setup({
      history: {
        ...base,
        prefill: {
          ...base.prefill,
          mode: "Pick",
          picks: [
            { year: 2025, month: 6, treatment: "Count" },
            { year: 2026, month: 10, treatment: "Count" },
          ],
          pickFacts: [jun25, base.months[0]],
          autoMonths: [],
        },
      },
    });
    expect(await sheet().findByRole("button", { name: "Pick months" })).toHaveAttribute("aria-pressed", "true");
    expect(box("Oct 2026")).toHaveAttribute("aria-checked", "true");
    expect(sheet().getByText("Brings in: +$90")).toBeInTheDocument();
    await userEvent.click(sheet().getByRole("button", { name: "Turn on" }));
    expect(onConfirm).toHaveBeenCalledWith({
      mode: "Pick",
      keepStart: false,
      rangeFrom: null,
      rangeTo: null,
      months: [
        { year: 2025, month: 6, treatment: "Count" },
        { year: 2026, month: 10, treatment: "Count" },
      ],
    });
  });

  it("month labels cross the year (Jan 2026 after Dec 2025)", async () => {
    const base = carryHistoryFixture();
    setup({ history: { ...base, months: [fact(2026, 1, 10000, 5000), fact(2025, 12, 10000, 2000)] } });
    await pickMode();
    const names = sheet()
      .getAllByRole("checkbox")
      .map((c) => c.getAttribute("aria-label") ?? c.textContent);
    expect(names).toEqual(["Jan 2026", "Dec 2025"]);
  });

  it("shows a skeleton with the confirm disabled while loading, and Retry after an error", async () => {
    let fail = true;
    server.use(
      http.get("/api/budget/carry-history", () =>
        fail ? HttpResponse.json({ title: "boom" }, { status: 500 }) : HttpResponse.json(carryHistoryFixture()),
      ),
    );
    renderWithProviders(
      <RolloverSheet open categoryId={3} categoryName="Groceries" year={2026} month={11} ownerId={null} busy={false} onCancel={vi.fn()} onConfirm={vi.fn()} />,
    );
    expect(sheet().getByRole("button", { name: "Turn on" })).toBeDisabled();
    expect(await sheet().findByText("Couldn't load past months.")).toBeInTheDocument();
    fail = false;
    await userEvent.click(sheet().getByRole("button", { name: "Retry" }));
    expect(await loaded()).toBeInTheDocument();
    expect(sheet().getByRole("button", { name: "Turn on" })).toBeEnabled();
  });

  it("disables the confirm while busy", async () => {
    server.use(http.get("/api/budget/carry-history", () => HttpResponse.json(carryHistoryFixture())));
    renderWithProviders(
      <RolloverSheet open categoryId={3} categoryName="Groceries" year={2026} month={11} ownerId={null} busy onCancel={vi.fn()} onConfirm={vi.fn()} />,
    );
    await loaded();
    expect(sheet().getByRole("button", { name: "Turn on" })).toBeDisabled();
  });

  it("reopening waits for fresh history instead of a cached prefill", async () => {
    const base = carryHistoryFixture();
    const [oct, sep, aug, jul] = base.months;
    // Prefill A: Change on a kept start (Save, auto months).
    const a: CarryHistory = {
      months: [aug, jul],
      hasOlder: false,
      prefill: { ...base.prefill, start: { year: 2026, month: 9 }, keepStart: true, autoMonths: [oct, sep] },
    };
    // Prefill B: roll-over was turned off and on again; Start moves, Oct pre-ticked.
    const b: CarryHistory = {
      ...base,
      prefill: { ...base.prefill, mode: "Pick", picks: [{ year: 2026, month: 10, treatment: "Count" }], pickFacts: [oct], autoMonths: [] },
    };
    let current = a;
    let release: () => void = () => {};
    server.use(
      http.get("/api/budget/carry-history", async () => {
        const body = current;
        if (body === b) await new Promise<void>((r) => (release = r));
        return HttpResponse.json(body);
      }),
    );
    function Harness() {
      const [open, setOpen] = useState(true);
      return (
        <>
          <button type="button" onClick={() => setOpen(true)}>
            Reopen
          </button>
          <RolloverSheet open={open} categoryId={3} categoryName="Groceries" year={2026} month={11} ownerId={null} busy={false} onCancel={() => setOpen(false)} onConfirm={vi.fn()} />
        </>
      );
    }
    renderWithProviders(<Harness />);
    expect(await sheet().findByRole("button", { name: "Save" })).toBeInTheDocument();
    await userEvent.click(sheet().getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    current = b;
    await userEvent.click(screen.getByRole("button", { name: "Reopen" }));
    expect(sheet().queryByRole("button", { name: "Save" })).not.toBeInTheDocument();
    expect(sheet().getByRole("button", { name: "Turn on" })).toBeDisabled();
    release();
    expect(await sheet().findByRole("button", { name: "Pick months" })).toHaveAttribute("aria-pressed", "true");
    expect(box("Oct 2026")).toHaveAttribute("aria-checked", "true");
    expect(sheet().getByRole("button", { name: "Turn on" })).toBeEnabled();
    expect(sheet().queryByText("Counting automatically")).not.toBeInTheDocument();
  });

  it("focus lands on Go negative when the prompt opens", async () => {
    setup();
    await pickMode();
    await userEvent.click(box("Jul 2026"));
    const dlg = within(await prompt());
    await waitFor(() => expect(dlg.getByRole("button", { name: "Go negative" })).toHaveFocus());
  });

  it("Month range with nothing loaded can't be confirmed", async () => {
    setup({ history: { ...carryHistoryFixture(), months: [] } });
    await userEvent.click(await loaded());
    await userEvent.click(sheet().getByRole("button", { name: "Month range" }));
    expect(sheet().getByRole("button", { name: "Turn on" })).toBeDisabled();
    await userEvent.click(sheet().getByRole("button", { name: "Start fresh" }));
    expect(sheet().getByRole("button", { name: "Turn on" })).toBeEnabled();
  });

  it("a saved range older than the loaded months only offers months it can show, and lists them", async () => {
    const base = carryHistoryFixture();
    const saved = [fact(2026, 1, 10000, 5000), fact(2026, 2, 10000, 7000), fact(2026, 3, null, 2000)];
    const { onConfirm } = setup({
      history: {
        ...base,
        prefill: {
          ...base.prefill,
          mode: "Range",
          rangeFrom: { year: 2026, month: 1 },
          rangeTo: { year: 2026, month: 3 },
          picks: [
            { year: 2026, month: 1, treatment: "Count" },
            { year: 2026, month: 2, treatment: "Count" },
            { year: 2026, month: 3, treatment: "Count" },
          ],
          pickFacts: saved,
          autoMonths: [],
        },
      },
    });
    expect(await sheet().findByRole("button", { name: "Month range" })).toHaveAttribute("aria-pressed", "true");
    const optionsOf = (label: string) =>
      within(sheet().getByLabelText(label))
        .getAllByRole("option")
        .map((o) => o.textContent);
    // Apr to Jun 2026 aren't loaded, so the range can't reach the loaded months yet.
    expect(optionsOf("To")).toEqual(["Mar 2026", "Feb 2026", "Jan 2026"]);
    expect(optionsOf("From")).toEqual(["Mar 2026", "Feb 2026", "Jan 2026"]);
    expect(sheet().getByText("+$50")).toBeInTheDocument();
    expect(sheet().getByText("+$30")).toBeInTheDocument();
    expect(sheet().getByText("−$20 · counted")).toBeInTheDocument();
    expect(sheet().getByText("Brings in: +$60")).toBeInTheDocument();
    await userEvent.selectOptions(sheet().getByLabelText("To"), "Feb 2026");
    expect(sheet().getByText("Brings in: +$80")).toBeInTheDocument();
    await userEvent.click(sheet().getByRole("button", { name: "Turn on" }));
    expect(onConfirm).toHaveBeenCalledWith({
      mode: "Range",
      keepStart: false,
      rangeFrom: { year: 2026, month: 1 },
      rangeTo: { year: 2026, month: 2 },
      months: [
        { year: 2026, month: 1, treatment: "Count" },
        { year: 2026, month: 2, treatment: "Count" },
      ],
    });
  });
});
