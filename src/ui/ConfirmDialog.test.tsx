import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { ConfirmDialog } from "./ConfirmDialog";

function setup(props: Partial<Parameters<typeof ConfirmDialog>[0]> = {}) {
  const onConfirm = vi.fn();
  const onCancel = vi.fn();
  render(
    <ConfirmDialog open title="Delete this?" message="This cannot be undone." confirmLabel="Delete transaction"
      onConfirm={onConfirm} onCancel={onCancel} {...props} />,
  );
  return { onConfirm, onCancel };
}

describe("ConfirmDialog", () => {
  it("renders an alertdialog with title and message", () => {
    setup();
    const dlg = screen.getByRole("alertdialog", { name: "Delete this?" });
    expect(dlg).toHaveTextContent("This cannot be undone.");
  });

  it("focuses the confirm button on open", async () => {
    setup();
    expect(await screen.findByRole("button", { name: "Delete transaction" })).toHaveFocus();
  });

  it("calls onConfirm when the confirm button is clicked", async () => {
    const { onConfirm } = setup();
    await userEvent.click(screen.getByRole("button", { name: "Delete transaction" }));
    expect(onConfirm).toHaveBeenCalledOnce();
  });

  it("calls onCancel on Escape and on Cancel", async () => {
    const { onCancel } = setup();
    await userEvent.keyboard("{Escape}");
    expect(onCancel).toHaveBeenCalledTimes(1);
    await userEvent.click(screen.getByRole("button", { name: "Cancel" }));
    expect(onCancel).toHaveBeenCalledTimes(2);
  });

  it("disables confirm while busy", () => {
    setup({ busy: true });
    expect(screen.getByRole("button", { name: "Delete transaction" })).toBeDisabled();
  });
});
