import { describe, expect, test } from "vitest";
import { JOINT_OWNER, OTHER_OWNER, SELF_OWNER } from "../../test/fixtures";
import { defaultTarget, ledgerLabel, resolveLedgerOwner } from "./ledger";

describe("ledger helpers", () => {
  test("ledgerLabel for self, joint and view-only", () => {
    expect(ledgerLabel(SELF_OWNER)).toBe("My ledger");
    expect(ledgerLabel(JOINT_OWNER)).toBe("Jo · joint");
    expect(ledgerLabel(OTHER_OWNER)).toBe("Sam · view only");
  });

  test("resolveLedgerOwner finds the requested owner, else self", () => {
    const owners = [SELF_OWNER, OTHER_OWNER];
    expect(resolveLedgerOwner(owners, "u2")).toBe(OTHER_OWNER);
    expect(resolveLedgerOwner(owners, "nope")).toBe(SELF_OWNER);
    expect(resolveLedgerOwner(owners, null)).toBe(SELF_OWNER);
    expect(resolveLedgerOwner([], null)).toBeUndefined();
  });

  test("defaultTarget: joint ledger on screen wins for new rows; view-only ledger falls back to the saved default; invalid saved default -> Mine; editing keeps the ledger", () => {
    const base = { editing: false, ledger: SELF_OWNER, jointBudgets: [JOINT_OWNER], defaultTxnOwnerId: null };
    expect(defaultTarget({ ...base, ledger: JOINT_OWNER })).toBe("u3");
    expect(defaultTarget({ ...base, ledger: OTHER_OWNER })).toBeNull();
    expect(defaultTarget({ ...base, ledger: OTHER_OWNER, defaultTxnOwnerId: "u3" })).toBe("u3");
    expect(defaultTarget({ ...base, defaultTxnOwnerId: "u3" })).toBe("u3");
    expect(defaultTarget({ ...base, defaultTxnOwnerId: "gone" })).toBeNull();
    expect(defaultTarget({ ...base, ledger: undefined })).toBeNull();
    expect(defaultTarget({ ...base, editing: true, ledger: OTHER_OWNER, defaultTxnOwnerId: "u3" })).toBe("u2");
    expect(defaultTarget({ ...base, editing: true, defaultTxnOwnerId: "u3" })).toBeNull();
  });
});
