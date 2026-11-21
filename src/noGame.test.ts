import { readdirSync, readFileSync, existsSync, statSync } from "node:fs";
import { dirname, join, relative, resolve } from "node:path";
import { fileURLToPath } from "node:url";
import { describe, expect, it } from "vitest";

// The finance SPA must never contain game vocabulary, in source or in the built bundle.
const BANNED =
  /pok[eé]|pikachu|pokeball|encounter|\bcatch\b|sprite|\bgym\b|\braid\b|trainer|mascot|evolv|shiny|legendary|berry|\branch|poffin|wishing star|\/api\/(catch|pokedex|battle|raids|tower|ranch|events|mail|friends|trades)/gi;

// Narrowly scoped exceptions, stripped from the text before matching. Add a comment per entry.
const ALLOW: RegExp[] = [
  // Wire values of the server's ThemeChoice enum (PokeDaylight|PokeMidnight); the API contract
  // requires them verbatim, so the SPA must name them to map/post the user's saved theme.
  /\bPoke(Daylight|Midnight)\b/g,
];

// JavaScript's `catch` keyword / Promise.catch is not the game verb; blank it out first.
const JS_CATCH = /\}\s*catch\b|\.catch\b|\bcatch\s*[({]/gi;

const here = dirname(fileURLToPath(import.meta.url));
const srcDir = here;
const bundleDir = resolve(here, "../../Personal Manager/wwwroot/money");
const self = fileURLToPath(import.meta.url);

function walk(dir: string, exts?: string[]): string[] {
  const out: string[] = [];
  for (const name of readdirSync(dir)) {
    const p = join(dir, name);
    if (statSync(p).isDirectory()) out.push(...walk(p, exts));
    else if (!exts || exts.some((e) => p.endsWith(e))) out.push(p);
  }
  return out;
}

function hits(files: string[]): string[] {
  const found: string[] = [];
  for (const f of files) {
    if (resolve(f) === resolve(self)) continue;
    let text = readFileSync(f, "utf8").replace(JS_CATCH, " ");
    for (const a of ALLOW) text = text.replace(a, " ");
    for (const m of text.matchAll(BANNED)) {
      found.push(`${relative(srcDir, f)}: "${m[0]}"`);
    }
  }
  return found;
}

describe("no game terms", () => {
  it("source tree is free of game vocabulary", () => {
    expect(hits(walk(srcDir))).toEqual([]);
  });

  it("built bundle (if present) is free of game vocabulary", () => {
    if (!existsSync(bundleDir)) {
      // CI sets REQUIRE_BUNDLE=1 after building, so a missing bundle there is a failure, not a skip.
      if (process.env.REQUIRE_BUNDLE === "1") {
        throw new Error(`REQUIRE_BUNDLE=1 but no built bundle at ${bundleDir}; run npm run build first.`);
      }
      return;
    }
    expect(hits(walk(bundleDir, [".js", ".css", ".html"]))).toEqual([]);
  });
});
