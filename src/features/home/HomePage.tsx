import { useRef, useState } from "react";
import { useNavigate, useSearchParams } from "react-router";
import type { BudgetMonth, BudgetOwner, SettingsJoint } from "../../api/types";
import { ApiError, isAuthRedirect } from "../../api/client";
import { useBudgetMonth, useBudgetReport, useSetCap, useSettings, useUpcomingBills } from "../../api/queries";
import { useMonth } from "../../shell/MonthContext";
import { formatMoney } from "../../ui/format";
import { Button } from "../../ui/Button";
import { useToast } from "../../ui/Toast";
import { BudgetList } from "./BudgetList";
import { CategoryActivitySheet } from "./CategoryActivitySheet";
import { ContextSwitcher } from "./ContextSwitcher";
import { JointLabel } from "./JointLabel";
import { Hero } from "./Hero";
import { IncomeRiver } from "./IncomeRiver";
import { InsightCard } from "./InsightCard";
import { TrendCard } from "./TrendCard";
import { UpcomingBills } from "./UpcomingBills";
import { pickInsight } from "./insight";
import { monthTiming } from "./timing";
import { weekHints } from "./weekHint";
import styles from "./HomePage.module.css";

function Skeleton({ height }: { height: number }) {
  return <div className={styles.skeleton} style={{ height }} aria-hidden="true" />;
}

function findRow(month: BudgetMonth, categoryId: number) {
  for (const g of month.groups) for (const r of g.categories) if (r.categoryId === categoryId) return r;
  return undefined;
}

export function HomePage() {
  const settings = useSettings();
  const [params, setParams] = useSearchParams();

  if (settings.isPending) {
    return (
      <div className={styles.page} aria-busy="true">
        <Skeleton height={160} />
        <Skeleton height={240} />
      </div>
    );
  }

  // A settings failure falls back to the user's own budget.
  const owners = settings.data?.owners ?? [];
  const joint = settings.data?.joint ?? null;
  const self = owners.find((o) => o.isSelf);
  const requested = params.get("owner") ?? settings.data?.defaultBudgetOwnerId ?? self?.ownerId;
  const owner = owners.find((o) => o.ownerId === requested) ?? self;

  function changeOwner(ownerId: string | null) {
    setParams(
      (p) => {
        const next = new URLSearchParams(p);
        if (ownerId) next.set("owner", ownerId);
        else next.delete("owner");
        return next;
      },
      { replace: true },
    );
  }

  return <HomeContent owners={owners} owner={owner} joint={joint} onChangeOwner={changeOwner} />;
}

interface ContentProps {
  owners: BudgetOwner[];
  owner: BudgetOwner | undefined;
  joint: SettingsJoint | null;
  onChangeOwner(ownerId: string | null): void;
}

function HomeContent({ owners, owner, joint, onChangeOwner }: ContentProps) {
  const { year, month, href } = useMonth();
  const navigate = useNavigate();
  const toast = useToast();
  const setCap = useSetCap();
  const isSelf = owner ? owner.isSelf : true;
  const readOnly = !isSelf;
  const ownerId = isSelf ? null : owner!.ownerId;
  const monthQ = useBudgetMonth(year, month, ownerId);
  // Only the weekly lines come from the report; Home renders without them while it loads or if it fails.
  const reportQ = useBudgetReport(year, month, ownerId);
  const bills = useUpcomingBills(isSelf);
  const [sheetId, setSheetId] = useState<number | null>(null);
  const raising = useRef(false);

  const setUp = () => navigate(href("/budgets"));

  async function raise(data: BudgetMonth, categoryId: number, amountDollars: number) {
    if (raising.current) return;
    raising.current = true;
    const row = findRow(data, categoryId);
    try {
      await setCap.mutateAsync({
        categoryId,
        year,
        month,
        limitDollars: amountDollars,
        enableCarryOver: row?.carryOverEnabled ?? false,
        ownerId,
      });
      toast.success(`${row?.name ?? "Category"} budget set to ${formatMoney(Math.round(amountDollars * 100))}`);
    } catch (err) {
      if (err instanceof ApiError) {
        if (err.status !== 401) toast.error(err.userMessage);
      } else {
        console.error("Failed to raise budget cap", err);
        toast.error("Something went wrong. Please try again.");
      }
    } finally {
      raising.current = false;
    }
  }

  let body;
  if (monthQ.isPending || isAuthRedirect(monthQ.error)) {
    body = (
      <div className={styles.stack} aria-busy="true">
        <Skeleton height={160} />
        <Skeleton height={240} />
        <Skeleton height={200} />
      </div>
    );
  } else if (monthQ.isError) {
    body = (
      <div className={styles.error} role="alert">
        <p>Couldn't load this month.</p>
        <Button variant="secondary" size="sm" onClick={() => void monthQ.refetch()}>
          Retry
        </Button>
      </div>
    );
  } else {
    const data = monthQ.data;
    const timing = monthTiming(year, month, new Date());
    const insight = pickInsight(data, timing);
    const sheetRow = sheetId !== null ? findRow(data, sheetId) : undefined;
    body = (
      <div className={styles.stack}>
        <Hero month={data} timing={timing} readOnly={readOnly} onSetUpBudgets={setUp} />
        <IncomeRiver month={data} />
        <TrendCard isSelf={isSelf} />
        {insight && (
          <InsightCard
            insight={insight}
            readOnly={readOnly}
            raising={setCap.isPending}
            onRaise={(id, amount) => void raise(data, id, amount)}
            onView={setSheetId}
          />
        )}
        <BudgetList month={data} onOpenCategory={setSheetId} weekHints={reportQ.data ? weekHints(reportQ.data.rows) : undefined} />
        {isSelf &&
          (bills.data ? <UpcomingBills bills={bills.data} addHref={href("/activity/recurring?add=1")} /> : bills.isPending ? <Skeleton height={120} /> : null)}
        <CategoryActivitySheet
          categoryId={sheetId}
          categoryName={sheetRow?.name ?? ""}
          year={year}
          month={month}
          ownerId={ownerId}
          onClose={() => setSheetId(null)}
        />
      </div>
    );
  }

  return (
    <div className={styles.page}>
      <JointLabel joint={joint} />
      <ContextSwitcher owners={owners} activeOwnerId={owner?.ownerId ?? null} onChange={onChangeOwner} hidden={!!joint && owners.every((o) => o.isSelf)} />
      {body}
    </div>
  );
}
