import { describe, expect, it } from "vitest";
import { formatMoney, initialsOf, formatMoneyCompact, formatMoneyShort, parseDollars, parsePositiveDollars, plural } from "./format";

describe("formatMoney", () => {
  it("auto cents", () => {
    expect(formatMoney(286700, { cents: "auto" })).toBe("$2,867");
    expect(formatMoney(286740, { cents: "auto" })).toBe("$2,867.40");
    expect(formatMoney(0, { cents: "auto" })).toBe("$0");
    expect(formatMoney(-286740, { cents: "auto" })).toBe("-$2,867.40");
  });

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

describe("formatMoneyCompact", () => {
  it("abbreviates thousands and keeps small values whole", () => {
    expect(formatMoneyCompact(740000)).toBe("$7.4k");
    expect(formatMoneyCompact(1230000)).toBe("$12k");
    expect(formatMoneyCompact(100000)).toBe("$1k");
    expect(formatMoneyCompact(7400)).toBe("$74");
    expect(formatMoneyCompact(0)).toBe("$0");
    expect(formatMoneyCompact(-30000)).toBe("−$300");
  });
});

describe("parseDollars", () => {
  it("parses trimmed decimals and rejects blank or non-numeric", () => {
    expect(parseDollars(" 12.5 ")).toBe(12.5);
    expect(parseDollars("")).toBeNull();
    expect(parseDollars("abc")).toBeNull();
    expect(parseDollars("-120.50")).toBe(-120.5);
  });
  it("parsePositiveDollars needs a value above zero", () => {
    expect(parsePositiveDollars("0")).toBeNull();
    expect(parsePositiveDollars("-5")).toBeNull();
    expect(parsePositiveDollars("0.01")).toBe(0.01);
  });
});

describe("initialsOf", () => {
  it("takes the first letter of up to two words", () => {
    expect(initialsOf("Sam Lee")).toBe("SL");
    expect(initialsOf("jo")).toBe("J");
    expect(initialsOf("Ana María López")).toBe("AM");
    expect(initialsOf("  ")).toBe("·");
    expect(initialsOf("Émile Côté")).toBe("ÉC");
  });
});

describe("parseDollars comma decimals", () => {
  it("accepts a comma as the decimal separator", () => {
    expect(parseDollars("10,50")).toBe(10.5);
    expect(parsePositiveDollars("0,5")).toBe(0.5);
  });
});
