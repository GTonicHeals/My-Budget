import { Search, X } from "lucide-react";
import { useSearchParams } from "react-router";
import field from "./Field.module.css";
import styles from "./SearchField.module.css";

/** The page's `?q=` search; writes replace history and drop the param when empty. */
export function usePageQuery(): [q: string, setQ: (v: string) => void] {
  const [params, setParams] = useSearchParams();
  const q = params.get("q") ?? "";
  function setQ(value: string) {
    setParams(
      (p) => {
        const next = new URLSearchParams(p);
        if (value) next.set("q", value);
        else next.delete("q");
        return next;
      },
      { replace: true },
    );
  }
  return [q, setQ];
}

interface Props {
  label: string;
  value: string;
  onChange(v: string): void;
  className?: string;
}

export function SearchField({ label, value, onChange, className }: Props) {
  return (
    <div className={className ? `${styles.search} ${className}` : styles.search}>
      <Search size={16} aria-hidden="true" className={styles.searchIcon} />
      <input
        type="search"
        className={`${field.control} ${styles.searchInput}`}
        aria-label={label}
        placeholder={label}
        value={value}
        onChange={(e) => onChange(e.target.value)}
      />
      {value && (
        <button type="button" className={styles.searchClear} aria-label="Clear search" onClick={() => onChange("")}>
          <X size={16} aria-hidden="true" />
        </button>
      )}
    </div>
  );
}
