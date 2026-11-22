import { http, HttpResponse } from "msw";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { server } from "../../test/server";
import {
  NOTE_KEY, bootstrapNotes, bumpNote, ingestNotes, resetNotesBootstrapForTests, topNotes,
} from "./notes";

const read = () => JSON.parse(localStorage.getItem(NOTE_KEY) ?? "{}");

beforeEach(() => {
  localStorage.clear();
  resetNotesBootstrapForTests();
  vi.restoreAllMocks();
});

describe("notes", () => {
  it("bumpNote ignores 1-char and 61-char notes and counts repeats case-insensitively", () => {
    bumpNote("a");
    bumpNote("x".repeat(61));
    bumpNote("Coffee");
    bumpNote("coffee");
    expect(read()).toEqual({ coffee: { t: "coffee", n: 2 } });
  });

  it("ingestNotes uses max, so re-seeing a page never inflates counts", () => {
    const page = [{ description: "Lunch" }, { description: "Lunch" }, { description: null }];
    ingestNotes(page);
    ingestNotes(page);
    expect(read().lunch.n).toBe(2);
  });

  it("topNotes: prefix matches first, exact match excluded", () => {
    localStorage.setItem(NOTE_KEY, JSON.stringify({
      cof: { t: "cof", n: 3 }, "iced coffee": { t: "iced coffee", n: 9 }, coffee: { t: "coffee", n: 1 },
    }));
    expect(topNotes("cof").map((x) => x.text)).toEqual(["coffee", "iced coffee"]);
    expect(topNotes("coffee").map((x) => x.text)).toEqual(["iced coffee"]);
    expect(topNotes("").map((x) => x.text)).toEqual(["iced coffee", "cof", "coffee"]);
  });

  it("store trims to the 150 most used when it passes 180 keys", () => {
    const store: Record<string, { t: string; n: number }> = {};
    for (let i = 0; i < 180; i++) store[`note ${i}`] = { t: `note ${i}`, n: i + 1 };
    localStorage.setItem(NOTE_KEY, JSON.stringify(store));
    bumpNote("brand new");
    const after = read();
    expect(Object.keys(after)).toHaveLength(150);
    expect(after["note 179"]).toBeDefined();
    expect(after["note 0"]).toBeUndefined();
  });

  it("a localStorage that throws behaves as empty", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => { throw new Error("no"); });
    vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => { throw new Error("no"); });
    expect(() => bumpNote("Coffee")).not.toThrow();
    expect(() => ingestNotes([{ description: "Rent" }])).not.toThrow();
    expect(topNotes("")).toEqual([]);
  });

  it("bootstrapNotes fetches once; a failed bootstrap retries on the next call", async () => {
    let calls = 0;
    let fail = true;
    server.use(http.get("/api/transactions", () => {
      calls++;
      if (fail) return new HttpResponse(null, { status: 500 });
      return HttpResponse.json({ items: [{ description: "Rent" }], totalItems: 1, page: 0, pageSize: 100, canEdit: true });
    }));
    await bootstrapNotes();
    expect(calls).toBe(1);
    expect(topNotes("")).toEqual([]);
    fail = false;
    await bootstrapNotes();
    await bootstrapNotes();
    expect(calls).toBe(2);
    expect(topNotes("")).toEqual([{ text: "Rent", count: 1 }]);
  });
});
