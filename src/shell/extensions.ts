import type { ComponentType } from "react";
import type { NavItem } from "./nav";

export interface ShellExtension {
  navItems?: NavItem[];
  homeSlots?: ComponentType[];
}

export const extensions: ShellExtension[] = [];
