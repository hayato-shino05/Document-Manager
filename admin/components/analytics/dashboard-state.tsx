import { Alert, AlertDescription, AlertTitle } from "@/components/ui/alert";
import { Button } from "@/components/ui/button";
import { Skeleton } from "@/components/ui/skeleton";

type DashboardStateProps = { onRetry?: () => void };

export function DashboardLoading() {
  return (
    <div className="space-y-4" aria-busy="true" aria-label="Loading analytics">
      <div className="grid gap-4 sm:grid-cols-2 xl:grid-cols-5">
        {Array.from({ length: 5 }, (_, index) => <Skeleton key={index} className="h-36" />)}
      </div>
      <Skeleton className="h-72" />
      <Skeleton className="h-72" />
      <div className="grid gap-4 min-[900px]:grid-cols-3">
        {Array.from({ length: 3 }, (_, index) => <Skeleton key={index} className="h-64" />)}
      </div>
    </div>
  );
}

export function DashboardEmpty() {
  return (
    <Alert>
      <AlertTitle>No analytics events yet</AlertTitle>
      <AlertDescription>Once the desktop app sends an event, activity and breakdowns will appear here.</AlertDescription>
    </Alert>
  );
}

export function DashboardError({ onRetry }: DashboardStateProps) {
  return (
    <Alert className="alert-warn">
      <AlertTitle>Unable to load analytics</AlertTitle>
      <AlertDescription className="flex flex-wrap items-center gap-3">
        Check the local analytics database, then retry this request.
        {onRetry ? <Button type="button" variant="secondary" size="sm" onClick={onRetry}>Retry</Button> : null}
      </AlertDescription>
    </Alert>
  );
}
