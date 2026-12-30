import { leafValue } from "./leaf";

export interface PublicRecord {
  id: number;
  label: string;
}

export function publicTotal(record: PublicRecord): number {
  return leafValue + record.id;
}
