export const OTHER_COLOR = "var(--series-other)";

/** Ten fallback hues (defined in tokens.css) for categories without a valid colour. */
export const FALLBACK_PALETTE: readonly string[] = Array.from({ length: 10 }, (_, i) => `var(--cat-${i + 1})`);

const HEX = /^#[0-9a-f]{6}$/i;

/** A category's colour by identity: its own hex, else a stable fallback by id (never by spend rank). */
export function categoryColor(categoryId: number, colorHex: string | null | undefined): string {
  if (colorHex && HEX.test(colorHex)) return colorHex;
  return FALLBACK_PALETTE[Math.abs(categoryId) % FALLBACK_PALETTE.length];
}
