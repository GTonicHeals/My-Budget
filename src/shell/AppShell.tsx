import { useState, type ReactNode } from "react";
import { Link, NavLink, useLocation, useNavigate, useSearchParams } from "react-router";
import * as DropdownMenu from "@radix-ui/react-dropdown-menu";
import * as Dialog from "@radix-ui/react-dialog";
import { ChevronDown, ChevronLeft, ChevronRight, Plus } from "lucide-react";
import { useMonth } from "./MonthContext";
import { useIsPhone } from "./useIsPhone";
import { NotificationBell } from "./NotificationBell";
import { extensions } from "./extensions";
import {
  MORE_NAV,
  MORE_UTILITY_NAV,
  PHONE_MORE_NAV,
  PHONE_NAV,
  PRIMARY_NAV,
  SIGN_OUT,
  showsMonthPicker,
  signOut,
  type NavItem,
} from "./nav";
import { BrandLogo } from "../ui/BrandLogo";
import { Button } from "../ui/Button";
import { LaunchCard } from "../features/whatsnew/LaunchCard";
import s from "./AppShell.module.css";

/** Opens the add sheet. On the Transactions tab it keeps the current owner, month and filters. */
function useOpenAdd(): () => void {
  const navigate = useNavigate();
  const { href } = useMonth();
  const { pathname } = useLocation();
  const [, setParams] = useSearchParams();
  return () => {
    if (pathname === "/activity") {
      setParams(
        (p) => {
          const next = new URLSearchParams(p);
          next.set("add", "1");
          return next;
        },
        { replace: true },
      );
    } else navigate(href("/activity?add=1"));
  };
}

const extraItems = extensions.flatMap((e) => e.navItems ?? []);

function MonthPicker({ short }: { short?: boolean }) {
  const { prev, next, label, year, month } = useMonth();
  const text = short
    ? new Date(year, month - 1, 1).toLocaleDateString("en-US", { month: "short", year: "numeric" })
    : label;
  return (
    <div className={s.month}>
      <button className={`${s.iconBtn} pm-tap`} onClick={prev} aria-label="Previous month"><ChevronLeft size={18} /></button>
      <span aria-live="polite">{text}</span>
      <button className={`${s.iconBtn} pm-tap`} onClick={next} aria-label="Next month"><ChevronRight size={18} /></button>
    </div>
  );
}

function DesktopShell({ children }: { children: ReactNode }) {
  const openAdd = useOpenAdd();
  const { href } = useMonth();
  const showMonth = showsMonthPicker(useLocation().pathname);
  return (
    <>
      <header className={s.top}>
        <Link to={href("/")} className={s.wordmark} aria-label="Budget"><BrandLogo size={26} /></Link>
        <nav className={s.tabs} aria-label="Primary">
          {[...PRIMARY_NAV, ...extraItems].map((n) => (
            <NavLink key={n.key} to={href(n.path)} end={n.path === "/"} className={s.tab}>{n.label}</NavLink>
          ))}
          <DropdownMenu.Root>
            <DropdownMenu.Trigger className={s.moreBtn}>More <ChevronDown size={14} style={{ verticalAlign: "middle" }} /></DropdownMenu.Trigger>
            <DropdownMenu.Portal>
              <DropdownMenu.Content className={s.menu} align="start" sideOffset={6}>
                {MORE_NAV.map((n) => (
                  <DropdownMenu.Item key={n.key} asChild><Link to={href(n.path)} className={s.item}>{n.label}</Link></DropdownMenu.Item>
                ))}
                <DropdownMenu.Separator className={s.sep} />
                {MORE_UTILITY_NAV.map((n) => (
                  <DropdownMenu.Item key={n.key} asChild><Link to={href(n.path)} className={s.item}>{n.label}</Link></DropdownMenu.Item>
                ))}
                <DropdownMenu.Item className={s.item} onSelect={() => signOut().catch((e) => console.error("Sign out failed", e))}>{SIGN_OUT.label}</DropdownMenu.Item>
              </DropdownMenu.Content>
            </DropdownMenu.Portal>
          </DropdownMenu.Root>
        </nav>
        {showMonth && <MonthPicker />}
        <NotificationBell />
        <Button variant="primary" size="md" icon={<Plus size={16} />} onClick={openAdd}>Add</Button>
      </header>
      <main className={s.main}>{children}</main>
    </>
  );
}

function PhoneShell({ children }: { children: ReactNode }) {
  const openAdd = useOpenAdd();
  const { href } = useMonth();
  const [sheet, setSheet] = useState(false);
  const sheetItems: NavItem[] = [...PHONE_MORE_NAV, ...MORE_UTILITY_NAV];
  const { pathname } = useLocation();
  const moreActive = sheetItems.some((i) => pathname === i.path || pathname.startsWith(`${i.path}/`));
  return (
    <>
      <header className={s.phoneTop}>
        <Link to={href("/")} className={s.wordmark} aria-label="Budget"><BrandLogo size={22} /></Link>
        <div className={s.phoneActions}>
          {showsMonthPicker(pathname) && <MonthPicker short />}
          <button type="button" className={`${s.iconBtn} pm-tap`} aria-label="Add transaction" onClick={openAdd}><Plus size={22} /></button>
          <NotificationBell />
        </div>
      </header>
      <main className={s.phoneMain}>{children}</main>
      <Dialog.Root open={sheet} onOpenChange={setSheet}>
      <nav className={s.bottom} aria-label="Primary">
        {PHONE_NAV.map((n) =>
          n.key === "more" ? (
            <Dialog.Trigger key={n.key} asChild>
              <button type="button" className={s.bTab} aria-current={moreActive ? "page" : undefined}><n.icon size={20} />{n.label}</button>
            </Dialog.Trigger>
          ) : (
            <NavLink key={n.key} to={href(n.path)} end={n.path === "/"} className={s.bTab}><n.icon size={20} />{n.label}</NavLink>
          ),
        )}
      </nav>
        <Dialog.Portal>
          <Dialog.Overlay className={s.overlay} />
          <Dialog.Content className={s.sheet} aria-describedby={undefined}>
            <Dialog.Title style={{ position: "absolute", width: 1, height: 1, overflow: "hidden" }}>More</Dialog.Title>
            {sheetItems.map((n) => (
              <Link key={n.key} to={href(n.path)} className={s.item} onClick={() => setSheet(false)}>{n.label}</Link>
            ))}
            <div className={s.sep} />
            <button className={s.item} onClick={() => signOut().catch((e) => console.error("Sign out failed", e))}>{SIGN_OUT.label}</button>
          </Dialog.Content>
        </Dialog.Portal>
      </Dialog.Root>
    </>
  );
}

export function AppShell({ children }: { children: ReactNode }) {
  const phone = useIsPhone();
  return (
    <>
      {phone ? <PhoneShell>{children}</PhoneShell> : <DesktopShell>{children}</DesktopShell>}
      <LaunchCard />
    </>
  );
}
