import { useEffect, useRef, useState } from "react";
import field from "../../ui/Field.module.css";
import styles from "./NoteInput.module.css";
import { bootstrapNotes, topNotes } from "./notes";

interface Props {
  id: string;
  value: string;
  onChange: (v: string) => void;
  onSuggestionsOpenChange?: (open: boolean) => void;
}

export function NoteInput({ id, value, onChange, onSuggestionsOpenChange }: Props) {
  const [focused, setFocused] = useState(false);
  const [active, setActive] = useState(-1);
  const [, setTick] = useState(0); // re-read the store after the bootstrap lands
  const blurTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined);
  const listId = `${id}-suggestions`;

  const items = focused ? topNotes(value, value.trim() ? 6 : 3) : [];
  const open = items.length > 0;

  const lastReported = useRef(false);
  useEffect(() => {
    if (lastReported.current !== open) {
      lastReported.current = open;
      onSuggestionsOpenChange?.(open);
    }
  }, [open, onSuggestionsOpenChange]);

  useEffect(() => () => clearTimeout(blurTimer.current), []);

  function pick(text: string) {
    onChange(text);
    setFocused(false);
    setActive(-1);
  }

  function onKeyDown(e: React.KeyboardEvent<HTMLInputElement>) {
    if (e.key === "ArrowDown") {
      e.preventDefault();
      if (!focused) setFocused(true);
      else if (items.length) setActive((a) => (a + 1) % items.length);
    } else if (e.key === "ArrowUp") {
      if (!open) return;
      e.preventDefault();
      setActive((a) => (a <= 0 ? items.length - 1 : a - 1));
    } else if (e.key === "Enter") {
      if (open && active >= 0 && items[active]) {
        e.preventDefault();
        pick(items[active].text);
      }
    } else if (e.key === "Escape") {
      if (open) {
        setFocused(false);
        setActive(-1);
      }
    }
  }

  return (
    <div className={styles.wrap}>
      <input
        id={id}
        className={field.control}
        role="combobox"
        aria-autocomplete="list"
        aria-expanded={open}
        aria-controls={listId}
        aria-activedescendant={open && active >= 0 ? `${id}-opt-${active}` : undefined}
        placeholder="e.g. Trader Joe's"
        autoComplete="off"
        spellCheck={false}
        maxLength={120}
        value={value}
        onChange={(e) => {
          onChange(e.target.value);
          setFocused(true);
          setActive(-1);
        }}
        onFocus={() => {
          clearTimeout(blurTimer.current);
          setFocused(true);
          void bootstrapNotes().then(() => setTick((t) => t + 1));
        }}
        onBlur={() => {
          blurTimer.current = setTimeout(() => setFocused(false), 120);
        }}
        onKeyDown={onKeyDown}
      />
      {open && (
        <ul id={listId} role="listbox" aria-label="Recent notes" className={styles.list}>
          {items.map((n, i) => (
            <li
              key={n.text}
              id={`${id}-opt-${i}`}
              role="option"
              aria-selected={i === active}
              className={`${styles.option} ${i === active ? styles.active : ""}`}
              onMouseDown={(e) => {
                e.preventDefault();
                pick(n.text);
              }}
            >
              <span>{n.text}</span>
              <span className={styles.count}>{` ×${n.count}`}</span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
