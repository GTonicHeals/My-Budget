import { render } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { BrandLogo } from "./BrandLogo";

describe("BrandLogo", () => {
  it("renders the word with its full stop", () => {
    const { container } = render(<BrandLogo />);
    expect(container.textContent).toBe("budget.");
  });

  it("draws the allocation tile at the given size, hidden from screen readers", () => {
    const { container } = render(<BrandLogo size={22} />);
    const svg = container.querySelector("svg")!;
    expect(svg).toHaveAttribute("aria-hidden", "true");
    expect(svg).toHaveAttribute("width", "22");
    expect(svg).toHaveAttribute("height", "22");
  });

  it("defaults to a 26px tile", () => {
    const { container } = render(<BrandLogo />);
    expect(container.querySelector("svg")).toHaveAttribute("width", "26");
  });

  it("colours the three shares with theme tokens so light and dark switch for free", () => {
    const { container } = render(<BrandLogo />);
    const fills = [...container.querySelectorAll("svg path")].map((p) => p.getAttribute("fill"));
    expect(fills).toEqual(["var(--ink)", "var(--cat-1)", "var(--pos)"]);
  });
});
