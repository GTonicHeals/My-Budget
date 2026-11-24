import { NavLink, Outlet } from "react-router";
import { useMonth } from "../../shell/MonthContext";
import { PageHeader } from "../../ui/PageHeader";
import styles from "./ActivityPage.module.css";

export function ActivityPage() {
  const { href } = useMonth();
  return (
    <div className={styles.page}>
      <PageHeader title="Activity">
        <nav className={styles.tabs} aria-label="Activity sections">
          <NavLink to={href("/activity")} end className={`pm-tap ${styles.tab}`}>Transactions</NavLink>
          <NavLink to={href("/activity/recurring")} className={`pm-tap ${styles.tab}`}>Recurring</NavLink>
        </nav>
      </PageHeader>
      <Outlet />
    </div>
  );
}
