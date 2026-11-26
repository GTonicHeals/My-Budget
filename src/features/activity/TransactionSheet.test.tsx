import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { BudgetOwner, SettingsJoint, TransactionInput, TransactionRow } from "../../api/types";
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
import { NOTE_KEY, resetNotesBootstrapForTests } from "./notes";
import { TransactionSheet } from "./TransactionSheet";

interface Sent {
  method: string;
  url: string;
  body: TransactionInput;
}
let sent: Sent[];
let categoryUrls: string[];

const JO_CATEGORIES = [
  { id: 40, name: "Mortgage", kind: "Expense", group: "Essentials", colorHex: null, icon: null },
  { id: 41, name: "Joint pay", kind: "Income", group: "Essentials", colorHex: null, icon: null },
];

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
  localStorage.clear();
  resetNotesBootstrapForTests();
  sent = [];
  categoryUrls = [];
  const record = async ({ request }: { request: Request }) => {
    sent.push({ method: request.method, url: new URL(request.url).pathname, body: await request.json() });
    return new HttpResponse(null, { status: 204 });
  };
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.get("/api/categories", ({ request }) => {
      const u = new URL(request.url);
      categoryUrls.push(u.search);
      return HttpResponse.json(u.searchParams.get("ownerId") === "u3" ? JO_CATEGORIES : categoriesFixture());
    }),
    http.get("/api/transactions", () => HttpResponse.json(txnPageFixture())),
    http.post("/api/transactions", record),
    http.put("/api/transactions/:id", record),
  );
});
afterEach(() => vi.useRealTimers());

function Harness({
  editing = null,
  ledger = SELF_OWNER,
  joint = [],
  defaultOwner = null,
  settingsJoint = null,
  onClosed,
}: {
  settingsJoint?: SettingsJoint | null;
  editing?: TransactionRow | null;
  ledger?: BudgetOwner;
  joint?: BudgetOwner[];
  defaultOwner?: string | null;
  onClosed?: () => void;
}) {
  const [open, setOpen] = useState(true);
  return (
    <TransactionSheet
      open={open}
      editing={editing}
      ledger={ledger}
      settings={settingsFixture({ jointBudgets: joint, defaultTransactionBudgetOwnerId: defaultOwner, joint: settingsJoint })}
      onClose={() => {
        setOpen(false);
        onClosed?.();
      }}
    />
  );
}

const user = () => userEvent.setup();
const optionTexts = (el: HTMLElement) => Array.from(el.querySelectorAll("option")).map((o) => o.textContent);

async function fillAndSubmit(u: ReturnType<typeof userEvent.setup>, amount: string) {
  const amt = await screen.findByLabelText("Amount");
  await u.clear(amt);
  if (amount) await u.type(amt, amount);
  await u.click(screen.getByRole("button", { name: "Add transaction" }));
}

async function categoriesLoaded() {
  await waitFor(() => expect(optionTexts(screen.getByLabelText("Category"))).toContain("Essentials · Groceries"));
}

describe("TransactionSheet", () => {
  test("while categories load the picker shows a disabled 'Loading categories…' (not 'No expense categories')", async () => {
    server.use(
      http.get("/api/categories", async () => {
        await new Promise((r) => setTimeout(r, 150));
        return HttpResponse.json(categoriesFixture());
      }),
    );
    renderWithProviders(<Harness />);
    const cat = await screen.findByLabelText("Category");
    expect(optionTexts(cat)).toEqual(["Loading categories…"]);
    expect(cat.querySelector("option")).toBeDisabled();
    await categoriesLoaded();
    expect(optionTexts(cat)).not.toContain("Loading categories…");
  });

  test("a failed categories request shows a disabled \"Couldn't load categories.\"", async () => {
    server.use(http.get("/api/categories", () => HttpResponse.json({ message: "boom" }, { status: 500 })));
    renderWithProviders(<Harness />);
    const cat = await screen.findByLabelText("Category");
    await waitFor(() => expect(optionTexts(cat)).toEqual(["Couldn't load categories."]));
    expect(cat.querySelector("option")).toBeDisabled();
  });

  test("add: expense options are 'Essentials · Groceries' etc. and Income switches to 'Salary'", async () => {
    const u = user();
    renderWithProviders(<Harness />);
    await screen.findByLabelText("Category");
    await categoriesLoaded();
    expect(optionTexts(screen.getByLabelText("Category"))).toEqual([
      "Essentials · Groceries",
      "Essentials · Transport",
      "Lifestyle · Dining",
      "Essentials · Internet",
      "Lifestyle · Streaming",
      "Essentials · Car payment",
    ]);
    expect(screen.getByLabelText("Amount")).toHaveFocus();
    await u.click(screen.getByRole("button", { name: "Income" }));
    expect(screen.getByRole("button", { name: "Income" })).toHaveAttribute("aria-pressed", "true");
    expect(optionTexts(screen.getByLabelText("Category"))).toEqual(["Salary"]);
  });

  test("add: posts { amount: 12.5, categoryId: 3, date: '2026-11-21', description: 'Milk', merchant: null, ownerId: null } and toasts 'Added $12.50'", async () => {
    const u = user();
    renderWithProviders(<Harness />);
    await screen.findByLabelText("Category");
    await categoriesLoaded();
    await u.type(screen.getByLabelText("Note (optional)"), "Milk");
    await fillAndSubmit(u, "12.5");
    expect(await screen.findByText("Added $12.50")).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: "POST",
        url: "/api/transactions",
        body: { amount: 12.5, categoryId: 3, date: "2026-11-21", description: "Milk", merchant: null, ownerId: null },
      },
    ]);
    expect(localStorage.getItem(NOTE_KEY)).toContain("milk");
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
  });

  test("add: a comma decimal ('10,50', iOS comma-locale keypad) posts amount 10.5", async () => {
    const u = user();
    renderWithProviders(<Harness />);
    await categoriesLoaded();
    const amt = screen.getByLabelText("Amount");
    expect(amt).toHaveAttribute("type", "text");
    expect(amt).toHaveAttribute("inputmode", "decimal");
    await fillAndSubmit(u, "10,50");
    expect(await screen.findByText("Added $10.50")).toBeInTheDocument();
    expect(sent[0].body).toMatchObject({ amount: 10.5 });
  });

  test("add: '', '0' and '-5' toast 'Enter a positive amount.' and never POST", async () => {
    const u = user();
    renderWithProviders(<Harness />);
    await screen.findByLabelText("Category");
    await categoriesLoaded();
    for (const v of ["", "0", "-5"]) {
      await fillAndSubmit(u, v);
      expect((await screen.findAllByText("Enter a positive amount.")).length).toBeGreaterThan(0);
    }
    expect(sent).toEqual([]);
    expect(screen.getByRole("dialog")).toBeInTheDocument();
  });

  test("add: pressing Enter twice posts once", async () => {
    const u = user();
    renderWithProviders(<Harness />);
    await screen.findByLabelText("Category");
    await categoriesLoaded();
    await u.type(screen.getByLabelText("Amount"), "5");
    await u.keyboard("{Enter}{Enter}");
    await screen.findByText("Added $5.00");
    expect(sent).toHaveLength(1);
  });

  test("shows no Budget select while joint", async () => {
    renderWithProviders(
      <Harness joint={[JOINT_OWNER]} settingsJoint={{ status: "Active", ledgerIsMine: true, partnerName: "Alex" }} />,
    );
    await screen.findByLabelText("Amount");
    expect(screen.queryByLabelText("Budget")).not.toBeInTheDocument();
  });

  test("joint: with jointBudgets [Jo], picking Jo's budget loads ?ownerId=u3 categories, shows 'Counts toward their budget.', posts ownerId 'u3' and toasts 'Added $12.50 to Jo’s budget'", async () => {
    const u = user();
    renderWithProviders(<Harness joint={[JOINT_OWNER]} />);
    const budget = await screen.findByLabelText("Budget");
    expect(optionTexts(budget)).toEqual(["Mine", "Jo’s budget (joint)"]);
    expect(screen.queryByText("Counts toward their budget.")).not.toBeInTheDocument();
    await u.selectOptions(budget, "u3");
    expect(screen.getByText("Counts toward their budget.")).toBeInTheDocument();
    await waitFor(() => expect(optionTexts(screen.getByLabelText("Category"))).toEqual(["Essentials · Mortgage"]));
    expect(categoryUrls).toContain("?ownerId=u3");
    await fillAndSubmit(u, "12.5");
    expect(await screen.findByText("Added $12.50 to Jo’s budget")).toBeInTheDocument();
    expect(sent[0].body).toMatchObject({ amount: 12.5, categoryId: 40, ownerId: "u3" });
    expect(document.body.textContent).not.toMatch(/charge/i);
  });

  test("joint ledger on screen preselects its budget", async () => {
    renderWithProviders(<Harness ledger={JOINT_OWNER} joint={[JOINT_OWNER]} />);
    expect(await screen.findByLabelText("Budget")).toHaveValue("u3");
  });

  test("view-only ledger on screen targets the saved default, never the viewed ledger", async () => {
    renderWithProviders(<Harness ledger={OTHER_OWNER} joint={[JOINT_OWNER]} defaultOwner="u3" />);
    expect(await screen.findByLabelText("Budget")).toHaveValue("u3");
  });

  test("edit: prefills fields, Budget select disabled, PUTs /api/transactions/101 with merchant 'FreshCo' kept and toasts 'Saved changes'", async () => {
    const u = user();
    const row = txnPageFixture().items[0];
    renderWithProviders(<Harness editing={row} joint={[JOINT_OWNER]} />);
    expect(await screen.findByRole("heading", { name: "Edit transaction" })).toBeInTheDocument();
    expect(screen.getByLabelText("Amount")).toHaveValue("41.2");
    expect(screen.getByLabelText("Date")).toHaveValue("2026-11-18");
    expect(screen.getByLabelText("Note (optional)")).toHaveValue("Weekly shop");
    expect(screen.getByLabelText("Budget")).toBeDisabled();
    await waitFor(() => expect(screen.getByLabelText("Category")).toHaveValue("3"));
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Saved changes")).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: "PUT",
        url: "/api/transactions/101",
        body: {
          amount: 41.2,
          categoryId: 3,
          date: "2026-11-18",
          description: "Weekly shop",
          merchant: "FreshCo",
          ownerId: null,
        },
      },
    ]);
  });

  test("edit of the Transfer row keeps categoryId 99 ('Savings Transfer') and shows the mirror hint", async () => {
    const u = user();
    const row = txnPageFixture().items[2];
    renderWithProviders(<Harness editing={row} />);
    const cat = await screen.findByLabelText("Category");
    await categoriesLoaded();
    expect(optionTexts(cat)[0]).toBe("Savings Transfer");
    expect(cat).toHaveValue("99");
    expect(
      screen.getByText("This entry mirrors a savings or debt movement. Editing it here doesn't change that balance."),
    ).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    await screen.findByText("Saved changes");
    expect(sent[0].body.categoryId).toBe(99);
  });

  test("server 400 'Amount must be positive.' is toasted verbatim and the sheet stays open", async () => {
    const u = user();
    server.use(
      http.post("/api/transactions", () => HttpResponse.json("Amount must be positive.", { status: 400 })),
    );
    renderWithProviders(<Harness />);
    await screen.findByLabelText("Category");
    await categoriesLoaded();
    await fillAndSubmit(u, "3");
    expect(await screen.findByText("Amount must be positive.")).toBeInTheDocument();
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Add transaction" })).toBeEnabled();
  });

  test("Escape with suggestions open closes only the suggestions; a second Escape closes the sheet", async () => {
    localStorage.setItem(NOTE_KEY, JSON.stringify({ coffee: { t: "Coffee", n: 2 } }));
    const u = user();
    const onClosed = vi.fn();
    renderWithProviders(<Harness onClosed={onClosed} />);
    await u.click(await screen.findByLabelText("Note (optional)"));
    expect(await screen.findByRole("listbox", { name: "Recent notes" })).toBeInTheDocument();
    await u.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("listbox")).not.toBeInTheDocument());
    expect(onClosed).not.toHaveBeenCalled();
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    await u.keyboard("{Escape}");
    await waitFor(() => expect(onClosed).toHaveBeenCalledTimes(1));
  });

  test("closing with suggestions open, then reopening: the first Escape closes the sheet", async () => {
    localStorage.setItem(NOTE_KEY, JSON.stringify({ coffee: { t: "Coffee", n: 2 } }));
    const u = user();
    function Reopen() {
      const [open, setOpen] = useState(true);
      return (
        <>
          <button type="button" onClick={() => setOpen(true)}>
            Reopen
          </button>
          <TransactionSheet
            open={open}
            editing={null}
            ledger={SELF_OWNER}
            settings={settingsFixture()}
            onClose={() => setOpen(false)}
          />
        </>
      );
    }
    renderWithProviders(<Reopen />);
    await u.click(await screen.findByLabelText("Note (optional)"));
    await screen.findByRole("listbox", { name: "Recent notes" });
    await u.click(screen.getByRole("button", { name: "Cancel" }));
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
    await u.click(screen.getByRole("button", { name: "Reopen" }));
    await screen.findByRole("dialog");
    await u.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
  });
});

describe("TransactionSheet delete", () => {
  test("Delete is offered only when editing and hands the row to the caller", async () => {
    const onDelete = vi.fn();
    const row = txnPageFixture().items[4];
    const { unmount } = renderWithProviders(<TransactionSheet open editing={row} ledger={SELF_OWNER} settings={settingsFixture()} onClose={() => {}} onDelete={onDelete} />);
    await userEvent.click(await screen.findByRole("button", { name: "Delete" }));
    expect(onDelete).toHaveBeenCalledWith(row);
    unmount();
    renderWithProviders(<TransactionSheet open editing={null} ledger={SELF_OWNER} settings={settingsFixture()} onClose={() => {}} onDelete={onDelete} />);
    await screen.findByRole("dialog", { name: "Add transaction" });
    expect(screen.queryByRole("button", { name: "Delete" })).toBeNull();
  });
});
