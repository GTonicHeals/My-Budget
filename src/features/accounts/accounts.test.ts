import { expect, test } from "vitest";
import { signedMoney } from "./accounts";

test("signedMoney never prefixes +", () => {
  expect(signedMoney(500)).toBe("$5");
  expect(signedMoney(-500)).toBe("−$5");
});
