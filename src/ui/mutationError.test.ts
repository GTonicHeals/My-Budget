import { afterEach, describe, expect, it, vi } from "vitest";
import { ApiError } from "../api/client";
import { showMutationError } from "./mutationError";

describe("showMutationError", () => {
  afterEach(() => vi.restoreAllMocks());

  it("shows an ApiError message verbatim", () => {
    const toast = { error: vi.fn() };
    showMutationError(toast, new ApiError(400, "Nope"), "save goal");
    expect(toast.error).toHaveBeenCalledWith("Nope");
  });
  it("stays silent on 401", () => {
    const toast = { error: vi.fn() };
    showMutationError(toast, new ApiError(401, ""), "save goal");
    expect(toast.error).not.toHaveBeenCalled();
  });
  it("logs and shows a generic message otherwise", () => {
    const spy = vi.spyOn(console, "error").mockImplementation(() => {});
    const toast = { error: vi.fn() };
    const err = new Error("boom");
    showMutationError(toast, err, "save goal");
    expect(spy).toHaveBeenCalledWith("Failed to save goal", err);
    expect(toast.error).toHaveBeenCalledWith("Something went wrong. Please try again.");
  });
});
