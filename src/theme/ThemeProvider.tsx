import { useEffect, type ReactNode } from "react";
import { useSettings } from "../api/queries";
import { readThemeCookie, themeMode } from "./theme";

function apply(mode: "light" | "dark") {
  const el = document.documentElement;
  el.dataset.theme = mode;
}

export function ThemeProvider({ children }: { children: ReactNode }) {
  const { data } = useSettings();
  document.documentElement.dataset.app = "money";
  const choice = data?.theme ?? readThemeCookie();
  const mode = choice ? themeMode(choice) : null;

  // Cookie value paints before settings arrive; useLayoutEffect-free but synchronous on first render.
  if (mode && document.documentElement.dataset.theme !== mode) apply(mode);
  useEffect(() => {
    if (mode) apply(mode);
  }, [mode]);

  return <>{children}</>;
}
