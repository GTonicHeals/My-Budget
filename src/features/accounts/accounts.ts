import { formatMoney } from "../../ui/format";

export function signedMoney(v: number): string {
  return formatMoney(v, { cents: "auto", sign: v < 0 });
}
