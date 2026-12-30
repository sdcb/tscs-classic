import { readLabel, type Widget } from "./core";
import { feature } from "./features/feature";
import { recovered } from "./recovery/broken";

export function describe(widget: Widget): string {
  return readLabel(widget).toUpperCase() + feature + recovered;
}
