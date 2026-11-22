import { useEffect } from "react";
import { useLocation, useNavigate } from "react-router";
import { legacyHashRoute } from "./legacyHash";

// Lands a legacy /app#view bookmark on the matching route. The target has no hash, so the fragment is cleared.
export function LegacyHashRedirect(): null {
  const { hash } = useLocation();
  const navigate = useNavigate();
  useEffect(() => {
    const route = legacyHashRoute(hash);
    if (route) navigate(route, { replace: true });
    // Once on load: later in-app hash changes are not legacy bookmarks.
  }, []);
  return null;
}
