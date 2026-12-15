import { Card, CardContent, CardDescription, CardHeader, CardTitle } from "@/components/ui/card";

type TrendPoint = { label: string; value: number };

type TrendChartProps = {
  title: string;
  description: string;
  points: TrendPoint[];
  valueLabel: string;
};

export function TrendChart({ title, description, points, valueLabel }: TrendChartProps) {
  const max = Math.max(...points.map((point) => point.value), 1);
  const width = 720;
  const height = 220;
  const padding = 28;
  const chartWidth = width - padding * 2;
  const chartHeight = height - padding * 2;
  const pointAt = (index: number) => {
    const x = padding + (points.length <= 1 ? chartWidth / 2 : (index / (points.length - 1)) * chartWidth);
    const y = padding + chartHeight - (points[index].value / max) * chartHeight;
    return { x, y };
  };
  const path = points.map((_, index) => {
    const { x, y } = pointAt(index);
    return `${index === 0 ? "M" : "L"} ${x.toFixed(1)} ${y.toFixed(1)}`;
  }).join(" ");
  const areaPath = points.length > 0
    ? `${path} L ${(padding + chartWidth).toFixed(1)} ${(padding + chartHeight).toFixed(1)} L ${padding.toFixed(1)} ${(padding + chartHeight).toFixed(1)} Z`
    : "";

  return (
    <Card>
      <CardHeader>
        <CardTitle>{title}</CardTitle>
        <CardDescription>{description}</CardDescription>
      </CardHeader>
      <CardContent>
        {points.length === 0 ? (
          <p className="py-16 text-center text-sm text-faint">No data in this range.</p>
        ) : (
          <>
            <div className="overflow-x-auto">
              <svg className="h-auto min-w-[520px]" viewBox={`0 0 ${width} ${height}`} role="img" aria-label={`${title}: ${valueLabel} over time`}>
                <title>{`${title}: ${valueLabel} over time`}</title>
                {[0, 0.5, 1].map((ratio) => {
                  const y = padding + chartHeight - ratio * chartHeight;
                  return <line key={ratio} x1={padding} x2={width - padding} y1={y} y2={y} className="chart-grid" strokeWidth="1" />;
                })}
                <path d={areaPath} className="chart-area" stroke="none" />
                <path d={path} className="chart-line" />
                {points.map((point, index) => {
                  const { x, y } = pointAt(index);
                  return <circle key={`${point.label}-${index}`} cx={x} cy={y} r="4" className="chart-dot"><title>{`${point.label}: ${point.value.toLocaleString()}`}</title></circle>;
                })}
                <text x={padding} y={height - 4} className="chart-text">{points[0]?.label}</text>
                <text x={width - padding} y={height - 4} textAnchor="end" className="chart-text">{points.at(-1)?.label}</text>
              </svg>
            </div>
            <details className="mt-3 text-sm">
              <summary className="inline-flex min-h-11 cursor-pointer items-center rounded-sm font-medium text-muted underline-offset-4 hover:underline">View data table</summary>
              <div className="table-scroll mt-2">
                <table className="data">
                  <caption className="sr-only">{title} data</caption>
                  <thead><tr><th className="th" scope="col">Date</th><th className="th" scope="col">{valueLabel}</th></tr></thead>
                  <tbody>{points.map((point) => <tr key={point.label} className="tr"><td className="td pr-4">{point.label}</td><td className="td tabular-nums">{point.value.toLocaleString()}</td></tr>)}</tbody>
                </table>
              </div>
            </details>
          </>
        )}
      </CardContent>
    </Card>
  );
}
