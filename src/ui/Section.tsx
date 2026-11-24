import type { ReactNode } from "react";
import styles from "./Section.module.css";

export function Section({
  title,
  action,
  count,
  children,
  "aria-label": ariaLabel,
}: {
  title?: string;
  action?: ReactNode;
  count?: number;
  children: ReactNode;
  "aria-label"?: string;
}) {
  return (
    <section className={styles.section} aria-label={ariaLabel}>
      {title || action ? (
        <div className={styles.head}>
          {title ? (
            <h2 className={styles.title}>
              {title}
              {count !== undefined ? <span className={`${styles.count} num`}>{count}</span> : null}
            </h2>
          ) : (
            <span />
          )}
          {action ? <div className={styles.action}>{action}</div> : null}
        </div>
      ) : null}
      {children}
    </section>
  );
}
