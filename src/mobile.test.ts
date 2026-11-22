import { readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";

// iPhone-specific guards that jsdom cannot observe through rendering.
const here = dirname(fileURLToPath(import.meta.url));
const read = (p: string) => readFileSync(resolve(here, p), "utf8");

describe("iPhone guards", () => {
  it("opts into safe-area insets so env(safe-area-inset-*) is non-zero", () => {
    const meta = read("../index.html").match(/<meta name="viewport" content="([^"]+)"/)?.[1] ?? "";
    expect(meta).toContain("viewport-fit=cover");
  });

  it("keeps text inputs at 16px or more so iOS Safari does not zoom on focus", () => {
    const rule = read("features/home/BudgetList.module.css").match(/\.input\s*\{([^}]*)\}/)?.[1] ?? "";
    const size = Number(rule.match(/font-size:\s*(\d+)px/)?.[1] ?? 0);
    expect(size).toBeGreaterThanOrEqual(16);
  });

  it("form controls in ui/Field.module.css are 16px or more", () => {
    const rule = read("ui/Field.module.css").match(/\.control\s*\{([^}]*)\}/)?.[1] ?? "";
    const size = Number(rule.match(/font-size:\s*(\d+)px/)?.[1] ?? 0);
    expect(size).toBeGreaterThanOrEqual(16);
  });

  it("textareas in ui/Field.module.css are 16px or more", () => {
    const rule = read("ui/Field.module.css").match(/\.textarea\s*\{([^}]*)\}/)?.[1];
    expect(rule).toBeDefined();
    expect(rule).toMatch(/composes:\s*control\s*;/);
    const size = rule?.match(/font-size:\s*(\d+)px/)?.[1];
    if (size !== undefined) expect(Number(size)).toBeGreaterThanOrEqual(16);
    expect(rule).not.toMatch(/\bfont\s*:/);
  });
});
