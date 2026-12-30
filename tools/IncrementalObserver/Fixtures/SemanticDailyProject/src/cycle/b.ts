import type { CycleA } from "./a";

export interface CycleB {
  active: boolean;
  a: CycleA;
}
