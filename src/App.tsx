import { Link, Route, Routes } from "react-router";
import { ActivityPage } from "./features/activity/ActivityPage";
import { TransactionsTab } from "./features/activity/TransactionsTab";
import { RecurringTab } from "./features/activity/recurring/RecurringTab";
import { AnalyzePage } from "./features/analyze/AnalyzePage";
import { BudgetsPage } from "./features/budgets/BudgetsPage";
import { AccountsPage } from "./features/accounts/AccountsPage";
import { DebtsPage } from "./features/debts/DebtsPage";
import { GoalsPage } from "./features/goals/GoalsPage";
import { HomePage } from "./features/home/HomePage";
import { FamilyPage } from "./features/family/FamilyPage";
import { SettingsPage } from "./features/settings/SettingsPage";
import { WhatsNewPage } from "./features/whatsnew/WhatsNewPage";
import { VaultPage } from "./features/vault/VaultPage";
import { AppShell } from "./shell/AppShell";
import { Placeholder } from "./shell/Placeholder";
import { ALL_ROUTES } from "./shell/nav";

export default function App() {
  return (
    <AppShell>
      <Routes>
        <Route path="/" element={<HomePage />} />
        <Route path="/activity" element={<ActivityPage />}>
          <Route index element={<TransactionsTab />} />
          <Route path="recurring" element={<RecurringTab />} />
        </Route>
        <Route path="/budgets" element={<BudgetsPage tab="plan" />} />
        <Route path="/budgets/categories" element={<BudgetsPage tab="categories" />} />
        <Route path="/analyze" element={<AnalyzePage />} />
        <Route path="/goals" element={<GoalsPage />} />
        <Route path="/debts" element={<DebtsPage />} />
        <Route path="/accounts" element={<AccountsPage />} />
        <Route path="/vault" element={<VaultPage />} />
        <Route path="/family" element={<FamilyPage />} />
        <Route path="/settings" element={<SettingsPage />} />
        <Route path="/whats-new" element={<WhatsNewPage />} />
        {ALL_ROUTES.filter((n) => !["/", "/activity", "/budgets", "/analyze", "/goals", "/debts", "/accounts", "/vault", "/family", "/settings", "/whats-new"].includes(n.path)).map((n) => (
          <Route key={n.key} path={n.path} element={<Placeholder title={n.label} navKey={n.key} />} />
        ))}
        <Route
          path="*"
          element={
            <section>
              <h1>Page not found</h1>
              <Link to="/">Home</Link>
            </section>
          }
        />
      </Routes>
    </AppShell>
  );
}
