import { Search, X } from "lucide-react";
import { Navigate, NavLink, useNavigate, useSearchParams } from "react-router";
import { useSettings } from "../../api/queries";
import { useMonth } from "../../shell/MonthContext";
import { monthName } from "../../ui/dates";
import field from "../../ui/Field.module.css";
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

  const subtitle =
    tab === "plan"
      ? `${monthName(month)} ${year} · Monthly budgets · spending vs. plan, with optional roll-over`
      : "Manage categories · group, create, recolour & archive";

  return (
    <div className={styles.page}>
      <div className={styles.head}>
        <h1 className={styles.heading}>Budgets</h1>
        <p className={styles.sub}>{subtitle}</p>
      </div>
      <JointLabel joint={settings.data?.joint ?? null} />
      <ContextSwitcher owners={owners} activeOwnerId={owner?.ownerId ?? null} onChange={changeOwner} readOnlyNote={false} hidden={!!settings.data?.joint && owners.every((o) => o.isSelf)} />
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
      <div className={styles.search}>
        <Search size={16} aria-hidden="true" className={styles.searchIcon} />
        <input
          type="search"
          className={`${field.control} ${styles.searchInput}`}
          aria-label="Search categories"
          placeholder="Search categories"
          value={q}
          onChange={(e) => setSearch(e.target.value)}
        />
        {q && (
          <button type="button" className={styles.searchClear} aria-label="Clear search" onClick={() => setSearch("")}>
            <X size={16} aria-hidden="true" />
          </button>
        )}
      </div>
      {tab === "plan" ? (
        <PlanTab owner={owner} search={q} onNewCategory={() => navigate(href(`/budgets/categories${qs(["new=1"])}`))} />
      ) : (
        <CategoriesTab search={q} newOpen={params.has("new")} onNewClose={closeNew} />
      )}
    </div>
  );
}
