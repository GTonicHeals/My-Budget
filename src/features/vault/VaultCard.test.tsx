import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, test, vi } from "vitest";
import type { VaultEntry } from "../../api/types";
import { vaultFixture } from "../../test/fixtures";
import { renderWithProviders } from "../../test/render";
import { VaultCard } from "./VaultCard";

const entryById = (id: number) => vaultFixture().find((e) => e.id === id)!;

function setup(entry: VaultEntry, revealed = false) {
  const onToggleReveal = vi.fn();
  const onCopy = vi.fn();
  const onAction = vi.fn();
  const view = renderWithProviders(
    <VaultCard entry={entry} revealed={revealed} onToggleReveal={onToggleReveal} onCopy={onCopy} onAction={onAction} />,
  );
  return { onToggleReveal, onCopy, onAction, ...view };
}

describe("VaultCard", () => {
  test("masked by default, revealed on demand", () => {
    const e1 = entryById(1);
    const { unmount } = setup(e1, false);
    const card = screen.getByRole("article", { name: "Home account" });
    expect(card).toHaveTextContent("Hydro-Québec");
    expect(screen.getByText("•••• 6789")).toBeInTheDocument();
    expect(screen.getByText("••••••")).toBeInTheDocument();
    expect(card).not.toHaveTextContent("123456789");
    expect(card).not.toHaveTextContent("Billing on the 15th");
    expect(screen.getByRole("button", { name: "Reveal secrets" })).toHaveAttribute("aria-pressed", "false");
    unmount();

    setup(e1, true);
    expect(screen.getByText("123456789")).toBeInTheDocument();
    expect(screen.getByText("C-4455")).toBeInTheDocument();
    expect(screen.getByText("Billing on the 15th")).toBeInTheDocument();
    expect(screen.queryByText("•••• 6789")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Hide secrets" })).toHaveAttribute("aria-pressed", "true");
  });

  test("reveal and copy call back without exposing the value in labels", async () => {
    const user = userEvent.setup();
    const e1 = entryById(1);
    const { onToggleReveal, onCopy, container } = setup(e1, true);
    await user.click(screen.getByRole("button", { name: "Hide secrets" }));
    expect(onToggleReveal).toHaveBeenCalledWith(1);
    await user.click(screen.getByRole("button", { name: "Copy Account #" }));
    expect(onCopy).toHaveBeenCalledWith(e1, "accountNumber");
    await user.click(screen.getByRole("button", { name: "Copy Contract #" }));
    expect(onCopy).toHaveBeenCalledWith(e1, "contractNumber");
    await user.click(screen.getByRole("button", { name: "Copy Notes" }));
    expect(onCopy).toHaveBeenCalledWith(e1, "notes");
    for (const el of container.querySelectorAll("[aria-label], [title]")) {
      for (const attr of ["aria-label", "title"]) {
        const v = el.getAttribute(attr) ?? "";
        expect(v).not.toContain("6789");
        expect(v).not.toContain("C-4455");
        expect(v).not.toContain("Billing");
      }
    }
  });

  test("reveal button calls back from the masked state", async () => {
    const user = userEvent.setup();
    const { onToggleReveal } = setup(entryById(1), false);
    await user.click(screen.getByRole("button", { name: "Reveal secrets" }));
    expect(onToggleReveal).toHaveBeenCalledWith(1);
  });

  test("optional fields are omitted", () => {
    setup(entryById(2), true);
    expect(screen.getByText("Account #")).toBeInTheDocument();
    expect(screen.getByText("98")).toBeInTheDocument();
    expect(screen.queryByText("Contract #")).not.toBeInTheDocument();
    expect(screen.queryByText("Notes")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Copy Contract #" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Copy Notes" })).not.toBeInTheDocument();
  });

  test("locked entry", async () => {
    const user = userEvent.setup();
    const e3 = entryById(3);
    const { onAction } = setup(e3, true);
    expect(screen.getByLabelText("Can’t be decrypted")).toBeInTheDocument();
    expect(
      screen.getByText(
        "Can’t be decrypted — its encryption key is no longer available. Re-enter the details to restore it, or delete this entry.",
      ),
    ).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Reveal secrets" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Hide secrets" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Copy Account #" })).not.toBeInTheDocument();
    expect(screen.queryByText("Account #")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Edit Closed card" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Re-enter Closed card" }));
    expect(onAction).toHaveBeenCalledWith("edit", e3);
    await user.click(screen.getByRole("button", { name: "Delete Closed card" }));
    expect(onAction).toHaveBeenCalledWith("delete", e3);
  });

  test("footer date and actions", async () => {
    const user = userEvent.setup();
    const e1 = entryById(1);
    const { onAction } = setup(e1);
    expect(screen.getByText("Updated Nov 3, 2026")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Edit Home account" }));
    expect(onAction).toHaveBeenCalledWith("edit", e1);
    await user.click(screen.getByRole("button", { name: "Delete Home account" }));
    expect(onAction).toHaveBeenCalledWith("delete", e1);
  });
});
