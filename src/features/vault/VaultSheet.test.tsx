import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useState } from "react";
import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { vaultFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { server } from "../../test/server";
import { VaultSheet, type VaultSheetMode } from "./VaultSheet";

interface Sent {
  method: string;
  url: string;
  body: Record<string, unknown>;
}

function setup(opts: { status?: number; detail?: string; delay?: number } = {}) {
  const sent: Sent[] = [];
  const handler = (method: "post" | "put", path: string) =>
    http[method](path, async ({ request }) => {
      sent.push({ method: request.method, url: new URL(request.url).pathname, body: (await request.json()) as Record<string, unknown> });
      await new Promise((r) => setTimeout(r, opts.delay ?? 10));
      return opts.status && opts.status !== 200
        ? HttpResponse.json({ title: "Bad", detail: opts.detail }, { status: opts.status })
        : new HttpResponse(null, { status: 204 });
    });
  server.use(
    http.get("/api/antiforgery/token", () => HttpResponse.json({ token: "t" })),
    handler("post", "/api/vault"),
    handler("put", "/api/vault/:id"),
  );
  return sent;
}

function Harness({ mode, onClosed }: { mode: VaultSheetMode; onClosed?: () => void }) {
  const [m, setM] = useState<VaultSheetMode | null>(mode);
  return (
    <>
      <button type="button" onClick={() => setM({ kind: "add" })}>
        Reopen
      </button>
      <VaultSheet
        mode={m}
        onClose={() => {
          setM(null);
          onClosed?.();
        }}
      />
    </>
  );
}

const [hydro, , locked] = vaultFixture();

const provider = () => screen.getByLabelText("Provider");
const label = () => screen.getByLabelText("Label");
const account = () => screen.getByLabelText("Account number");
const contract = () => screen.getByLabelText(/^Contract number/);
const notes = () => screen.getByLabelText(/^Notes/);

beforeEach(() => {
  vi.useFakeTimers({ toFake: ["Date"] });
  vi.setSystemTime(new Date(2026, 10, 21));
});
afterEach(() => {
  vi.useRealTimers();
  vi.restoreAllMocks();
});

describe("VaultSheet", () => {
  test("add posts the exact body and toasts", async () => {
    const sent = setup();
    const u = userEvent.setup();
    const onClosed = vi.fn();
    renderWithProviders(<Harness mode={{ kind: "add" }} onClosed={onClosed} />);
    expect(screen.getByRole("heading", { name: "Add account" })).toBeInTheDocument();
    expect(provider()).toHaveFocus();
    expect(provider()).toHaveAttribute("placeholder", "e.g. Hydro-Québec");
    expect(label()).toHaveAttribute("placeholder", "e.g. Home account");
    await u.type(provider(), " City Water ");
    await u.type(label(), "Cottage");
    await u.type(account(), " 0042 ");
    await u.click(screen.getByRole("button", { name: "Add account" }));
    expect(await screen.findByText("Added Cottage")).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: "POST",
        url: "/api/vault",
        body: { provider: "City Water", label: "Cottage", accountNumber: " 0042 ", contractNumber: null, notes: null },
      },
    ]);
    expect(onClosed).toHaveBeenCalledTimes(1);
  });

  test.each([
    ["", "L", "1"],
    ["P", "  ", "1"],
    ["P", "L", "   "],
  ])("required fields %j", async (p, l, a) => {
    const sent = setup();
    const u = userEvent.setup();
    const onClosed = vi.fn();
    renderWithProviders(<Harness mode={{ kind: "add" }} onClosed={onClosed} />);
    if (p) await u.type(provider(), p);
    if (l) await u.type(label(), l);
    if (a) await u.type(account(), a);
    await u.click(screen.getByRole("button", { name: "Add account" }));
    expect(await screen.findByText("Provider, label, and account number are required.")).toBeInTheDocument();
    expect(sent).toHaveLength(0);
    expect(onClosed).not.toHaveBeenCalled();
  });

  test("edit prefills and puts", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "edit", entry: hydro }} />);
    expect(screen.getByRole("heading", { name: "Edit account" })).toBeInTheDocument();
    expect(provider()).toHaveValue("Hydro-Québec");
    expect(label()).toHaveValue("Home account");
    expect(account()).toHaveValue("123456789");
    expect(contract()).toHaveValue("C-4455");
    expect(notes()).toHaveValue("Billing on the 15th");
    expect(notes().tagName).toBe("TEXTAREA");
    expect(notes()).toHaveAttribute("rows", "3");
    await u.clear(contract());
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Saved")).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: "PUT",
        url: "/api/vault/1",
        body: {
          provider: "Hydro-Québec",
          label: "Home account",
          accountNumber: "123456789",
          contractNumber: null,
          notes: "Billing on the 15th",
        },
      },
    ]);
  });

  test("re-enter a locked entry starts blank", async () => {
    const sent = setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "edit", entry: locked }} />);
    expect(provider()).toHaveValue("Old Bank");
    expect(label()).toHaveValue("Closed card");
    expect(account()).toHaveValue("");
    expect(contract()).toHaveValue("");
    expect(notes()).toHaveValue("");
    await u.type(account(), "5550001");
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Saved")).toBeInTheDocument();
    expect(sent).toEqual([
      {
        method: "PUT",
        url: "/api/vault/3",
        body: { provider: "Old Bank", label: "Closed card", accountNumber: "5550001", contractNumber: null, notes: null },
      },
    ]);
  });

  test("inputs never autocomplete", () => {
    setup();
    renderWithProviders(<Harness mode={{ kind: "edit", entry: hydro }} />);
    const boxes = screen.getAllByRole("textbox");
    expect(boxes).toHaveLength(5);
    for (const box of boxes) {
      expect(box).toHaveAttribute("autocomplete", "off");
      expect(box).toHaveAttribute("spellcheck", "false");
    }
  });

  test("server message verbatim; Enter twice posts once; nothing secret is logged", async () => {
    const sent = setup({ status: 400, detail: "Provider, label, and account number are required.", delay: 80 });
    const u = userEvent.setup();
    const onClosed = vi.fn();
    const { unmount } = renderWithProviders(<Harness mode={{ kind: "edit", entry: hydro }} onClosed={onClosed} />);
    await u.click(account());
    await u.keyboard("{Enter}{Enter}");
    expect(await screen.findByText("Provider, label, and account number are required.")).toBeInTheDocument();
    expect(sent).toHaveLength(1);
    expect(onClosed).not.toHaveBeenCalled();
    unmount();

    setup({ status: 500 });
    const err = vi.spyOn(console, "error").mockImplementation(() => {});
    const log = vi.spyOn(console, "log").mockImplementation(() => {});
    renderWithProviders(<Harness mode={{ kind: "edit", entry: hydro }} />);
    await u.click(screen.getByRole("button", { name: "Save changes" }));
    expect(await screen.findByText("Something went wrong. Please try again.")).toBeInTheDocument();
    const leaked = [...err.mock.calls, ...log.mock.calls].flat().some((arg) => {
      let text = String(arg);
      try {
        text += JSON.stringify(arg);
      } catch {
        /* unserializable */
      }
      return text.includes("123456789");
    });
    expect(err).toHaveBeenCalled();
    expect(leaked).toBe(false);
  });

  test("cancel discards typed secrets", async () => {
    setup();
    const u = userEvent.setup();
    renderWithProviders(<Harness mode={{ kind: "add" }} />);
    await u.type(account(), "999");
    await u.click(screen.getByRole("button", { name: "Cancel" }));
    expect(screen.queryByLabelText("Account number")).not.toBeInTheDocument();
    await u.click(screen.getByRole("button", { name: "Reopen" }));
    expect(account()).toHaveValue("");
  });
});
