import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { http, HttpResponse } from "msw";
import { useState } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { server } from "../../test/server";
import { NoteInput } from "./NoteInput";
import { NOTE_KEY, resetNotesBootstrapForTests } from "./notes";

beforeEach(() => {
  localStorage.clear();
  resetNotesBootstrapForTests();
  server.use(http.get("/api/transactions", () => HttpResponse.json({
    items: [{ description: "Coffee" }, { description: "Coffee" }, { description: "Rent" }],
    totalItems: 3, page: 0, pageSize: 100, canEdit: true,
  })));
});

function Harness({ onOpen }: { onOpen?: (o: boolean) => void }) {
  const [v, setV] = useState("");
  return <NoteInput id="note" value={v} onChange={setV} onSuggestionsOpenChange={onOpen} />;
}

describe("NoteInput", () => {
  it("focus shows the top 3 suggestions with counts", async () => {
    const user = userEvent.setup();
    render(<Harness />);
    await user.click(screen.getByRole("combobox"));
    const opts = await screen.findAllByRole("option");
    expect(opts.map((o) => o.textContent)).toEqual(["Coffee ×2", "Rent ×1"]);
    expect(screen.getByRole("listbox", { name: "Recent notes" })).toBeInTheDocument();
  });

  it("typing filters; ArrowDown + Enter picks the option and calls onChange", async () => {
    localStorage.setItem(NOTE_KEY, JSON.stringify({ coffee: { t: "Coffee", n: 2 }, rent: { t: "Rent", n: 1 } }));
    const user = userEvent.setup();
    render(<Harness />);
    const input = screen.getByRole("combobox");
    await user.click(input);
    await user.type(input, "ren");
    expect(screen.getAllByRole("option")).toHaveLength(1);
    await user.keyboard("{ArrowDown}{Enter}");
    expect(input).toHaveValue("Rent");
    expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
  });

  it("Escape hides the list and reports onSuggestionsOpenChange(false)", async () => {
    localStorage.setItem(NOTE_KEY, JSON.stringify({ coffee: { t: "Coffee", n: 2 } }));
    const onOpen = vi.fn();
    const user = userEvent.setup();
    render(<Harness onOpen={onOpen} />);
    await user.click(screen.getByRole("combobox"));
    expect(await screen.findByRole("listbox")).toBeInTheDocument();
    expect(onOpen).toHaveBeenLastCalledWith(true);
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("listbox")).not.toBeInTheDocument();
    expect(onOpen).toHaveBeenLastCalledWith(false);
  });
});
