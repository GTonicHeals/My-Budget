import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "./client";
import type { NotificationFeed } from "./types";

/** The bell feed: refetched on focus and every minute so a partner's change shows up without a reload. */
export function useNotifications() {
  return useQuery({
    queryKey: ["notifications"],
    queryFn: () => api<NotificationFeed>("/notifications?take=50"),
    refetchInterval: 60_000,
    refetchOnWindowFocus: true,
  });
}

/** `ids` null marks everything read. */
export function useMarkNotificationsRead() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (ids: number[] | null) => api<void>("/notifications/read", { method: "POST", body: { ids } }),
    onSettled: () => qc.invalidateQueries({ queryKey: ["notifications"] }),
  });
}
