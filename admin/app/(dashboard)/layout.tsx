import Link from "next/link";
import type { ReactNode } from "react";
import { SiteNav } from "@/components/site-nav";

export default function DashboardLayout({ children }: Readonly<{ children: ReactNode }>) {
  return (
    <div className="flex min-h-screen flex-col">
      <header className="border-b border-line bg-surface">
        <div className="container flex flex-wrap items-center justify-between gap-x-8 gap-y-3 py-4">
          <Link href="/" className="text-[17px] font-semibold tracking-tight text-ink">
            Study Document Manager <span className="font-normal text-muted">admin</span>
          </Link>
          <SiteNav />
        </div>
      </header>
      {children}
    </div>
  );
}
