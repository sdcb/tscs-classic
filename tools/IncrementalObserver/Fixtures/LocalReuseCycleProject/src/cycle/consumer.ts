import type { CycleA } from "./a";
import type { CycleB } from "./b";

export function makeCycle(name: string): CycleB {
  const a: CycleA = { name, b: null as unknown as CycleB };
  return { active: true, a };
}
