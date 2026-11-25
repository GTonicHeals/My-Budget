import { ChevronDown } from "lucide-react";
import { useState } from "react";
import { isAuthRedirect } from "../../api/client";
import { useChangelog } from "../../api/supportQueries";
import { Button } from "../../ui/Button";
import { EmptyState } from "../../ui/EmptyState";
import { PageHeader } from "../../ui/PageHeader";
import { Section } from "../../ui/Section";
import { Segmented } from "../../ui/Segmented";
import { FILTERS, KIND_LABEL, financeReleases, hasFinance, releaseTitle, releaseWhen, type KindFilter } from "./whatsNew";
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
      <PageHeader title="What's new">
        {data && (
          <>
            <span className={styles.muted}>Version {data.currentMoneyVersion ?? data.currentVersion}</span>
            <Segmented
              label="Filter changes"
              options={FILTERS}
              value={filter}
              onChange={(v) => {
                setFilter(v);
                setOpen(new Set());
              }}
            />
          </>
        )}
      </PageHeader>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load what's new.</p>
          <Button variant="secondary" onClick={() => void q.refetch()}>
            Retry
          </Button>
        </div>
      ) : !data ? (
        <div className={styles.column} aria-busy="true">
          <div className={styles.skeleton} aria-hidden="true" />
          <div className={styles.skeleton} aria-hidden="true" />
        </div>
      ) : (
        <div className={styles.column}>
          {!hasFinance(data) ? (
            <EmptyState title="Nothing new yet." />
          ) : releases.length === 0 ? (
            <EmptyState title="Nothing to show for this filter." />
          ) : (
            releases.map((r) => (
              <Section
                key={r.version}
                title={releaseTitle(r)}
                aria-label={releaseTitle(r)}
                action={
                  <span className={styles.when}>
                    {r.isUnreleased && <span className={styles.dot} aria-hidden="true" />}
                    {releaseWhen(r)}
                  </span>
                }
              >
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
              </Section>
            ))
          )}
        </div>
      )}
    </div>
  );
}
