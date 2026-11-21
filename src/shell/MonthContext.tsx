import { createContext, useCallback, useContext, useMemo, type ReactNode } from "react";
import { useSearchParams } from "react-router";

interface MonthValue {
  year: number;
  month: number;
  setMonth(y: number, m: number): void;
  prev(): void;
  next(): void;
  label: string;
  /** Append the current ?m= to an in-app path so navigation keeps the selected month. */
  href(path: string): string;
}

const MonthContext = createContext<MonthValue | null>(null);

function parse(raw: string | null): { year: number; month: number } {
  const m = raw ? /^(\d{4})-(0[1-9]|1[0-2])$/.exec(raw) : null;
  if (m) return { year: Number(m[1]), month: Number(m[2]) };
  const now = new Date();
  return { year: now.getFullYear(), month: now.getMonth() + 1 };
}

const fmt = (y: number, m: number) => `${y}-${String(m).padStart(2, "0")}`;

export function MonthProvider({ children }: { children: ReactNode }) {
  const [params, setParams] = useSearchParams();
  const { year, month } = parse(params.get("m"));

  const setMonth = useCallback(
    (y: number, m: number) => {
      const d = new Date(y, m - 1, 1); // normalises overflow (month 0 / 13)
      setParams(
        (p) => {
          const next = new URLSearchParams(p);
          next.set("m", fmt(d.getFullYear(), d.getMonth() + 1));
          return next;
        },
        { replace: true },
      );
    },
    [setParams],
  );

  const value = useMemo<MonthValue>(
    () => ({
      year,
      month,
      setMonth,
      prev: () => setMonth(year, month - 1),
      next: () => setMonth(year, month + 1),
      href: (path: string) => `${path}${path.includes("?") ? "&" : "?"}m=${fmt(year, month)}`,
      label: new Date(year, month - 1, 1).toLocaleDateString("en-US", { month: "long", year: "numeric" }),
    }),
    [year, month, setMonth],
  );

  return <MonthContext.Provider value={value}>{children}</MonthContext.Provider>;
}

export function useMonth(): MonthValue {
  const v = useContext(MonthContext);
  if (!v) throw new Error("useMonth must be used within MonthProvider");
  return v;
}
