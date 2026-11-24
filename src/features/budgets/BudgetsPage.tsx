import { Navigate, NavLink, useNavigate, useSearchParams } from "react-router";
import { useAllCategories, useBudgetReport, useSettings } from "../../api/queries";
import { useMonth } from "../../shell/MonthContext";
import { PageHeader } from "../../ui/PageHeader";
import { SearchField } from "../../ui/SearchField";
import { resolveLedgerOwner } from "../activity/ledger";
import { ContextSwitcher } from "../home/ContextSwitcher";
import { JointLabel } from "../home/JointLabel";
import { CategoriesTab } from "./CategoriesTab";
import { PlanTab } from "./PlanTab";
import styles from "./BudgetsPage.module.css";

interface Props {
  tab: "plan" | "categories";
}

export function BudgetsPage({ tab }: Props) {
  const { year, month, href } = useMonth();
  const settings = useSettings();
  const navigate = useNavigate();
  const [params, setParams] = useSearchParams();

  if (settings.isPending) {
    return (
      <div className={styles.page} aria-busy="true">
        <div className={styles.skeleton} style={{ height: 80 }} aria-hidden="true" />
        <div className={styles.skeleton} style={{ height: 320 }} aria-hidden="true" />
      </div>
    );
  }

  // A settings failure falls back to the user's own budget.
  const owners = settings.data?.owners ?? [];
  const owner = resolveLedgerOwner(owners, params.get("owner"));
  const isSelf = !owner || owner.isSelf;
  const ownerParam = isSelf ? "" : `owner=${encodeURIComponent(owner.ownerId)}`;
  const q = params.get("q") ?? "";

  if (tab === "categories" && !isSelf) {
    return <Navigate replace to={href(`/budgets${qs([])}`)} />;
  }

  function qs(extra: string[]) {
    const parts = [ownerParam, q ? `q=${encodeURIComponent(q)}` : "", ...extra].filter(Boolean);
    return parts.length ? `?${parts.join("&")}` : "";
  }

  function changeOwner(ownerId: string | null) {
    const target = owners.find((o) => o.ownerId === ownerId);
    const toShared = !!target && !target.isSelf;
    if (tab === "categories" && toShared) {
      navigate(href(`/budgets?owner=${encodeURIComponent(target.ownerId)}${q ? `&q=${encodeURIComponent(q)}` : ""}`), {
        replace: true,
      });
      return;
    }
    setParams(
      (p) => {
        const next = new URLSearchParams(p);
        if (toShared) next.set("owner", target.ownerId);
        else next.delete("owner");
        return next;
      },
      { replace: true },
    );
  }

  function setSearch(value: string) {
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

  function closeNew() {
    setParams(
      (p) => {
        const next = new URLSearchParams(p);
        next.delete("new");
        return next;
      },
      { replace: true },
    );
  }

  return (
    <div className={styles.page}>
      <PageHeader title="Budgets">
        <div className={styles.controls}>
          <JointLabel joint={settings.data?.joint ?? null} />
          <ContextSwitcher owners={owners} activeOwnerId={owner?.ownerId ?? null} onChange={changeOwner} readOnlyNote={false} hidden={!!settings.data?.joint && owners.every((o) => o.isSelf)} />
          <div className={styles.tabRow}>
            {isSelf && (
              <nav className={styles.tabs} aria-label="Budgets sections">
                <NavLink to={href(`/budgets${qs([])}`)} end className={`pm-tap ${styles.tab}`}>
                  Plan
                </NavLink>
                <NavLink to={href(`/budgets/categories${qs([])}`)} className={`pm-tap ${styles.tab}`}>
                  Categories
                </NavLink>
              </nav>
            )}
            {tab === "plan" ? (
              <PlanSearch year={year} month={month} ownerId={isSelf ? null : owner.ownerId} q={q} onChange={setSearch} />
            ) : (
              <CategoriesSearch q={q} onChange={setSearch} />
            )}
          </div>
        </div>
      </PageHeader>
      {tab === "plan" ? (
        <PlanTab owner={owner} search={q} onNewCategory={() => navigate(href(`/budgets/categories${qs(["new=1"])}`))} />
      ) : (
        <CategoriesTab search={q} newOpen={params.has("new")} onNewClose={closeNew} />
      )}
    </div>
  );
}

/** Search earns its place only on a long list; a `?q=` already in the URL stays visible so it can be cleared. */
const SEARCH_MIN = 13;

interface SearchProps {
  q: string;
  onChange(v: string): void;
}

function SearchIfMany({ count, q, onChange }: SearchProps & { count: number }) {
  if (count < SEARCH_MIN && !q) return null;
  return <SearchField label="Search categories" value={q} onChange={onChange} />;
}

/** Counts the plan's rows from the same (shared, cached) report query PlanTab renders. */
function PlanSearch({ year, month, ownerId, ...rest }: SearchProps & { year: number; month: number; ownerId: string | null }) {
  const report = useBudgetReport(year, month, ownerId);
  return <SearchIfMany count={report.data?.rows.length ?? 0} {...rest} />;
}

/** Counts active categories from the same (shared, cached) query CategoriesTab renders. */
function CategoriesSearch(props: SearchProps) {
  const all = useAllCategories();
  return <SearchIfMany count={all.data?.filter((c) => !c.isArchived).length ?? 0} {...props} />;
}
