import { mkdtempSync, readdirSync, readFileSync, rmSync, statSync, writeFileSync } from "node:fs";
import { tmpdir } from "node:os";
import { dirname, join, relative } from "node:path";
import { fileURLToPath } from "node:url";
import ts from "typescript";
import { describe, expect, it } from "vitest";

// Copy rules (spec "Copy rules"): no em-dash asides and no praise/status personality in UI strings.
// Scans string literals, template text and JSX text in src/**/*.tsx (tests excluded). A string that is
// exactly "—" is allowed: it is the "no data" placeholder value.
const EM_DASH = "—";
const BANNED_PHRASES = /nicely done|watch it shrink|looks steady|on track/i;

const srcDir = dirname(fileURLToPath(import.meta.url));

function walk(dir: string): string[] {
  const out: string[] = [];
  for (const name of readdirSync(dir)) {
    const p = join(dir, name);
    if (statSync(p).isDirectory()) out.push(...walk(p));
    else if (p.endsWith(".tsx") && !p.endsWith(".test.tsx")) out.push(p);
  }
  return out;
}

function uiStrings(file: string): Array<{ text: string; line: number }> {
  const source = ts.createSourceFile(file, readFileSync(file, "utf8"), ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX);
  const found: Array<{ text: string; line: number }> = [];
  const visit = (node: ts.Node) => {
    if (
      ts.isStringLiteral(node) ||
      ts.isNoSubstitutionTemplateLiteral(node) ||
      ts.isTemplateHead(node) ||
      ts.isTemplateMiddle(node) ||
      ts.isTemplateTail(node) ||
      ts.isJsxText(node)
    ) {
      const text = node.text.trim();
      if (text) found.push({ text, line: source.getLineAndCharacterOfPosition(node.getStart()).line + 1 });
    }
    ts.forEachChild(node, visit);
  };
  visit(source);
  return found;
}

export function copyOffenders(files: string[]): string[] {
  const offenders: string[] = [];
  for (const f of files) {
    for (const { text, line } of uiStrings(f)) {
      const dash = text.includes(EM_DASH) && text !== EM_DASH;
      const phrase = BANNED_PHRASES.test(text);
      if (dash || phrase) offenders.push(`${relative(srcDir, f)}:${line}: ${JSON.stringify(text)}`);
    }
  }
  return offenders;
}

describe("UI copy rules", () => {
  it("scanner flags em-dash asides and phrases but allows the lone placeholder", () => {
    const dir = mkdtempSync(join(tmpdir(), "copy-"));
    const f = join(dir, "Fixture.tsx");
    writeFileSync(
      f,
      [
        `export const A = () => <p>Spent ${EM_DASH} nicely</p>;`,
        `export const B = () => <span>{"${EM_DASH}"}</span>;`,
        `export const C = (n: number) => \`\${n} on track\`;`,
        `export const D = () => <i title="Looks steady" />;`,
        `// a comment ${EM_DASH} is not UI copy`,
      ].join("\n"),
    );
    try {
      const hits = copyOffenders([f]).map((h) => h.split(":")[1]);
      expect(hits).toEqual(["1", "3", "4"]);
    } finally {
      rmSync(dir, { recursive: true, force: true });
    }
  });

  it("no em-dash asides or banned phrases in .tsx UI strings", () => {
    expect(copyOffenders(walk(srcDir))).toEqual([]);
  });
});
