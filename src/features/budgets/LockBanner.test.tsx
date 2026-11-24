import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { describe, expect, test, vi } from "vitest";
import { lockFixture } from "../../test/fixtures";
import { LockBanner } from "./LockBanner";

describe("LockBanner", () => {
  test("unlocked offers Lock it in", async () => {
    const onToggle = vi.fn();
    render(<LockBanner lock={lockFixture()} busy={false} onToggle={onToggle} />);
    expect(screen.getByText("December plan")).toBeInTheDocument();
    expect(screen.queryByText(/You can still/)).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Lock it in" }));
    expect(onToggle).toHaveBeenCalledWith(true);
    expect(document.body.textContent).not.toMatch(/reward|charge/i);
  });

  test("locked offers Unlock; busy disables it", async () => {
    const onToggle = vi.fn();
    const { rerender } = render(<LockBanner lock={lockFixture({ locked: true })} busy={false} onToggle={onToggle} />);
    expect(screen.getByText("December locked in")).toBeInTheDocument();
    expect(screen.queryByText(/You can still/)).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Unlock" }));
    expect(onToggle).toHaveBeenCalledWith(false);
    rerender(<LockBanner lock={lockFixture({ locked: true })} busy onToggle={onToggle} />);
    expect(screen.getByRole("button", { name: "Unlock" })).toBeDisabled();
    expect(document.body.textContent).not.toMatch(/reward|charge/i);
  });
});
