import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { OTHER_OWNER, SELF_OWNER } from "../../test/fixtures";
import { ContextSwitcher } from "./ContextSwitcher";

describe("ContextSwitcher", () => {
  it("renders nothing when hidden", () => {
    const { container } = render(<ContextSwitcher owners={[SELF_OWNER, OTHER_OWNER]} activeOwnerId={null} hidden onChange={() => {}} />);
    expect(container).toBeEmptyDOMElement();
  });

  it("renders nothing for a single owner", () => {
    const { container } = render(<ContextSwitcher owners={[SELF_OWNER]} activeOwnerId={null} onChange={() => {}} />);
    expect(container).toBeEmptyDOMElement();
  });

  it("shows chips, a view tag, and reports changes", async () => {
    const onChange = vi.fn();
    render(<ContextSwitcher owners={[SELF_OWNER, OTHER_OWNER]} activeOwnerId="u1" onChange={onChange} />);
    expect(screen.getByRole("button", { name: "You" })).toBeInTheDocument();
    const sam = screen.getByRole("button", { name: /Sam/ });
    expect(sam).toHaveTextContent("view");
    expect(screen.queryByText(/read-only/)).not.toBeInTheDocument();
    await userEvent.click(sam);
    expect(onChange).toHaveBeenCalledWith("u2");
  });

  it("shows the read-only note when a view-only owner is active", () => {
    render(<ContextSwitcher owners={[SELF_OWNER, OTHER_OWNER]} activeOwnerId="u2" onChange={() => {}} />);
    expect(screen.getByText("Viewing a shared budget · read-only.")).toBeInTheDocument();
  });

  it("shows the note but no view tag for an editable shared owner", () => {
    const editable = { ownerId: "u3", label: "Alex", isSelf: false, canEdit: true };
    render(<ContextSwitcher owners={[SELF_OWNER, editable]} activeOwnerId="u3" onChange={() => {}} />);
    expect(screen.getByText("Viewing a shared budget · read-only.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Alex" })).not.toHaveTextContent("view");
  });

  it("hides the read-only note when readOnlyNote is false", () => {
    render(<ContextSwitcher owners={[SELF_OWNER, OTHER_OWNER]} activeOwnerId="u2" readOnlyNote={false} onChange={() => {}} />);
    expect(screen.queryByText("Viewing a shared budget · read-only.")).not.toBeInTheDocument();
  });
});
