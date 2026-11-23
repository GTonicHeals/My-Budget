import { useRef, useState } from "react";
import { Bell } from "lucide-react";
import { useMarkNotificationsRead, useNotifications } from "../api/notificationQueries";
import { Sheet } from "../ui/Sheet";
import { useToast } from "../ui/Toast";
import { showMutationError } from "../ui/mutationError";
import s from "./NotificationBell.module.css";

/** "just now", "5 min ago", "3 h ago", "2 d ago", then a short date. The server sends UTC. */
function relativeTime(iso: string, now = Date.now()): string {
  const t = new Date(/[zZ]|[+-]\d\d:?\d\d$/.test(iso) ? iso : `${iso}Z`).getTime();
  const mins = Math.max(0, Math.floor((now - t) / 60_000));
  if (mins < 1) return "just now";
  if (mins < 60) return `${mins} min ago`;
  const hours = Math.floor(mins / 60);
  if (hours < 24) return `${hours} h ago`;
  const days = Math.floor(hours / 24);
  if (days < 7) return `${days} d ago`;
  return new Date(t).toLocaleDateString("en-US", { month: "short", day: "numeric" });
}

export function NotificationBell() {
  const [open, setOpen] = useState(false);
  const feed = useNotifications();
  const markRead = useMarkNotificationsRead();
  const toast = useToast();
  const saving = useRef(false);
  const unread = feed.data?.unread ?? 0;
  const items = feed.data?.items ?? [];

  async function markAll() {
    if (saving.current) return;
    saving.current = true;
    try {
      await markRead.mutateAsync(null);
    } catch (err) {
      showMutationError(toast, err, "mark notifications read");
    } finally {
      saving.current = false;
    }
  }

  return (
    <>
      <button
        type="button"
        className={`${s.bell} pm-tap`}
        aria-label={unread > 0 ? `Notifications, ${unread} unread` : "Notifications"}
        onClick={() => setOpen(true)}
      >
        <Bell size={18} aria-hidden="true" />
        {unread > 0 && <span className={s.badge} aria-hidden="true">{unread > 9 ? "9+" : unread}</span>}
      </button>
      <Sheet open={open} onClose={() => setOpen(false)} title="Notifications">
        <div className={s.toolbar}>
          <button type="button" className={s.markAll} disabled={unread === 0 || markRead.isPending} onClick={markAll}>
            Mark all read
          </button>
        </div>
        {items.length === 0 ? (
          <p className={s.empty}>Nothing new. When your partner changes the plan, it shows up here.</p>
        ) : (
          <ul className={s.list}>
            {items.map((n) => (
              <li key={n.id} className={`${s.row} ${n.read ? "" : s.unread}`}>
                <span className={s.text}>{n.text}</span>
                <time className={s.when} dateTime={n.createdAt}>{relativeTime(n.createdAt)}</time>
              </li>
            ))}
          </ul>
        )}
      </Sheet>
    </>
  );
}
