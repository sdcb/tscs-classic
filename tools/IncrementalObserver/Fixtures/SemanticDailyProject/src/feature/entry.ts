import { publicTotal, type PublicRecord } from "./api";

export const record: PublicRecord = { id: 1, label: "ok" };
export const total: number = publicTotal(record);
