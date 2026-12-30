import type { A } from "./a";
import type { B } from "./b";

export function makeCycle(name: string): B {
  const a: A = { name, b: null as unknown as B };
  return { active: true, a };
}
