import { expect, test } from "vitest";
import { changelogFixture, launchChangelogFixture } from "../../test/fixtures";
import { financeReleases, hasFinance, releaseTitle, releaseWhen } from "./whatsNew";

test("finance releases drop non-finance items and empty releases", () => {
  const rs = financeReleases(changelogFixture(), "");
  expect(rs.map((r) => r.version)).toEqual(["Unreleased", "4.2.0"]);
  expect(rs[0].changes).toHaveLength(1);
  expect(rs[1].changes).toHaveLength(2);
  expect(hasFinance(changelogFixture())).toBe(true);
});

test("Fixed includes Removed", () => {
  const fixed = financeReleases(changelogFixture(), "Fixed");
  expect(fixed.map((r) => r.version)).toEqual(["4.2.0"]);
  expect(fixed[0].changes.map((c) => c.kind)).toEqual(["Fixed", "Removed"]);
  expect(financeReleases(changelogFixture(), "Changed")).toEqual([]);
});

test("releaseWhen", () => {
  const [u, r] = changelogFixture().releases;
  expect(releaseWhen(u)).toBe("In progress");
  expect(releaseWhen(r)).toBe("Nov 3, 2026");
});

test("releaseTitle prefers the Budget version", () => {
  const [launch, older] = launchChangelogFixture().releases;
  expect(releaseTitle(launch)).toBe("1.0");
  expect(releaseTitle({ ...older, version: "6.4.0", moneyVersion: null })).toBe("6.4.0");
});
