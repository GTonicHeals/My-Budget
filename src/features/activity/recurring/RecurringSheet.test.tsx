import { screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import type { RecurringItem, SaveRecurringInput } from "../../../api/types";
import { categoriesFixture, recurringFixture } from "../../../test/fixtures";
import { renderWithProviders } from "../../../test/render";
import { server } from "../../../test/server";
import { RecurringSheet } from "./RecurringSheet";

interface Sent {
  method: string;
  url: string;
  body: SaveRecurringInput;
}
let sent: Sent[];
let status: number;

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
  sent = [];
  status = 204;
  const record = async ({ request }: { request: Request }) => {
    sent.push({ method: request.method, url: new URL(request.url).pathname, body: await request.json() });
    if (status !== 204) return HttpResponse.json({ detail: "Pick a category and a positive amount." }, { status });
    return new HttpResponse(null, { status: 204 });
  };
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    http.post("/api/recurring", record),
    http.put("/api/recurring/:id", record),
  );
});
afterEach(() => vi.useRealTimers());

function Harness({
  editing = null,
  state = recurringFixture(),
}: {
  editing?: RecurringItem | null;
  state?: ReturnType<typeof recurringFixture>;
}) {
  const [open, setOpen] = useState(true);
  return (
    <RecurringSheet open={open} editing={editing} state={state} categories={categoriesFixture()} onClose={() => setOpen(false)} />
  );
}

const user = () => userEvent.setup();
const noSections = () => ({ ...recurringFixture(), savingsOptions: [], debtOptions: [] });

describe("RecurringSheet", () => {
  test("add posts the full body", async () => {
    const u = user();
    renderWithProviders(<Harness state={noSections()} />);
    await u.selectOptions(await screen.findByLabelText("Category"), "Internet · Expense");
    await u.type(screen.getByLabelText("Amount"), "80");
    await u.selectOptions(screen.getByLabelText("Frequency"), "Monthly");
    await u.type(screen.getByLabelText("Description (optional)"), "Fibre");
    await u.click(screen.getByRole("button", { name: "Add recurring item" }));
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0].method).toBe("POST");
    expect(sent[0].url).toBe("/api/recurring");
    expect(sent[0].body).toEqual({
      categoryId: 11,
      amount: 80,
      frequency: "Monthly",
      startDate: "2026-11-21",
      description: "Fibre",
      savingsAccountId: null,
      savingsAllocationAmount: null,
      savingsAllocationPercentage: null,
      debtId: null,
      debtAllocationAmount: null,
    });
    expect(await screen.findByText("Recurring item scheduled")).toBeInTheDocument();
  });

  test("defaults: frequency Bi-weekly, start date today", async () => {
    renderWithProviders(<Harness />);
    expect(await screen.findByLabelText("Frequency")).toHaveValue("BiWeekly");
    expect(screen.getByLabelText("Start date")).toHaveValue("2026-11-21");
  });

  test("savings and debt sections appear only with options", async () => {
    renderWithProviders(<Harness state={noSections()} />);
    await screen.findByLabelText("Category");
    expect(screen.queryByText("Auto-save to savings (optional)")).not.toBeInTheDocument();
    expect(screen.queryByText("Auto-pay a debt (optional)")).not.toBeInTheDocument();
  });

  test("savings: Flat amount 50 -> savingsAccountId 7, flat allocation, percentage null", async () => {
    const u = user();
    renderWithProviders(<Harness />);
    expect(screen.queryByLabelText("Percent (%)")).not.toBeInTheDocument();
    await u.selectOptions(await screen.findByLabelText("Savings account"), "Rainy day");
    expect(screen.getByLabelText("Percent (%)")).toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Flat amount" }));
    const [mainAmount, flatAmount] = screen.getAllByLabelText("Amount");
    await u.type(flatAmount, "50");
    await u.type(mainAmount, "2500");
    await u.selectOptions(screen.getByLabelText("Category"), "Salary · Income");
    await u.click(screen.getByRole("button", { name: "Add recurring item" }));
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0].body).toMatchObject({
      savingsAccountId: 7,
      savingsAllocationAmount: 50,
      savingsAllocationPercentage: null,
    });
  });

  test("debt section: Car loan and 50 -> debtId 9, debtAllocationAmount 50", async () => {
    const u = user();
    renderWithProviders(<Harness />);
    await u.selectOptions(await screen.findByLabelText("Debt"), "Car loan ($8,200.00 left)");
    await u.type(screen.getByLabelText("Amount toward debt"), "50");
    await u.selectOptions(screen.getByLabelText("Category"), "Internet · Expense");
    await u.type(screen.getByLabelText("Amount"), "10");
    await u.click(screen.getByRole("button", { name: "Add recurring item" }));
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0].body).toMatchObject({ debtId: 9, debtAllocationAmount: 50 });
  });

  test("edit Salary prefills 10 % and PUTs /api/recurring/1", async () => {
    const u = user();
    renderWithProviders(<Harness editing={recurringFixture().items[0]} />);
    expect(await screen.findByLabelText("Category")).toHaveValue("10");
    expect(screen.getByLabelText("Percent (%)")).toHaveValue("10");
    expect(screen.getByLabelText("Savings account")).toHaveValue("7");
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0].method).toBe("PUT");
    expect(sent[0].url).toBe("/api/recurring/1");
    expect(sent[0].body).toMatchObject({
      categoryId: 10,
      amount: 2500,
      savingsAccountId: 7,
      savingsAllocationPercentage: 10,
      savingsAllocationAmount: null,
    });
    expect(await screen.findByText("Saved changes")).toBeInTheDocument();
  });

  test("validation: missing category and zero amount send no request", async () => {
    const u = user();
    renderWithProviders(<Harness state={noSections()} />);
    await screen.findByLabelText("Category");
    await u.type(screen.getByLabelText("Amount"), "5");
    await u.click(screen.getByRole("button", { name: "Add recurring item" }));
    expect(await screen.findByText("Pick a category.")).toBeInTheDocument();
    await u.selectOptions(screen.getByLabelText("Category"), "Internet · Expense");
    await u.clear(screen.getByLabelText("Amount"));
    await u.type(screen.getByLabelText("Amount"), "0");
    await u.click(screen.getByRole("button", { name: "Add recurring item" }));
    expect(await screen.findByText("Enter a positive amount.")).toBeInTheDocument();
    expect(sent).toHaveLength(0);
  });

  test("a 400 is toasted verbatim", async () => {
    status = 400;
    const u = user();
    renderWithProviders(<Harness state={noSections()} />);
    await u.selectOptions(await screen.findByLabelText("Category"), "Internet · Expense");
    await u.type(screen.getByLabelText("Amount"), "5");
    await u.click(screen.getByRole("button", { name: "Add recurring item" }));
    expect(await screen.findByText("Pick a category and a positive amount.")).toBeInTheDocument();
  });
});
