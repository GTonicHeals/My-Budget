import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "./client";
import type { SettingsState, ThemeChoice } from "./types";
import { isBudgetFamily, themeMode } from "../theme/theme";

export function useSettings() {
  return useQuery({ queryKey: ["settings"], queryFn: () => api<SettingsState>("/settings") });
}

export function useSetTheme() {
  const queryClient = useQueryClient();
  return useMutation({
    mutationFn: (theme: ThemeChoice) => api<void>("/settings/theme", { method: "POST", body: { theme } }),
    onSuccess: async (_data, theme) => {
      if (isBudgetFamily(theme)) {
        document.documentElement.dataset.theme = themeMode(theme);
        await queryClient.invalidateQueries({ queryKey: ["settings"] });
      } else {
        // Non-Budget themes live in the /app SPA.
        window.location.assign("/app");
      }
    },
  });
}
