import { BarChart3, Bug, CreditCard, Home, ListOrdered, LogOut, MoreHorizontal, PiggyBank, Settings, Sparkles, Target, Users, Wallet, Lock, type LucideIcon } from "lucide-react";
import { getCsrfToken } from "../api/client";

export interface NavItem {
  key: string;
  label: string;
  path: string;
  icon: LucideIcon;
}

export const PRIMARY_NAV: NavItem[] = [
  { key: "home", label: "Home", path: "/", icon: Home },
  { key: "activity", label: "Activity", path: "/activity", icon: ListOrdered },
  { key: "budgets", label: "Budgets", path: "/budgets", icon: Wallet },
  { key: "analyze", label: "Analyze", path: "/analyze", icon: BarChart3 },
  { key: "goals", label: "Goals", path: "/goals", icon: Target },
];

export const MORE_NAV: NavItem[] = [
  { key: "debts", label: "Debts", path: "/debts", icon: CreditCard },
  { key: "accounts", label: "Accounts", path: "/accounts", icon: PiggyBank },
  { key: "vault", label: "Vault", path: "/vault", icon: Lock },
  { key: "family", label: "Family", path: "/family", icon: Users },
];

/** Listed after a separator in the More menu, before Sign out. */
export const MORE_UTILITY_NAV: NavItem[] = [
  { key: "settings", label: "Settings", path: "/settings", icon: Settings },
  { key: "whats-new", label: "What's new", path: "/whats-new", icon: Sparkles },
  { key: "report-bug", label: "Report a bug", path: "/report-bug", icon: Bug },
];

export const SIGN_OUT = { key: "sign-out", label: "Sign out", icon: LogOut };

/** Phone bottom bar; the More entry opens a sheet listing Goals + MORE_NAV + utilities. */
export const PHONE_NAV: NavItem[] = [
  ...PRIMARY_NAV.slice(0, 4),
  { key: "more", label: "More", path: "", icon: MoreHorizontal },
];

export const PHONE_MORE_NAV: NavItem[] = [PRIMARY_NAV[4], ...MORE_NAV];

export const ALL_ROUTES: NavItem[] = [...PRIMARY_NAV, ...MORE_NAV, ...MORE_UTILITY_NAV];

const NO_MONTH_PREFIXES = ["/activity/recurring", "/budgets/categories", "/analyze", "/goals", "/debts", "/accounts", "/vault", "/family", "/settings", "/whats-new", "/report-bug"];

/** Recurring, the category board, Analyze, the balance pages (Goals, Debts, Accounts) and the account pages (Vault, Family, Settings, What's new, Report a bug) have no month scope, so the shell hides the month picker there. */
export function showsMonthPicker(pathname: string): boolean {
  return !NO_MONTH_PREFIXES.some((p) => pathname === p || pathname.startsWith(`${p}/`));
}

export const CLASSIC_HASH: Record<string, string> = {
  activity: "txns",
  budgets: "budgets",
  analyze: "reports",
  goals: "savings",
  debts: "debts",
  accounts: "accounts",
  vault: "vault",
  family: "family",
  settings: "settings",
  "whats-new": "changelog",
  "report-bug": "bugreport",
};

/** One-shot POST to the Identity logout endpoint with the antiforgery token as a form field. */
export async function signOut(): Promise<void> {
  const token = await getCsrfToken();
  const form = document.createElement("form");
  form.method = "post";
  form.action = "/Account/Logout";
  form.style.display = "none";
  for (const [name, value] of [
    ["__RequestVerificationToken", token],
    ["returnUrl", "/"],
  ]) {
    const input = document.createElement("input");
    input.type = "hidden";
    input.name = name;
    input.value = value;
    form.appendChild(input);
  }
  document.body.appendChild(form);
  form.submit();
}
