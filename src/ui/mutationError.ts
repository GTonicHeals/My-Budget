import { ApiError } from "../api/client";

const GENERIC_MESSAGE = "Something went wrong. Please try again.";

/** Reports a failed mutation: silent on 401, ApiError text verbatim, anything else logged and generic. */
export function showMutationError(toast: { error(m: string): void }, err: unknown, what: string): void {
  if (err instanceof ApiError) {
    if (err.status === 401) return;
    toast.error(err.userMessage);
    return;
  }
  console.error(`Failed to ${what}`, err);
  toast.error(GENERIC_MESSAGE);
}
