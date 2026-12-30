import { describe } from "./api";
import { chainText } from "./chain/level1";
import { makeCycle } from "./cycle/consumer";

const widget = { id: 1, label: "main-v1" };
const cycle = makeCycle("root");

export const summary: string = describe(widget) + chainText() + cycle.a.name;
