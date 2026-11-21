import { CLASSIC_HASH } from "./nav";

export function Placeholder({ title, navKey }: { title: string; navKey?: string }) {
  const hash = navKey ? CLASSIC_HASH[navKey] : undefined;
  return (
    <section style={{ padding: "32px 0" }}>
      <h1 style={{ fontFamily: "var(--font-head)", fontWeight: 400 }}>{title}</h1>
      <p>Coming soon in the new app.</p>
      {hash && <a href={`/app#${hash}`}>Open in the classic app</a>}
    </section>
  );
}
