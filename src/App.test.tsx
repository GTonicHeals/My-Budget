import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import App from "./App";
import { renderWithProviders } from "./test/render";

describe("App", () => {
  it("renders the logo as a home link named Budget", () => {
    renderWithProviders(<App />, { route: "/money" });
    const home = screen.getByRole("link", { name: "Budget" });
    expect(home).toHaveTextContent("budget.");
    expect(home.querySelector("svg")).toHaveAttribute("aria-hidden", "true");
  });
});
