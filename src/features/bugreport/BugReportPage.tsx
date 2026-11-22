import { Trash2 } from "lucide-react";
import { useRef, useState, type FormEvent } from "react";
import { isAuthRedirect } from "../../api/client";
import { useBugReports, useCreateBugReport, useDeleteBugReport } from "../../api/supportQueries";
import type { BugReport, BugSeverity } from "../../api/types";
import { ConfirmDialog } from "../../ui/ConfirmDialog";
import field from "../../ui/Field.module.css";
import { showMutationError } from "../../ui/mutationError";
import { useToast } from "../../ui/Toast";
import { BUG_PAGE, DESCRIPTION_MAX, TITLE_MAX, reportCount, reportDate, reportMeta, statusLabel } from "./bugs";
import styles from "./BugReportPage.module.css";

const SEVERITIES: BugSeverity[] = ["Low", "Medium", "High"];
const SEV_CLASS = { Low: styles.sevLow, Medium: styles.sevMedium, High: styles.sevHigh } as const;
const SUB = "Found something off? Describe it — we stamp the app version automatically.";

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
      toast.success("Thanks — your report was filed");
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
      <h1 className={styles.heading}>Report a bug</h1>
      {failed ? (
        <div className={styles.error} role="alert">
          <p>Couldn't load your reports.</p>
          <button type="button" className={styles.retry} onClick={() => void q.refetch()}>
            Retry
          </button>
        </div>
      ) : !reports ? (
        <div className={styles.cols} aria-busy="true">
          <div className={styles.main}>
            <div className={styles.skeleton} aria-hidden="true" />
            <div className={styles.skeleton} aria-hidden="true" />
          </div>
          <div className={styles.side}>
            <div className={styles.skeleton} aria-hidden="true" />
          </div>
        </div>
      ) : (
        <div className={styles.cols}>
          <div className={styles.main}>
            <div className={styles.panelHead}>
              <h2 className={styles.h2}>Your reports</h2>
              <span className={styles.hint}>{reportCount(reports.length)}</span>
            </div>
            {reports.length === 0 ? (
              <p className={styles.empty}>No reports yet. File one with the form when something looks off.</p>
            ) : (
              reports.map((r) => {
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
              })
            )}
          </div>
          <div className={styles.side}>
            <section className={styles.card}>
              <h2 className={styles.h2}>File a report</h2>
              <p className={styles.sub}>{SUB}</p>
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
                  <span className={field.label} id="bug-sev">
                    Severity
                  </span>
                  <div className={field.seg} role="group" aria-labelledby="bug-sev">
                    {SEVERITIES.map((s) => (
                      <button
                        key={s}
                        type="button"
                        className={`${field.segBtn} ${severity === s ? field.segOn : ""}`}
                        aria-pressed={severity === s}
                        onClick={() => setSeverity(s)}
                      >
                        {s}
                      </button>
                    ))}
                  </div>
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
                    placeholder="Steps to reproduce, what you expected, what you saw…"
                    value={description}
                    onChange={(e) => setDescription(e.target.value)}
                  />
                </div>
                <button type="submit" className={field.primary} disabled={saving}>
                  Submit report
                </button>
              </form>
            </section>
          </div>
        </div>
      )}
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
