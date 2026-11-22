export interface HistoryRow {
  id: number;
  dateText: string;
  label: string;
  note: string | null;
  amountText: string;
  tone: "pos" | "neg";
  editable: boolean;
}
