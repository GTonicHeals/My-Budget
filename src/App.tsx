import { Link, Route, Routes } from "react-router";
import { HomePage } from "./features/home/HomePage";
import { AppShell } from "./shell/AppShell";
import { Placeholder } from "./shell/Placeholder";
import { ALL_ROUTES } from "./shell/nav";

export default function App() {
  return (
    <AppShell>
      <Routes>
        <Route path="/" element={<HomePage />} />
        {ALL_ROUTES.filter((n) => n.path !== "/").map((n) => (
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
