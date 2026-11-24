import { describe, expect, it } from "vitest";
import { FALLBACK_PALETTE, OTHER_COLOR, categoryColor } from "./series";
import { stackCategories } from "../features/home/stack";
import type { CategorySpend } from "../api/types";

const mk = (id: number, total: number, hex: string | null): CategorySpend => ({
  categoryId: id, name: `C${id}`, colorHex: hex, group: "Lifestyle", totalMinor: total, sharePct: 0,
  monthlyMinor: [total], lastMonthMinor: total, baselineMinor: 0, changePct: null,
});

describe("categoryColor", () => {
  it("uses the category's own hex", () => expect(categoryColor(7, "#c2502c")).toBe("#c2502c"));
  it("falls back by id, not rank", () => {
    expect(categoryColor(3, null)).toBe(categoryColor(3, undefined));
    expect(categoryColor(3, null)).toBe(FALLBACK_PALETTE[3 % FALLBACK_PALETTE.length]);
  });
  it("rejects malformed hex", () => expect(categoryColor(1, "red")).toBe(FALLBACK_PALETTE[1]));
  it("has 10 css-var fallbacks", () => {
    expect(FALLBACK_PALETTE).toHaveLength(10);
    expect(FALLBACK_PALETTE[0]).toBe("var(--cat-1)");
    expect(FALLBACK_PALETTE[9]).toBe("var(--cat-10)");
  });
});

describe("stack series colours", () => {
  it("keep a category's colour regardless of rank; other stays neutral", () => {
    const a = stackCategories([mk(1, 900, null), mk(2, 100, "#c2502c")]);
    const b = stackCategories([mk(1, 100, null), mk(2, 900, "#c2502c")]);
    const col = (s: ReturnType<typeof stackCategories>, id: string) => s.find((x) => x.key === id)!.color;
    expect(col(a, "1")).toBe(col(b, "1"));
    expect(col(a, "2")).toBe(col(b, "2"));
    const many = stackCategories(Array.from({ length: 7 }, (_, i) => mk(i + 1, 100 - i, null)));
    expect(many[many.length - 1].color).toBe(OTHER_COLOR);
  });
});
