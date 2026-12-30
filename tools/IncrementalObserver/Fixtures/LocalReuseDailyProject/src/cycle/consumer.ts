import type { CycleA } from "./a";
import type { CycleB } from "./b";

export function makeCycle(name: string): CycleA & CycleB {
  return { name, active: true };
}
