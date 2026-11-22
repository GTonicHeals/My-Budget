import { NavLink, Outlet } from "react-router";
import { useMonth } from "../../shell/MonthContext";
import styles from "./ActivityPage.module.css";

export function ActivityPage() {
  const { href } = useMonth();
  return (
    <div className={styles.page}>
      <h1 className={styles.heading}>Activity</h1>
      <nav className={styles.tabs} aria-label="Activity sections">
        <NavLink to={href("/activity")} end className={`pm-tap ${styles.tab}`}>Transactions</NavLink>
        <NavLink to={href("/activity/recurring")} className={`pm-tap ${styles.tab}`}>Recurring</NavLink>
      </nav>
      <Outlet />
    </div>
  );
}
