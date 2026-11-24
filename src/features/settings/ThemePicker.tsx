import { useState } from "react";
import { useSetTheme, useSettings } from "../../api/queries";
import type { ThemeChoice } from "../../api/types";
import { ListRow } from "../../ui/ListRow";
import { showMutationError } from "../../ui/mutationError";
import { Segmented } from "../../ui/Segmented";
import { Sheet } from "../../ui/Sheet";
import { useToast } from "../../ui/Toast";
import styles from "./ThemePicker.module.css";

const MODES: { value: ThemeChoice; label: string }[] = [
  { value: "BudgetLight", label: "Light" },
  { value: "BudgetDark", label: "Dark" },
];

const CLASSIC: { choice: ThemeChoice; name: string }[] = [
  { choice: "PokeDaylight", name: "Daytime" },
  { choice: "PokeMidnight", name: "Midnight" },
];

/** Rows for the Appearance group: Light | Dark, plus a row opening the classic-app chooser. */
export function ThemePicker() {
  const settings = useSettings();
  const setTheme = useSetTheme();
  const toast = useToast();
  const [classicOpen, setClassicOpen] = useState(false);
  const current = settings.data?.theme;

  /** Saves the choice; resolves true when it is (or already was) the saved theme. */
  async function pick(choice: ThemeChoice): Promise<boolean> {
    if (choice === current) return true;
    if (setTheme.isPending) return false;
    try {
      await setTheme.mutateAsync(choice);
      return true;
    } catch (err) {
      showMutationError(toast, err, "save the theme");
      return false;
    }
  }

  async function pickClassic(choice: ThemeChoice) {
    if (await pick(choice)) setClassicOpen(false);
  }

  return (
    <>
      <div className={styles.seg}>
        <Segmented label="Appearance" fullWidth options={MODES} value={current ?? "BudgetLight"} onChange={(v) => void pick(v)} />
      </div>
      <ListRow title="Switch to classic app" chevron onClick={() => setClassicOpen(true)} />
      <Sheet open={classicOpen} onClose={() => setClassicOpen(false)} title="Classic app">
        <div className={styles.choices}>
          {CLASSIC.map((c) => (
            <ListRow key={c.choice} title={c.name} chevron onClick={() => void pickClassic(c.choice)} />
          ))}
        </div>
      </Sheet>
    </>
  );
}
