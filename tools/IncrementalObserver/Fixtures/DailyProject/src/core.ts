export interface Widget {
  id: number;
  label: string;
}

export const baseLabel: string = "core-v1";

export function readLabel(widget: Widget): string {
  return widget.label + ":" + baseLabel;
}
