const GENERIC_MESSAGE = "Something went wrong. Please try again.";

export class ApiError extends Error {
  status: number;
  userMessage: string;

  constructor(status: number, userMessage: string) {
    super(userMessage || `Request failed (${status}).`);
    this.name = "ApiError";
    this.status = status;
    this.userMessage = userMessage;
  }
}

/** A 401 means the login redirect is already in flight: render as still loading, not as an error. */
export function isAuthRedirect(error: unknown): boolean {
  return error instanceof ApiError && error.status === 401;
}

export function redirectToLogin(): void {
  const returnUrl = window.location.pathname + window.location.search;
  window.location.assign("/Account/Login?ReturnUrl=" + encodeURIComponent(returnUrl));
}

let csrfToken: string | undefined;

export async function getCsrfToken(): Promise<string> {
  if (csrfToken) return csrfToken;
  const res = await fetch("/api/antiforgery/token", { credentials: "same-origin" });
  if (res.status === 401) {
    redirectToLogin();
    throw new ApiError(401, "");
  }
  if (!res.ok) throw new ApiError(res.status, GENERIC_MESSAGE);
  csrfToken = ((await res.json()) as { token: string }).token;
  return csrfToken;
}

// 400 and 409 bodies are ProblemDetails (detail ?? title) or a bare JSON string: shown verbatim.
// Anything else is logged and replaced with a generic message.
async function errorMessage(res: Response): Promise<string> {
  let payload: unknown;
  try {
    payload = await res.json();
  } catch {
    /* non-JSON body */
  }
  if (res.status === 400 || res.status === 409) {
    if (typeof payload === "string" && payload) return payload;
    if (payload && typeof payload === "object") {
      const p = payload as { detail?: unknown; title?: unknown };
      const text = p.detail || p.title;
      if (typeof text === "string" && text) return text;
    }
  }
  console.error(`API request failed (${res.status})`, payload);
  return GENERIC_MESSAGE;
}

/** The browser's IANA time zone; the server saves it so its month boundaries follow the user. */
function browserTimeZone(): string | undefined {
  try {
    return Intl.DateTimeFormat().resolvedOptions().timeZone || undefined;
  } catch {
    return undefined;
  }
}

export async function api<T>(
  path: string,
  opts: { method?: "GET" | "POST" | "PUT" | "DELETE"; body?: unknown } = {},
): Promise<T> {
  const method = opts.method ?? "GET";
  const headers: Record<string, string> = { Accept: "application/json" };
  const timeZone = browserTimeZone();
  if (timeZone) headers["X-Time-Zone"] = timeZone;
  const init: RequestInit = { method, credentials: "same-origin", headers };
  if (opts.body !== undefined) {
    headers["Content-Type"] = "application/json";
    init.body = JSON.stringify(opts.body);
  }
  // Every mutation carries the antiforgery token, including bodyless DELETE/POST.
  if (method !== "GET") headers["X-CSRF-TOKEN"] = await getCsrfToken();

  const res = await fetch("/api" + path, init);
  if (res.status === 401) {
    redirectToLogin();
    throw new ApiError(401, "");
  }
  if (!res.ok) throw new ApiError(res.status, await errorMessage(res));
  if (res.status === 204) return undefined as T;
  const text = await res.text();
  return (text ? JSON.parse(text) : undefined) as T;
}
