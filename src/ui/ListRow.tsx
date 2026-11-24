import type { ReactNode } from "react";
import { Link } from "react-router";
import styles from "./ListRow.module.css";

export function Swatch({ color }: { color: string }) {
  return <span className={styles.swatch} style={{ background: color }} aria-hidden="true" />;
}

type Tone = "ink" | "muted" | "warn" | "over" | "pos";

export function ListRow({
  leading,
  title,
  secondary,
  trailing,
  trailingTone = "ink",
  progress,
  chevron,
  onClick,
  href,
  external,
  "aria-label": ariaLabel,
}: {
  leading?: ReactNode;
  title: ReactNode;
  secondary?: ReactNode;
  trailing?: ReactNode;
  trailingTone?: Tone;
  progress?: ReactNode;
  chevron?: boolean;
  onClick?: () => void;
  href?: string;
  /** href is a server page: render a plain anchor instead of a router Link. */
  external?: boolean;
  "aria-label"?: string;
}) {
  const interactive = !!(onClick || href);
  const main = (
    <>
      {leading ? <span className={styles.leading}>{leading}</span> : null}
      <span className={styles.body}>
        <span className={styles.title}>{title}</span>
        {secondary ? <span className={styles.secondary}>{secondary}</span> : null}
      </span>
      {trailing !== undefined && trailing !== null ? (
        <span className={`${styles.trailing} ${styles[trailingTone]} num`}>{trailing}</span>
      ) : null}
      {chevron ? (
        <svg className={styles.chevron} width="16" height="16" viewBox="0 0 16 16" aria-hidden="true">
          <path d="M6 3l5 5-5 5" fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="round" strokeLinejoin="round" />
        </svg>
      ) : null}
    </>
  );
  const cls = [styles.row, interactive ? styles.interactive : ""].filter(Boolean).join(" ");
  let line: ReactNode;
  if (href && external) {
    line = (
      <a href={href} className={cls} aria-label={ariaLabel}>
        {main}
      </a>
    );
  } else if (href) {
    line = (
      <Link to={href} className={cls} aria-label={ariaLabel}>
        {main}
      </Link>
    );
  } else if (onClick) {
    line = (
      <button type="button" className={cls} onClick={onClick} aria-label={ariaLabel}>
        {main}
      </button>
    );
  } else {
    line = (
      <div className={cls} aria-label={ariaLabel}>
        {main}
      </div>
    );
  }
  return (
    <div className={progress ? `${styles.item} ${styles.hasProgress}` : styles.item}>
      {line}
      {progress ? <div className={styles.progress}>{progress}</div> : null}
    </div>
  );
}
