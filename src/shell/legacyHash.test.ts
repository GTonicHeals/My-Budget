import { describe, expect, test } from "vitest";
import { legacyHashRoute } from "./legacyHash";

describe("legacyHashRoute", () => {
  test("maps every finance hash", () => {
    expect(legacyHashRoute("#txns")).toBe("/activity");
    expect(legacyHashRoute("#RECURRING")).toBe("/activity/recurring");
    expect(legacyHashRoute("#reports")).toBe("/analyze");
    expect(legacyHashRoute("#changelog")).toBe("/whats-new");
    expect(legacyHashRoute("#bugreport")).toBe("/report-bug");
    expect(legacyHashRoute("#envelopes")).toBe("/budgets/categories");
    expect(legacyHashRoute("#dashboard")).toBe("/");
    expect(legacyHashRoute("savings")).toBe("/goals");
  });

  test("unknown or empty hash is null", () => {
    expect(legacyHashRoute("")).toBeNull();
    expect(legacyHashRoute("#")).toBeNull();
    expect(legacyHashRoute("#nope")).toBeNull();
    expect(legacyHashRoute("#constructor")).toBeNull();
  });
});
