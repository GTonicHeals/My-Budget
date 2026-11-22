import { describe, expect, test } from "vitest";
import { vaultFixture } from "../../test/fixtures";
import { deleteVaultMessage, filterVault, maskValue, NOTES_MASK, updatedText, visibleFields } from "./vault";

const [e1, e2, e3] = vaultFixture();

describe("vault display model", () => {
  test("maskValue", () => {
    expect(maskValue("123456789")).toBe("•••• 6789");
    expect(maskValue("98")).toBe("•••• 98");
    expect(maskValue("")).toBe("");
    expect(NOTES_MASK).toBe("••••••");
  });

  test("updatedText", () => {
    expect(updatedText("2026-11-03T12:00:00Z")).toBe("Updated Nov 3, 2026");
  });

  test("filterVault", () => {
    const all = vaultFixture();
    expect(filterVault(all, "hydro").map((e) => e.id)).toEqual([1]);
    expect(filterVault(all, "COTTAGE").map((e) => e.id)).toEqual([2]);
    expect(filterVault(all, "  ")).toHaveLength(3);
    expect(filterVault(all, "zzz")).toEqual([]);
  });

  test("visibleFields", () => {
    expect(visibleFields(e1)).toEqual(["accountNumber", "contractNumber", "notes"]);
    expect(visibleFields(e2)).toEqual(["accountNumber"]);
    expect(visibleFields(e3)).toEqual(["accountNumber"]);
  });

  test("deleteVaultMessage", () => {
    expect(deleteVaultMessage(e1)).toBe('Delete "Home account" (Hydro-Québec)? This cannot be undone.');
  });
});
