import type { CSSProperties } from "react";
import s from "./BrandLogo.module.css";

/** The Budget logo: the allocation tile (ink, clay, green shares) + "budget." in Jost. Token-coloured, so it follows the theme.
 *  Decorative: give the surrounding link or heading the accessible name ("Budget"). */
export function BrandLogo({ size = 26 }: { size?: number }) {
  return (
    <span className={s.logo} style={{ "--logo-size": `${size}px` } as CSSProperties}>
      <svg className={s.tile} width={size} height={size} viewBox="0 0 32 32" aria-hidden="true" focusable="false">
        <path d="M7 0h10v32H7a7 7 0 0 1-7-7V7a7 7 0 0 1 7-7z" fill="var(--ink)" />
        <path d="M19 0h6a7 7 0 0 1 7 7v10H19z" fill="var(--cat-1)" />
        <path d="M19 19h13v6a7 7 0 0 1-7 7h-6z" fill="var(--pos)" />
      </svg>
      <span className={s.word}>
        budget<span className={s.stop}>.</span>
      </span>
    </span>
  );
}
