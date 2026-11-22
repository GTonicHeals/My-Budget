import { describe, expect, test } from "vitest";
import { bugReportsFixture } from "../../test/fixtures";
import { reportCount, reportDate, reportMeta, statusLabel } from "./bugs";

describe("bugs", () => {
  test("status labels", () => {
    expect(statusLabel("InProgress")).toBe("In progress");
    expect(statusLabel("WontFix")).toBe("Won't fix");
    expect(statusLabel("Triaged")).toBe("Triaged");
  });

  test("count, meta and date", () => {
    const [a, b] = bugReportsFixture();
    expect(reportCount(0)).toBe("");
    expect(reportCount(1)).toBe("1 report");
    expect(reportCount(2)).toBe("2 reports");
    expect(reportMeta(a)).toBe("Page: /money/goals · v4.2.0");
    expect(reportMeta(b)).toBe("");
    expect(reportMeta({ ...a, appVersion: null })).toBe("Page: /money/goals");
    expect(reportDate(a)).toBe("Nov 3, 2026");
  });
});
