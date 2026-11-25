import type { ComponentProps, ReactNode } from "react";
import styles from "./Button.module.css";

/** Includes `ref` (React 19 passes it through `rest` to the <button>). */
type ButtonProps = ComponentProps<"button"> & {
  variant?: "primary" | "secondary" | "ghost" | "danger";
  size?: "md" | "sm";
  icon?: ReactNode;
};

export function Button({ variant = "primary", size = "md", icon, type = "button", className, children, ...rest }: ButtonProps) {
  const cls = [styles.btn, styles[variant], styles[size], className].filter(Boolean).join(" ");
  return (
    <button type={type} className={cls} {...rest}>
      {icon ? <span className={styles.icon} aria-hidden="true">{icon}</span> : null}
      {children}
    </button>
  );
}
