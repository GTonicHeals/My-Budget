import { describe, expect, it } from "vitest";
import { formatMoney, formatMoneyShort, plural } from "./format";

describe("formatMoney", () => {
  it("formats cents as en-CA dollars with grouping", () => {
    expect(formatMoney(124018)).toBe("$1,240.18");
  });

  it("uses an ASCII hyphen for negatives when unsigned", () => {
    expect(formatMoney(-500)).toBe("-$5.00");
  });

  it("prefixes U+2212 minus for negatives when signed", () => {
    expect(formatMoney(-500, { sign: true })).toBe("\u2212$5.00");
  });

  it("prefixes plus for positives when signed", () => {
    expect(formatMoney(500, { sign: true })).toBe("+$5.00");
  });

  it("renders zero and negative zero without a sign", () => {
    expect(formatMoney(0)).toBe("$0.00");
    expect(formatMoney(-0)).toBe("$0.00");
    expect(formatMoney(0, { sign: true })).toBe("$0.00");
    expect(formatMoney(-0, { sign: true })).toBe("$0.00");
  });

  it("drops cents when cents is false", () => {
    expect(formatMoney(124018, { cents: false })).toBe("$1,240");
  });

  it("does not print -$0 when rounding to whole dollars", () => {
    expect(formatMoney(-40, { cents: false })).toBe("$0");
  });
});

describe("formatMoneyShort", () => {
  it("formats whole dollars", () => {
    expect(formatMoneyShort(275900)).toBe("$2,759");
  });
});

describe("plural", () => {
  it("picks the singular only for exactly one", () => {
    expect(plural(1, "day", "days")).toBe("day");
    expect(plural(0, "day", "days")).toBe("days");
    expect(plural(10, "day", "days")).toBe("days");
  });
});
