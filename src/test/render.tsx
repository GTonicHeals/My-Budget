import type { ReactElement } from "react";
import { render } from "@testing-library/react";
import { QueryClient, QueryClientProvider } from "@tanstack/react-query";
import { MemoryRouter } from "react-router";
import { MonthProvider } from "../shell/MonthContext";
import { ToastProvider } from "../ui/Toast";
import { ThemeProvider } from "../theme/ThemeProvider";

export function renderWithProviders(ui: ReactElement, { route = "/money" }: { route?: string } = {}) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(
    <QueryClientProvider client={client}>
      <MemoryRouter basename="/money" initialEntries={[route]}>
        <ThemeProvider>
          <MonthProvider>
            <ToastProvider>{ui}</ToastProvider>
          </MonthProvider>
        </ThemeProvider>
      </MemoryRouter>
    </QueryClientProvider>,
  );
}
