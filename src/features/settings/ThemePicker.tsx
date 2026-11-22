import { Check, Moon, Sun } from "lucide-react";
import { useSetTheme, useSettings } from "../../api/queries";
import type { ThemeChoice } from "../../api/types";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import styles from "./ThemePicker.module.css";

export const THEME_TILES: { group: string; sub: string; tiles: { choice: ThemeChoice; name: string; desc: string }[] }[] = [
  { group: "Budget", sub: "clean · professional", tiles: [
    { choice: "BudgetLight", name: "Budget · Light", desc: "Clean & professional" },
    { choice: "BudgetDark", name: "Budget · Dark", desc: "Refined after dark" } ] },
  { group: "Classic app", sub: "playful · opens the classic app", tiles: [
    { choice: "PokeDaylight", name: "Daytime", desc: "Bright morning sky" },
    { choice: "PokeMidnight", name: "Midnight", desc: "Calm starry night" } ] },
];

const isDark = (c: ThemeChoice) => c === "BudgetDark" || c === "PokeMidnight";

export function ThemePicker() {
  const settings = useSettings();
  const setTheme = useSetTheme();
  const toast = useToast();
  const current = settings.data?.theme;

  async function pick(choice: ThemeChoice) {
    if (choice === current || setTheme.isPending) return;
    try {
      await setTheme.mutateAsync(choice);
    } catch (err) {
      showMutationError(toast, err, "save the theme");
    }
  }

  return (
    <div className={styles.picker}>
      {THEME_TILES.map((g) => (
        <div key={g.group} className={styles.section}>
          <div className={styles.label}>
            <strong>{g.group}</strong> <span className={styles.sub}>{g.sub}</span>
          </div>
          <div role="group" aria-label={g.group} className={styles.tiles}>
            {g.tiles.map((t) => {
              const pressed = t.choice === current;
              const dark = isDark(t.choice);
              const classic = !t.choice.startsWith("Budget");
              return (
                <button
                  key={t.choice}
                  type="button"
                  className={styles.tile}
                  aria-pressed={pressed}
                  disabled={setTheme.isPending}
                  onClick={() => void pick(t.choice)}
                >
                  <span className={styles.swatch} style={{ background: dark ? "#0b0b0b" : "#ffffff" }} aria-hidden="true">
                    {classic ? (
                      dark ? <Moon size={16} color="#f4f4f2" /> : <Sun size={16} color="#111" />
                    ) : (
                      <span className={styles.bar} style={{ background: dark ? "#f4f4f2" : "#111" }} />
                    )}
                  </span>
                  <span className={styles.text}>
                    <span className={styles.name}>{t.name}</span>
                    <span className={styles.desc}>{t.desc}</span>
                    {classic && <span className={styles.desc}>Opens the classic app</span>}
                  </span>
                  {pressed && <Check size={18} aria-hidden="true" className={styles.check} />}
                </button>
              );
            })}
          </div>
        </div>
      ))}
      <p className={styles.note}>
        Pick the clean Budget look here, or switch to the playful classic app. Your choice is saved to your account and
        synced across your devices.
      </p>
    </div>
  );
}
