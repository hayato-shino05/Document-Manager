"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { Activity, CalendarDays } from "lucide-react";

const LINKS = [
  { href: "/", label: "Overview", icon: Activity },
  { href: "/monthly", label: "Monthly report", icon: CalendarDays },
];

export function SiteNav() {
  const pathname = usePathname();
  return (
    <nav aria-label="Analytics" className="flex flex-wrap gap-1">
      {LINKS.map(({ href, label, icon: Icon }) => (
        <Link key={href} href={href} aria-current={pathname === href ? "page" : undefined} className="nav-link">
          <Icon className="size-4" strokeWidth={1.75} aria-hidden="true" />
          {label}
        </Link>
      ))}
    </nav>
  );
}
