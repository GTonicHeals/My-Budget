import { Trash2 } from "lucide-react";
import { useRef, useState, type FormEvent } from "react";
import { isAuthRedirect } from "../../api/client";
import { useBugReports, useCreateBugReport, useDeleteBugReport } from "../../api/supportQueries";
import type { BugReport, BugSeverity } from "../../api/types";
import { Button } from "../../ui/Button";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import { EmptyState } from "../../ui/EmptyState";
import field from "../../ui/Field.module.css";
import { PageHeader } from "../../ui/PageHeader";
import { Section } from "../../ui/Section";
import { Segmented } from "../../ui/Segmented";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import { BUG_PAGE, DESCRIPTION_MAX, TITLE_MAX, reportDate, reportMeta, statusLabel } from "./bugs";
import styles from "./BugReportPage.module.css";

const SEVERITIES = (["Low", "Medium", "High"] as const).map((s) => ({ value: s, label: s }));
const SEV_CLASS = { Low: styles.sevLow, Medium: styles.sevMedium, High: styles.sevHigh } as const;

export function BugReportPage() {
  const q = useBugReports();
  const toast = useToast();
  const create = useCreateBugReport();
  const del = useDeleteBugReport();

  const [title, setTitle] = useState("");
  const [description, setDescription] = useState("");
  const [severity, setSeverity] = useState<BugSeverity>("Medium");
  const [saving, setSaving] = useState(false);
  const busy = useRef(false);

  const [confirm, setConfirm] = useState<BugReport | null>(null);
  const [confirming, setConfirming] = useState(false);

  const reports = q.data;
  const failed = q.isError && !isAuthRedirect(q.error) && !reports;

  async function onSubmit(e: FormEvent) {
    e.preventDefault();
    if (busy.current) return;
    const t = title.trim();
    const d = description.trim();
    if (!t) {
      toast.error("Give the report a title.");
      return;
    }
    if (!d) {
      toast.error("Describe what went wrong.");
      return;
    }
    busy.current = true;
    setSaving(true);
    try {
      await create.mutateAsync({ title: t, description: d, severity, page: BUG_PAGE });
      setTitle("");
      setDescription("");
      setSeverity("Medium");
      toast.success("Report filed");
    } catch (err) {
      showMutationError(toast, err, "file the report");
    } finally {
      busy.current = false;
      setSaving(false);
    }
  }

  async function onConfirmDelete() {
    if (!confirm || busy.current) return;
    const r = confirm;
    busy.current = true;
    setConfirming(true);
    try {
      await del.mutateAsync(r.id);
      toast.success("Report deleted");
    } catch (err) {
      showMutationError(toast, err, "delete the report");
    } finally {
      busy.current = false;
      setConfirming(false);
      setConfirm(null);
    }
  }

  return (
    <div className={styles.page}>
      <PageHeader title="Report a bug" />
      <div className={styles.cols} aria-busy={!reports && !failed ? "true" : undefined}>
        <div className={styles.main}>
          {failed ? (
            <div className={styles.error} role="alert">
              <p>Couldn't load your reports.</p>
              <Button variant="secondary" onClick={() => void q.refetch()}>
                Retry
              </Button>
            </div>
          ) : !reports ? (
            <>
              <div className={styles.skeleton} aria-hidden="true" />
              <div className={styles.skeleton} aria-hidden="true" />
            </>
          ) : (
            <Section title="Your reports" count={reports.length}>
              {reports.length === 0 ? (
                <EmptyState title="No reports yet" />
              ) : (
                <div className={styles.list}>
                {reports.map((r) => {
                  const meta = reportMeta(r);
                  return (
                    <article key={r.id} className={styles.card} aria-label={r.title}>
                      <div className={styles.head}>
                        <span className={`${styles.pill} ${SEV_CLASS[r.severity]}`}>{r.severity}</span>
                        <span className={`${styles.pill} ${styles.status}`}>{statusLabel(r.status)}</span>
                        <strong className={styles.title}>{r.title}</strong>
                        <span className={styles.date}>{reportDate(r)}</span>
                        <button
                          type="button"
                          className={styles.icon}
                          aria-label={`Delete report ${r.title}`}
                          onClick={() => setConfirm(r)}
                        >
                          <Trash2 size={16} aria-hidden="true" />
                        </button>
                      </div>
                      <p className={styles.desc}>{r.description}</p>
                      {meta && <p className={styles.meta}>{meta}</p>}
                    </article>
                  );
                })}
                </div>
              )}
            </Section>
          )}
        </div>
        <div className={styles.side}>
          <Section title="File a report">
            <form onSubmit={(e) => void onSubmit(e)} noValidate>
              <div className={field.field}>
                <label className={field.label} htmlFor="bug-title">
                  Title
                </label>
                <input
                  id="bug-title"
                  className={field.control}
                  maxLength={TITLE_MAX}
                  placeholder="e.g. Savings total looks wrong"
                  autoComplete="off"
                  value={title}
                  onChange={(e) => setTitle(e.target.value)}
                />
              </div>
              <div className={field.field}>
                <span className={field.label}>Severity</span>
                <Segmented label="Severity" options={SEVERITIES} value={severity} onChange={setSeverity} />
              </div>
              <div className={field.field}>
                <label className={field.label} htmlFor="bug-desc">
                  What happened?
                </label>
                <textarea
                  id="bug-desc"
                  className={field.textarea}
                  rows={5}
                  maxLength={DESCRIPTION_MAX}
                  placeholder="What you expected, what you saw"
                  value={description}
                  onChange={(e) => setDescription(e.target.value)}
                />
              </div>
              <Button type="submit" disabled={saving}>
                Submit report
              </Button>
            </form>
          </Section>
        </div>
      </div>
      <ConfirmDialog
        open={confirm !== null}
        title="Delete report"
        message="Delete this report? This cannot be undone."
        confirmLabel="Delete"
        danger
        busy={confirming}
        onConfirm={() => void onConfirmDelete()}
        onCancel={() => setConfirm(null)}
      />
    </div>
  );
}
