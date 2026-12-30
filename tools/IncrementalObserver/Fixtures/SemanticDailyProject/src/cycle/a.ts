import type { CycleB } from "./b";

export interface CycleA {
  name: string;
  b: CycleB;
}
