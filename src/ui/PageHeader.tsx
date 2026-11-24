import type { ReactNode } from "react";
import styles from "./PageHeader.module.css";

export function PageHeader({ title, action, children }: { title: string; action?: ReactNode; children?: ReactNode }) {
  return (
    <header className={styles.header}>
      <div className={styles.top}>
        <h1 className={styles.title}>{title}</h1>
        {action ? <div className={styles.action}>{action}</div> : null}
      </div>
      {children ? <div className={styles.controls}>{children}</div> : null}
    </header>
  );
}
