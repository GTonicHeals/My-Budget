import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "./client";
import type { VaultEntry, VaultInput } from "./types";

/** gcTime 0: decrypted secrets must not linger in the cache once the vault page unmounts. */
export function useVault() {
  return useQuery({ queryKey: ["vault"], queryFn: () => api<VaultEntry[]>("/vault"), gcTime: 0 });
}

export function useSaveVaultEntry() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: ({ id, input }: { id: number | null; input: VaultInput }) =>
      id === null
        ? api<void>("/vault", { method: "POST", body: input })
        : api<void>(`/vault/${id}`, { method: "PUT", body: input }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["vault"] }),
  });
}

export function useDeleteVaultEntry() {
  const qc = useQueryClient();
  return useMutation({
    mutationFn: (id: number) => api<void>(`/vault/${id}`, { method: "DELETE" }),
    onSuccess: () => qc.invalidateQueries({ queryKey: ["vault"] }),
  });
}
