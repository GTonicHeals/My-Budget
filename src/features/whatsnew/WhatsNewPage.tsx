import { ChevronDown } from "lucide-react";
import { useState } from "react";
import { isAuthRedirect } from "../../api/client";
import { useChangelog } from "../../api/supportQueries";
import field from "../../ui/Field.module.css";
import { FILTERS, KIND_LABEL, financeReleases, hasFinance, releaseWhen, type KindFilter } from "./whatsNew";
import styles from "./WhatsNewPage.module.css";

const TONE = { Added: styles.toneNew, Changed: styles.toneChanged, Fixed: styles.toneFixed, Removed: styles.toneRemoved } as const;

export function WhatsNewPage() {
  const q = useChangelog();
  const [filter, setFilter] = useState<KindFilter>("");
  const [open, setOpen] = useState<Set<string>>(new Set());

  const data = q.data;
  const failed = q.isError && !isAuthRedirect(q.error) && !data;
  const releases = data ? financeReleases(data, filter) : [];

  function toggle(key: string) {
    setOpen((prev) => {
      const next = new Set(prev);
      if (!next.delete(key)) next.add(key);
      return next;
    });
  }

  return (
    <div className={styles.page}>
      <h1 className={styles.heading}>What's new</h1>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load what's new.</p>
          <button type="button" className={styles.retry} onClick={() => void q.refetch()}>
            Retry
          </button>
        </div>
      ) : !data ? (
        <div className={styles.column} aria-busy="true">
          <div className={styles.skeleton} aria-hidden="true" />
          <div className={styles.skeleton} aria-hidden="true" />
        </div>
      ) : (
        <div className={styles.column}>
          <div className={styles.bar}>
            <span className={styles.muted}>Version {data.currentVersion}</span>
            <div className={field.seg} role="group" aria-label="Filter changes">
              {FILTERS.map((f) => (
                <button
                  key={f.label}
                  type="button"
                  className={`${field.segBtn} ${filter === f.value ? field.segOn : ""}`}
                  aria-pressed={filter === f.value}
                  onClick={() => {
                    setFilter(f.value);
                    setOpen(new Set());
                  }}
                >
                  {f.label}
                </button>
              ))}
            </div>
          </div>
          {!hasFinance(data) ? (
            <p className={styles.empty}>Nothing new yet.</p>
          ) : releases.length === 0 ? (
            <p className={styles.empty}>Nothing to show for this filter.</p>
          ) : (
            releases.map((r) => (
              <section key={r.version} className={styles.card} aria-label={r.version}>
                <div className={styles.releaseHead}>
                  <span className={styles.pill}>{r.version}</span>
                  <span className={styles.when}>
                    {r.isUnreleased && <span className={styles.dot} aria-hidden="true" />}
                    {releaseWhen(r)}
                  </span>
                </div>
                <ul className={styles.list}>
                  {r.changes.map((c, i) => {
                    const key = `${r.version}:${i}`;
                    const detail = c.detail?.trim() ? c.detail : null;
                    const isOpen = open.has(key);
                    return (
                      <li key={key} className={styles.item}>
                        <span className={`${styles.tag} ${TONE[c.kind]}`}>{KIND_LABEL[c.kind]}</span>
                        <div className={styles.itemBody}>
                          <button
                            type="button"
                            className={styles.headline}
                            aria-expanded={detail ? isOpen : undefined}
                            disabled={!detail}
                            onClick={() => toggle(key)}
                          >
                            <span>{c.headline}</span>
                            {detail && <ChevronDown size={16} aria-hidden="true" className={isOpen ? styles.chevOpen : styles.chev} />}
                          </button>
                          {detail && isOpen && <p className={styles.detail}>{detail}</p>}
                        </div>
                      </li>
                    );
                  })}
                </ul>
              </section>
            ))
          )}
        </div>
      )}
    </div>
  );
}
