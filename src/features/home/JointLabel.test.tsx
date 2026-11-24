import { render, screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { JointLabel } from "./JointLabel";

describe("JointLabel", () => {
  it("renders partner name", () => {
    render(
      <JointLabel
        joint={{ status: "Active", ledgerIsMine: true, partnerName: "Alex" }}
      />,
    );
    expect(screen.getByText("Joint budget · with Alex")).toBeInTheDocument();
  });

  it("renders nothing without a joint budget", () => {
    const { container } = render(<JointLabel joint={null} />);
    expect(container).toBeEmptyDOMElement();
  });
});
