import { api } from "../../api/client";
import type { TransactionPage } from "../../api/types";

// Frequency-ranked note autocomplete. Same storage key/shape as the legacy /app SPA so notes carry over.
export const NOTE_KEY = "pm-note-freq";

type NoteStore = Record<string, { t: string; n: number }>;

function load(): NoteStore {
  try {
    const parsed = JSON.parse(localStorage.getItem(NOTE_KEY) ?? "null");
    return parsed && typeof parsed === "object" ? (parsed as NoteStore) : {};
  } catch {
    return {};
  }
}

function save(map: NoteStore): void {
  let out = map;
  const keys = Object.keys(map);
  if (keys.length > 180) {
    keys.sort((a, b) => map[b].n - map[a].n);
    out = {};
    for (const k of keys.slice(0, 150)) out[k] = map[k];
  }
  try {
    localStorage.setItem(NOTE_KEY, JSON.stringify(out));
  } catch {
    /* quota or private mode: ignore */
  }
}

export function bumpNote(text: string): void {
  const t = text.trim();
  if (t.length < 2 || t.length > 60) return;
  const map = load();
  const key = t.toLowerCase();
  if (map[key]) {
    map[key].n++;
    map[key].t = t;
  } else {
    map[key] = { t, n: 1 };
  }
  save(map);
}

export function ingestNotes(items: Array<{ description: string | null }>): void {
  if (!items.length) return;
  const map = load();
  const batch: NoteStore = {};
  for (const item of items) {
    const d = (item.description ?? "").trim();
    if (d.length < 2 || d.length > 60) continue;
    const k = d.toLowerCase();
    if (batch[k]) batch[k].n++;
    else batch[k] = { t: d, n: 1 };
  }
  let changed = false;
  for (const k of Object.keys(batch)) {
    const seen = batch[k];
    if (!map[k]) {
      map[k] = seen;
      changed = true;
    } else if (seen.n > map[k].n) {
      map[k].n = seen.n;
      map[k].t = seen.t;
      changed = true;
    }
  }
  if (changed) save(map);
}

let bootstrapped = false;

export function resetNotesBootstrapForTests(): void {
  bootstrapped = false;
}

export async function bootstrapNotes(): Promise<void> {
  if (bootstrapped) return;
  bootstrapped = true;
  try {
    const page = await api<TransactionPage>("/transactions?page=0&pageSize=100&sort=Date&dir=desc");
    ingestNotes(page.items);
  } catch {
    bootstrapped = false;
  }
}

export function topNotes(query: string, limit = 6): Array<{ text: string; count: number }> {
  const map = load();
  let arr = Object.keys(map).map((k) => ({ k, text: map[k].t, count: map[k].n }));
  const q = query.trim().toLowerCase();
  if (q) {
    arr = arr.filter((x) => x.k.includes(q) && x.k !== q);
    arr.sort((a, b) => {
      const ap = a.k.startsWith(q) ? 0 : 1;
      const bp = b.k.startsWith(q) ? 0 : 1;
      return ap !== bp ? ap - bp : b.count - a.count;
    });
  } else {
    arr.sort((a, b) => b.count - a.count);
  }
  return arr.slice(0, limit).map(({ text, count }) => ({ text, count }));
}
