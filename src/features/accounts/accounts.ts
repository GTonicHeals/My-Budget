import { formatMoney } from "../../ui/format";

export function signedMoney(v: number): string {
  return formatMoney(v, { sign: v < 0 });
}
