import { render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router";
import { describe, expect, test, vi } from "vitest";
import { Button } from "./Button";
import { EmptyState } from "./EmptyState";
import { ListRow, Swatch } from "./ListRow";
import { PageHeader } from "./PageHeader";
import { ProgressBar } from "./ProgressBar";
import { Segmented } from "./Segmented";
import { Section } from "./Section";
import { StatRow } from "./Stat";

const XSS = "<img src=x onerror=alert(1)>";

describe("ListRow", () => {
  test("onClick renders a button and fires the handler", async () => {
    const onClick = vi.fn();
    render(<ListRow title="Rent" onClick={onClick} />);
    await userEvent.click(screen.getByRole("button", { name: /rent/i }));
    expect(onClick).toHaveBeenCalledTimes(1);
  });

  test("long hostile title is ellipsised text, never HTML", () => {
    const { container } = render(<ListRow title={XSS + "x".repeat(200)} trailing="$5" />);
    expect(container.querySelector("img")).toBeNull();
    const t = screen.getByText(XSS + "x".repeat(200));
    expect(t.className).toMatch(/title/);
    expect(t.textContent).toBe(XSS + "x".repeat(200));
  });

  test("raw xss string is text content", () => {
    const { container } = render(<ListRow title={XSS} />);
    expect(container.querySelector("img")).toBeNull();
    expect(screen.getByText(XSS)).toBeInTheDocument();
  });

  test("href renders a link; static row is a div", () => {
    const { container, rerender } = render(
      <MemoryRouter>
        <ListRow title="Go" href="/x" />
      </MemoryRouter>,
    );
    expect(screen.getByRole("link", { name: /go/i })).toHaveAttribute("href", "/x");
    rerender(
      <MemoryRouter>
        <ListRow title="Static" />
      </MemoryRouter>,
    );
    expect(container.querySelector("button, a")).toBeNull();
  });

  test("external href renders a plain anchor outside the router", () => {
    render(<ListRow title="Password" href="/Account/Manage/ChangePassword" external chevron />);
    expect(screen.getByRole("link", { name: "Password" })).toHaveAttribute("href", "/Account/Manage/ChangePassword");
  });

  test("a row with progress drops its divider so the bar is the only rule", () => {
    const { container } = render(
      <>
        <ListRow title="Dining" progress={<ProgressBar pct={0} label="Dining" />} />
        <ListRow title="Gifts" />
      </>,
    );
    const items = container.querySelectorAll(":scope > div");
    expect(items[0].className).toMatch(/\bhasProgress\b/);
    expect(items[1].className).not.toMatch(/hasProgress/);
  });

  test("Swatch is aria-hidden", () => {
    const { container } = render(<Swatch color="#c2502c" />);
    expect(container.firstElementChild).toHaveAttribute("aria-hidden", "true");
  });
});

describe("StatRow", () => {
  test("renders labels and values with no caption paragraphs", () => {
    const { container } = render(
      <StatRow label="Totals" stats={[{ label: "Income", value: "$1" }, { label: "Spent", value: "$2", tone: "over" }]} />,
    );
    expect(screen.getByLabelText("Totals")).toBeInTheDocument();
    expect(screen.getByText("Income")).toBeInTheDocument();
    expect(screen.getByText("$2")).toBeInTheDocument();
    expect(container.querySelectorAll("p")).toHaveLength(0);
  });
});

describe("ProgressBar", () => {
  test("clamps pct to 0..100", () => {
    const { rerender } = render(<ProgressBar pct={150} label="Groceries" />);
    expect(screen.getByRole("progressbar", { name: "Groceries" })).toHaveAttribute("aria-valuenow", "100");
    rerender(<ProgressBar pct={-5} label="Groceries" />);
    expect(screen.getByRole("progressbar")).toHaveAttribute("aria-valuenow", "0");
    rerender(<ProgressBar pct={42} label="Groceries" />);
    expect(screen.getByRole("progressbar")).toHaveAttribute("aria-valuenow", "42");
  });
  test("color overrides the tone fill", () => {
    render(<ProgressBar pct={50} tone="over" color="#336699" label="Groceries" />);
    const fill = screen.getByRole("progressbar").firstElementChild as HTMLElement;
    expect(fill.style.background).toBe("rgb(51, 102, 153)");
    expect(fill.className).not.toMatch(/over/);
  });
});

describe("Button", () => {
  test("defaults to type=button with variant/size classes", () => {
    render(<Button>Save</Button>);
    const b = screen.getByRole("button", { name: "Save" });
    expect(b).toHaveAttribute("type", "button");
    expect(b.className).toMatch(/primary/);
    expect(b.className).toMatch(/md/);
  });
  test("variant and size applied", () => {
    render(
      <Button variant="danger" size="sm">
        Delete
      </Button>,
    );
    const b = screen.getByRole("button", { name: "Delete" });
    expect(b.className).toMatch(/danger/);
    expect(b.className).toMatch(/sm/);
  });
});

describe("EmptyState", () => {
  test("renders title and action", () => {
    render(<EmptyState title="No goals yet" action={<Button>New goal</Button>} />);
    expect(screen.getByText("No goals yet")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "New goal" })).toBeInTheDocument();
  });
});

describe("PageHeader and Section", () => {
  test("PageHeader has h1, action and controls", () => {
    render(
      <PageHeader title="Goals" action={<Button>Add</Button>}>
        <span>controls</span>
      </PageHeader>,
    );
    expect(screen.getByRole("heading", { level: 1, name: "Goals" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Add" })).toBeInTheDocument();
    expect(screen.getByText("controls")).toBeInTheDocument();
  });
  test("Section heading name excludes the count", () => {
    render(
      <Section title="Essentials" count={3}>
        <p>body</p>
      </Section>,
    );
    expect(screen.getByRole("heading", { name: "Essentials" })).toBeInTheDocument();
  });

  test("Section has h2, count and action", () => {
    render(
      <Section title="Essentials" count={3} action={<Button size="sm">Copy</Button>}>
        <p>body</p>
      </Section>,
    );
    expect(screen.getByRole("heading", { level: 2, name: "Essentials" })).toBeInTheDocument();
    expect(screen.getByText("3")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Copy" })).toBeInTheDocument();
  });
});

describe("Segmented", () => {
  test("marks the active option, labels the group and calls onChange", async () => {
    const onChange = vi.fn();
    render(
      <Segmented
        label="Range"
        value={6}
        onChange={onChange}
        options={[
          { value: 3, label: "3M", ariaLabel: "3 months" },
          { value: 6, label: "6M", ariaLabel: "6 months" },
        ]}
      />,
    );
    const group = screen.getByRole("group", { name: "Range" });
    expect(within(group).getByRole("button", { name: "6 months" })).toHaveAttribute("aria-pressed", "true");
    expect(within(group).getByRole("button", { name: "3 months" })).toHaveAttribute("aria-pressed", "false");
    await userEvent.click(within(group).getByRole("button", { name: "3 months" }));
    expect(onChange).toHaveBeenCalledWith(3);
  });

  test("fullWidth stretches the group", () => {
    render(<Segmented label="Mode" value="a" onChange={() => {}} fullWidth options={[{ value: "a", label: "A" }]} />);
    expect(screen.getByRole("group", { name: "Mode" }).className).toMatch(/\bfull\b/);
  });
});
