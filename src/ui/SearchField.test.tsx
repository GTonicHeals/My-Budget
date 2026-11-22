import { screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { useLocation } from "react-router";
import { describe, expect, test } from "vitest";
import { renderWithProviders } from "../test/render";
import { SearchField, usePageQuery } from "./SearchField";

function Loc() {
  const l = useLocation();
  return <output data-testid="loc">{l.search}</output>;
}

function Harness() {
  const [q, setQ] = usePageQuery();
  return (
    <>
      <SearchField label="Search things" value={q} onChange={setQ} />
      <Loc />
    </>
  );
}

describe("SearchField", () => {
  test("writes ?q= and clears it", async () => {
    const u = userEvent.setup();
    renderWithProviders(<Harness />, { route: "/money/vault" });
    const input = screen.getByLabelText("Search things");
    expect(input).toHaveAttribute("placeholder", "Search things");
    expect(screen.queryByRole("button", { name: "Clear search" })).not.toBeInTheDocument();
    await u.type(input, "hy");
    expect(screen.getByTestId("loc").textContent).toBe("?q=hy");
    expect(input).toHaveValue("hy");
    await u.click(screen.getByRole("button", { name: "Clear search" }));
    expect(screen.getByTestId("loc").textContent).toBe("");
    expect(input).toHaveValue("");
    expect(screen.queryByRole("button", { name: "Clear search" })).not.toBeInTheDocument();
  });
});
