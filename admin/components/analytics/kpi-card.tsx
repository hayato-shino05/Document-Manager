import { Card, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";

type KpiCardProps = {
  label: string;
  value: number | null;
  description: string;
};

export function KpiCard({ label, value, description }: KpiCardProps) {
  return (
    <Card>
      <CardHeader className="gap-0">
        <CardDescription className="text-[13px] font-medium text-faint">{label}</CardDescription>
        <CardTitle className="mt-2 text-[32px] font-semibold leading-none tabular-nums tracking-tight text-ink">
          {value === null ? <span className="text-xl font-medium text-faint">Not reported</span> : value.toLocaleString()}
        </CardTitle>
      </CardHeader>
      <p className="px-6 pb-5 text-[13px] leading-6 text-faint">{description}</p>
    </Card>
  );
}
