import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { ReactNode } from "react";
import { act, cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Toolbar } from "./Toolbar";
import { parseFilters, type TxnFilters } from "./filters";
import { categoriesFixture } from "../../test/fixtures";

const base = (patch: Partial<TxnFilters> = {}): TxnFilters => ({ ...parseFilters(new URLSearchParams()), ...patch });

function setup(filters: TxnFilters = base()) {
  const onChange = vi.fn();
  const onClearAll = vi.fn();
  const utils = render(
    <Toolbar filters={filters} categories={categoriesFixture()} monthLabel="November 2026" onChange={onChange} onClearAll={onClearAll} />,
  );
  return { onChange, onClearAll, ...utils };
}

afterEach(() => {
  vi.useRealTimers();
});

test("search debounces 300 ms and trims", () => {
  vi.useFakeTimers();
  // userEvent's async wrapper hangs under vitest fake timers, so keystrokes are fired directly.
  const { onChange } = setup();
  const input = screen.getByLabelText("Search transactions");
  fireEvent.change(input, { target: { value: " mi" } });
  act(() => {
    vi.advanceTimersByTime(200);
  });
  fireEvent.change(input, { target: { value: " milk " } });
  act(() => {
    vi.advanceTimersByTime(299);
  });
  expect(onChange).not.toHaveBeenCalled();
  act(() => {
    vi.advanceTimersByTime(1);
  });
  expect(onChange).toHaveBeenCalledTimes(1);
  expect(onChange).toHaveBeenCalledWith({ search: "milk" });
});

test("clear search fires immediately", async () => {
  const user = userEvent.setup();
  const { onChange } = setup(base({ search: "coffee" }));
  expect(screen.getByLabelText("Search transactions")).toHaveValue("coffee");
  await user.click(screen.getByRole("button", { name: "Clear search" }));
  expect(onChange).toHaveBeenCalledWith({ search: "" });
  expect(screen.getByLabelText("Search transactions")).toHaveValue("");
});

test("kind seg and category select emit patches", async () => {
  const user = userEvent.setup();
  const { onChange } = setup();
  await user.click(screen.getByRole("button", { name: "Income" }));
  expect(onChange).toHaveBeenCalledWith({ kind: "Income" });
  await user.selectOptions(screen.getByLabelText("Filter by category"), "Groceries");
  expect(onChange).toHaveBeenCalledWith({ categoryId: 3 });
  await user.selectOptions(screen.getByLabelText("Filter by category"), "All categories");
  expect(onChange).toHaveBeenCalledWith({ categoryId: null });
});

test("date button names the window and toggles the panel", async () => {
  const user = userEvent.setup();
  setup();
  const btn = screen.getByRole("button", { name: "November 2026" });
  expect(btn).toHaveAttribute("aria-expanded", "false");
  await user.click(btn);
  expect(btn).toHaveAttribute("aria-expanded", "true");
  expect(document.getElementById(btn.getAttribute("aria-controls")!)).toBeInTheDocument();
  expect(screen.getByRole("button", { name: "Last 90 days" })).toBeInTheDocument();
});

test("presets emit range patches and the active one is pressed", async () => {
  const user = userEvent.setup();
  const { onChange } = setup(base({ range: "30" }));
  // With range "30" the date button is also labelled "Last 30 days"; the first match is the toggle.
  await user.click(screen.getAllByRole("button", { name: "Last 30 days" })[0]);
  const pressed = screen.getAllByRole("button", { pressed: true });
  expect(pressed.map((b) => b.textContent)).toContain("Last 30 days");
  expect(screen.getByRole("button", { name: "Last 90 days" })).toHaveAttribute("aria-pressed", "false");
  await user.click(screen.getByRole("button", { name: "Last 90 days" }));
  expect(onChange).toHaveBeenLastCalledWith({ range: "90", from: "", to: "" });
  await user.click(screen.getByRole("button", { name: "November 2026" }));
  expect(onChange).toHaveBeenLastCalledWith({ range: null, from: "", to: "" });
});

test("custom From clears the preset", async () => {
  const user = userEvent.setup();
  const { onChange } = setup();
  await user.click(screen.getByRole("button", { name: "November 2026" }));
  fireEvent.change(screen.getByLabelText("From"), { target: { value: "2026-11-03" } });
  expect(onChange).toHaveBeenCalledWith({ from: "2026-11-03", range: null });
  await user.click(screen.getByRole("button", { name: "Clear" }));
  expect(onChange).toHaveBeenLastCalledWith({ from: "", to: "", range: null });
});

test("chips: one per active filter, Clear all only when >1, date chip clears from/to/range", async () => {
  const user = userEvent.setup();
  const one = setup(base({ kind: "Income" }));
  expect(screen.getAllByRole("button", { name: /Remove filter/ })).toHaveLength(1);
  expect(screen.queryByRole("button", { name: "Clear all" })).toBeNull();
  one.unmount();

  const { onChange, onClearAll } = setup(base({ kind: "Income", categoryId: 3, range: "90" }));
  expect(screen.getAllByRole("button", { name: /Remove filter/ })).toHaveLength(3);
  await user.click(screen.getByRole("button", { name: "Remove filter Last 90 days" }));
  expect(onChange).toHaveBeenLastCalledWith({ from: "", to: "", range: null });
  await user.click(screen.getByRole("button", { name: "Remove filter Income" }));
  expect(onChange).toHaveBeenLastCalledWith({ kind: null });
  await user.click(screen.getByRole("button", { name: "Remove filter Groceries" }));
  expect(onChange).toHaveBeenLastCalledWith({ categoryId: null });
  await user.click(screen.getByRole("button", { name: "Clear all" }));
  expect(onClearAll).toHaveBeenCalled();
});

test("re-syncs the draft when filters.search changes from outside", () => {
  const { rerender, onChange, onClearAll } = setup(base({ search: "coffee" }));
  rerender(<Toolbar filters={base({ search: "" })} categories={categoriesFixture()} monthLabel="November 2026" onChange={onChange} onClearAll={onClearAll} />);
  expect(screen.getByLabelText("Search transactions")).toHaveValue("");
  rerender(<Toolbar filters={base({ search: "tea" })} categories={categoriesFixture()} monthLabel="November 2026" onChange={onChange} onClearAll={onClearAll} />);
  expect(screen.getByLabelText("Search transactions")).toHaveValue("tea");
});

test("a trailing space survives the parent echoing the trimmed value", () => {
  vi.useFakeTimers();
  const { rerender, onChange, onClearAll } = setup();
  const input = screen.getByLabelText("Search transactions");
  fireEvent.change(input, { target: { value: "milk " } });
  act(() => {
    vi.advanceTimersByTime(300);
  });
  expect(onChange).toHaveBeenCalledWith({ search: "milk" });
  rerender(<Toolbar filters={base({ search: "milk" })} categories={categoriesFixture()} monthLabel="November 2026" onChange={onChange} onClearAll={onClearAll} />);
  expect(input).toHaveValue("milk ");
});

test("desktop: sort select emits sort and dir", async () => {
  const user = userEvent.setup();
  const { onChange } = setup();
  await user.selectOptions(screen.getByLabelText("Sort"), "Amount:desc");
  expect(onChange).toHaveBeenCalledWith({ sort: "Amount", dir: "desc" });
  await user.selectOptions(screen.getByLabelText("Sort"), "Description:asc");
  expect(onChange).toHaveBeenLastCalledWith({ sort: "Description", dir: "asc" });
});

test("desktop: ledger slot renders inline and there is no Filter button", () => {
  render(
    <Toolbar filters={base()} categories={categoriesFixture()} monthLabel="November 2026" onChange={vi.fn()} onClearAll={vi.fn()} ledger={<select aria-label="Whose ledger"><option>Mine</option></select>} />,
  );
  expect(screen.getByLabelText("Whose ledger")).toBeInTheDocument();
  expect(screen.queryByRole("button", { name: /^Filter/ })).toBeNull();
});

describe("phone", () => {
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

  function phone(filters: TxnFilters = base(), extra: { ledger?: ReactNode; ledgerActive?: boolean } = {}) {
    const onChange = vi.fn();
    const onClearAll = vi.fn();
    render(
      <Toolbar filters={filters} categories={categoriesFixture()} monthLabel="November 2026" onChange={onChange} onClearAll={onClearAll} {...extra} />,
    );
    return { onChange, onClearAll };
  }

  test("toolbar is a search field plus one Filter button; controls live in the sheet", async () => {
    const user = userEvent.setup();
    phone();
    expect(screen.getByLabelText("Search transactions")).toBeInTheDocument();
    expect(screen.queryByLabelText("Filter by category")).toBeNull();
    expect(screen.queryByRole("group", { name: "Kind" })).toBeNull();
    await user.click(screen.getByRole("button", { name: "Filter" }));
    const dialog = await screen.findByRole("dialog", { name: "Filter" });
    expect(within(dialog).getByLabelText("Filter by category")).toBeInTheDocument();
    expect(within(dialog).getByRole("group", { name: "Kind" })).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: "Last 90 days" })).toBeInTheDocument();
  });

  test("the badge counts non-default filters (type, category, date range, ledger), not search", () => {
    phone(base({ search: "x" }));
    expect(screen.getByRole("button", { name: "Filter" })).toBeInTheDocument();
    cleanup();
    phone(base({ kind: "Income", categoryId: 3, range: "90" }), { ledgerActive: true });
    expect(screen.getByRole("button", { name: "Filter, 4 active" })).toHaveTextContent("4");
    cleanup();
    phone(base({ from: "2026-11-01" }));
    expect(screen.getByRole("button", { name: "Filter, 1 active" })).toBeInTheDocument();
  });

  test("sheet edits the same filters", async () => {
    const user = userEvent.setup();
    const { onChange } = phone();
    await user.click(screen.getByRole("button", { name: "Filter" }));
    const dialog = await screen.findByRole("dialog", { name: "Filter" });
    await user.click(within(dialog).getByRole("button", { name: "Income" }));
    expect(onChange).toHaveBeenCalledWith({ kind: "Income" });
    await user.selectOptions(within(dialog).getByLabelText("Filter by category"), "Groceries");
    expect(onChange).toHaveBeenCalledWith({ categoryId: 3 });
    await user.click(within(dialog).getByRole("button", { name: "Last 30 days" }));
    expect(onChange).toHaveBeenLastCalledWith({ range: "30", from: "", to: "" });
  });

  test("ledger control appears in the sheet only when provided", async () => {
    const user = userEvent.setup();
    phone(base(), { ledger: <select aria-label="Whose ledger"><option>Mine</option></select> });
    await user.click(screen.getByRole("button", { name: "Filter" }));
    const dialog = await screen.findByRole("dialog", { name: "Filter" });
    expect(within(dialog).getByLabelText("Whose ledger")).toBeInTheDocument();
    await user.click(within(dialog).getByRole("button", { name: "Close" }));
    cleanup();
    phone();
    await user.click(screen.getByRole("button", { name: "Filter" }));
    expect(screen.queryByLabelText("Whose ledger")).toBeNull();
  });

  test("Reset clears type, category and date but not search", async () => {
    const user = userEvent.setup();
    const { onChange } = phone(base({ kind: "Income", search: "x" }));
    await user.click(screen.getByRole("button", { name: /^Filter/ }));
    await user.click(within(await screen.findByRole("dialog", { name: "Filter" })).getByRole("button", { name: "Reset" }));
    expect(onChange).toHaveBeenCalledWith({ kind: null, categoryId: null, from: "", to: "", range: null });
  });
});
