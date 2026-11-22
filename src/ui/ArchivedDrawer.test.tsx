import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { ArchivedDrawer } from "./ArchivedDrawer";

const items = [
  { id: 10, name: "Concert", balanceMinor: 2500 },
  { id: 11, name: "Trip", balanceMinor: 0 },
];

describe("ArchivedDrawer", () => {
  it("toggles, restores, deletes and stays open", async () => {
    const onRestore = vi.fn();
    const onDelete = vi.fn();
    const { rerender } = render(<ArchivedDrawer title="Archived" items={items} onRestore={onRestore} onDelete={onDelete} busyId={null} />);
    const toggle = screen.getByRole("button", { name: /Archived/ });
    expect(toggle).toHaveAttribute("aria-expanded", "false");
    expect(screen.queryByText(/Concert/)).not.toBeInTheDocument();
    await userEvent.click(toggle);
    expect(screen.getByText("Concert · $25.00")).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Restore Concert" }));
    expect(onRestore).toHaveBeenCalledWith(10);
    await userEvent.click(screen.getByRole("button", { name: "Delete Trip" }));
    expect(onDelete).toHaveBeenCalledWith(11);
    rerender(<ArchivedDrawer title="Archived" items={items.slice(1)} onRestore={onRestore} onDelete={onDelete} busyId={null} />);
    expect(screen.getByRole("button", { name: /Archived/ })).toHaveAttribute("aria-expanded", "true");
    expect(screen.getByText(/Trip/)).toBeInTheDocument();
  });
  it("has no Delete without onDelete and disables the busy item", async () => {
    render(<ArchivedDrawer title="Archived" items={items} onRestore={() => {}} busyId={10} />);
    await userEvent.click(screen.getByRole("button", { name: /Archived/ }));
    expect(screen.queryByRole("button", { name: /Delete/ })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Restore Concert" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Restore Trip" })).toBeEnabled();
  });
  it("renders nothing when empty", () => {
    const { container } = render(<ArchivedDrawer title="Archived" items={[]} onRestore={() => {}} busyId={null} />);
    expect(container).toBeEmptyDOMElement();
  });
});
