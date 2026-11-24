import { render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useState } from "react";
import { describe, expect, it, vi } from "vitest";
import { MoneyField } from "./MoneyField";

function Harness(props: { allowNegative?: boolean }) {
  const [v, setV] = useState("");
  return <MoneyField id="t" label="Target" optional hint={<span>Leave blank</span>} value={v} onChange={setV} {...props} />;
}

describe("MoneyField", () => {
  it("labels, hints and sets min", async () => {
    render(<Harness />);
    const input = screen.getByLabelText(/Target/);
    expect(screen.getByText(/\(optional\)/)).toBeInTheDocument();
    expect(screen.getByText("Leave blank")).toBeInTheDocument();
    expect(input).toHaveAttribute("min", "0");
    expect(input).toHaveAttribute("type", "number");
    expect(input).toHaveAttribute("inputmode", "decimal");
    expect(input).toHaveAttribute("step", "0.01");
    await userEvent.type(input, "12.5");
    expect(input).toHaveValue(12.5);
  });
  it("allowNegative drops min", () => {
    render(<Harness allowNegative />);
    expect(screen.getByLabelText(/Target/)).not.toHaveAttribute("min");
  });
  it("allowNegative uses a text keyboard so a minus key exists", () => {
    render(<Harness allowNegative />);
    expect(screen.getByLabelText(/Target/)).toHaveAttribute("inputmode", "text");
  });
  it("passes aria-label, disabled, blur and key handlers to the input", async () => {
    const onBlur = vi.fn();
    const onKeyDown = vi.fn();
    const { rerender } = render(
      <MoneyField id="b" label="Budget" aria-label="Rent budget" value="5" onChange={() => {}} onBlur={onBlur} onKeyDown={onKeyDown} />,
    );
    const input = screen.getByLabelText("Rent budget");
    await userEvent.type(input, "{Enter}");
    expect(onKeyDown).toHaveBeenCalled();
    await userEvent.tab();
    expect(onBlur).toHaveBeenCalledTimes(1);
    rerender(<MoneyField id="b" label="Budget" aria-label="Rent budget" value="5" onChange={() => {}} disabled />);
    expect(screen.getByLabelText("Rent budget")).toBeDisabled();
  });
});
