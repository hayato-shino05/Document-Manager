"use client";

import { useRouter } from "next/navigation";
import type { ComponentProps } from "react";
import { useState } from "react";
import { Button } from "@/components/ui/button";

export default function AccessPage() {
  const router = useRouter();
  const [secret, setSecret] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [pending, setPending] = useState(false);

  async function submit(event: Parameters<NonNullable<ComponentProps<"form">["onSubmit"]>>[0]) {
    event.preventDefault();
    setPending(true);
    setError(null);

    try {
      const response = await fetch("/api/access", {
        method: "POST",
        headers: { "content-type": "application/json" },
        body: JSON.stringify({ secret }),
      });
      const body: unknown = await response.json();
      if (!response.ok || !body || typeof body !== "object" || !("ok" in body) || body.ok !== true) {
        setError("Access was not granted. Check the configured admin secret.");
        return;
      }
      router.replace("/");
    } catch {
      setError("Access could not be verified. Try again.");
    } finally {
      setPending(false);
    }
  }

  return (
    <main className="flex min-h-screen items-center justify-center bg-bg px-6 py-12">
      <section className="card w-full max-w-md p-8">
        <h1 className="text-2xl font-semibold tracking-tight text-ink">Analytics access</h1>
        <p className="mt-3 text-sm leading-6 text-muted">Enter the admin access secret to open the analytics dashboard.</p>
        <form className="mt-6 grid gap-4" onSubmit={submit}>
          <label className="grid gap-2 text-sm font-medium text-muted">
            Access secret
            <input
              type="password"
              value={secret}
              onChange={(event) => setSecret(event.target.value)}
              autoComplete="current-password"
              required
              className="input"
            />
          </label>
          {error ? <p role="alert" className="text-sm font-medium text-warn">{error}</p> : null}
          <Button type="submit" disabled={pending} className="w-full">
            {pending ? "Checking…" : "Open dashboard"}
          </Button>
        </form>
      </section>
    </main>
  );
}
