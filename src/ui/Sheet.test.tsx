import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it, vi } from "vitest";
import { Sheet } from "./Sheet";

function Harness() {
  const [open, setOpen] = useState(false);
  return (
    <>
      <button type="button" onClick={() => setOpen(true)}>Groceries</button>
      <Sheet open={open} onClose={() => setOpen(false)} title="Groceries">
        <p>body</p>
      </Sheet>
    </>
  );
}

describe("Sheet", () => {
  it("close button has a 44px tap target", async () => {
    render(<Harness />);
    await userEvent.click(screen.getByRole("button", { name: "Groceries" }));
    expect(await screen.findByRole("button", { name: "Close" })).toHaveClass("pm-tap");
  });

  it("returns focus to the opener when closed with the close button", async () => {
    render(<Harness />);
    const opener = screen.getByRole("button", { name: "Groceries" });
    await userEvent.click(opener);
    await userEvent.click(await screen.findByRole("button", { name: "Close" }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(opener).toHaveFocus();
  });

  it("returns focus to the opener when closed with Escape", async () => {
    render(<Harness />);
    const opener = screen.getByRole("button", { name: "Groceries" });
    await userEvent.click(opener);
    await screen.findByRole("dialog");
    await userEvent.keyboard("{Escape}");
    expect(opener).toHaveFocus();
  });

  it("lets onEscapeKeyDown veto closing", async () => {
    const onClose = vi.fn();
    render(
      <Sheet open onClose={onClose} title="T" onEscapeKeyDown={(e) => e.preventDefault()}>
        <p>body</p>
      </Sheet>,
    );
    await screen.findByRole("dialog");
    await userEvent.keyboard("{Escape}");
    expect(onClose).not.toHaveBeenCalled();
  });
});
