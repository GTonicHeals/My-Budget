import { existsSync, readFileSync } from "node:fs";
import { dirname, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";

const root = resolve(dirname(fileURLToPath(import.meta.url)), "..");

// Without a declared icon browsers request /favicon.ico, which the server does not have: a console 404 on every load.
describe("favicon", () => {
  it("index.html declares a same-origin icon", () => {
    const html = readFileSync(resolve(root, "index.html"), "utf8");
    expect(html).toMatch(/<link rel="icon"[^>]+href="\/money\/favicon\.svg"/);
  });

  it("public/favicon.svg exists and has no external references", () => {
    const file = resolve(root, "public/favicon.svg");
    expect(existsSync(file)).toBe(true);
    expect(readFileSync(file, "utf8")).not.toMatch(/http(?!:\/\/www\.w3\.org\/2000\/svg)/);
  });

  it("is the allocation tile, with a dark-tab variant", () => {
    const svg = readFileSync(resolve(root, "public/favicon.svg"), "utf8");
    for (const d of [
      "M7 0h10v32H7a7 7 0 0 1-7-7V7a7 7 0 0 1 7-7z",
      "M19 0h6a7 7 0 0 1 7 7v10H19z",
      "M19 19h13v6a7 7 0 0 1-7 7h-6z",
    ]) expect(svg).toContain(d);
    expect(svg).toMatch(/@media \(prefers-color-scheme: dark\)/);
  });
});
