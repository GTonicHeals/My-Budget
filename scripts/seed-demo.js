// Fills a fresh account with about three months of made-up sample data, as used for the README screenshots.
//
// Local demo account (development only, never a real person):
//   email:    demo@example.com
//   password: Demo-Budget-2026!
//
// Usage: start the API and `npm run dev`, register that account at http://localhost:5173/Account/Register,
// sign in, open http://localhost:5173/money/ and paste this file into the browser console. Run it once per
// account: it adds rows without checking for existing ones. Dates are relative to today; the README shots
// show the last full month.
(async () => {
  const { token } = await (await fetch("/api/antiforgery/token", { credentials: "same-origin" })).json();
  const api = async (method, url, body) => {
    const res = await fetch(`/api${url}`, {
      method,
      credentials: "same-origin",
      headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": token },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    if (!res.ok) throw new Error(`${method} ${url} -> ${res.status} ${await res.text()}`);
    return res.status === 204 ? null : res.json();
  };

  // Deterministic randomness so every run produces the same rows.
  let seed = 42;
  const rand = () => ((seed = (seed * 16807) % 2147483647) - 1) / 2147483646;
  const between = (lo, hi) => Math.round((lo + rand() * (hi - lo)) * 100) / 100;
  const pick = (xs) => xs[Math.floor(rand() * xs.length)];

  const iso = (d) => d.toISOString().slice(0, 10);
  const now = new Date();
  const utc = (y, m, d) => new Date(Date.UTC(y, m, d));
  const today = utc(now.getFullYear(), now.getMonth(), now.getDate());
  const start = utc(now.getFullYear(), now.getMonth() - 3, 1); // first day, three months back
  const day = (monthOffset, d) => utc(start.getUTCFullYear(), start.getUTCMonth() + monthOffset, d);

  // Categories: the defaults are created on the first read; add two and regroup the fun ones.
  await api("GET", "/categories");
  await api("POST", "/categories", { name: "Subscriptions", kind: "Expense", group: "Lifestyle", colorHex: "#5E35B1" });
  await api("POST", "/categories", { name: "Shopping", kind: "Expense", group: "Lifestyle", colorHex: "#F9A825" });
  let cats = await api("GET", "/categories");
  const cat = (name) => cats.find((c) => c.name === name).id;
  await api("POST", `/categories/${cat("Dining")}/group`, { group: "Lifestyle" });
  await api("POST", `/categories/${cat("Entertainment")}/group`, { group: "Lifestyle" });

  // Monthly budget defaults (they apply to every month without its own cap).
  const caps = {
    Housing: 1650, Utilities: 220, Groceries: 600, Transport: 260, Dining: 280, Health: 120,
    Entertainment: 120, Subscriptions: 60, Shopping: 200, Other: 100,
  };
  for (const [name, amount] of Object.entries(caps)) {
    await api("POST", "/budget/default", { categoryId: cat(name), amount, enableCarryOver: false });
  }

  // Savings goals and debts. A deposit or payment from Checking also logs a ledger row.
  const emergency = await api("POST", "/savings", { name: "Emergency fund", target: 10000 });
  const trip = await api("POST", "/savings", { name: "Summer trip", target: 3000 });
  const laptop = await api("POST", "/savings", { name: "New laptop", target: 1800 });
  for (const [goal, amount] of [[emergency, 5200], [trip, 650], [laptop, 1150]]) {
    await api("POST", `/savings/${goal.id}/adjust`, { amount, date: iso(start), isWithdrawal: false, note: "Opening balance" });
  }
  const carLoan = await api("POST", "/debts", { name: "Car loan", originalPrincipal: 18000, currentBalance: 11400 });
  const card = await api("POST", "/debts", { name: "Credit card", originalPrincipal: 2400, currentBalance: 1350 });

  // Recurring items from the start date; the server fills in every occurrence already due.
  const recurring = [
    [cat("Salary"), 2450, "BiWeekly", 5, "Paycheck"],
    [cat("Housing"), 1650, "Monthly", 1, "Rent"],
    [cat("Utilities"), 89.99, "Monthly", 12, "Internet"],
    [cat("Utilities"), 45, "Monthly", 18, "Phone plan"],
    [cat("Subscriptions"), 15.49, "Monthly", 9, "Streaming"],
    [cat("Subscriptions"), 10.99, "Monthly", 21, "Music"],
    [cat("Health"), 39, "Monthly", 3, "Gym membership"],
  ];
  for (const [categoryId, amount, frequency, dayOfMonth, description] of recurring) {
    await api("POST", "/recurring", { categoryId, amount, frequency, startDate: iso(day(0, dayOfMonth)), description });
  }

  // Monthly goal deposits and loan payments, up to today.
  for (let m = 0; m <= 3; m++) {
    if (day(m, 6) <= today) await api("POST", `/savings/${emergency.id}/adjust`, { amount: 300, date: iso(day(m, 6)), isWithdrawal: false, note: "Monthly deposit" });
    if (day(m, 20) <= today) await api("POST", `/savings/${trip.id}/adjust`, { amount: 200, date: iso(day(m, 20)), isWithdrawal: false, note: "Monthly deposit" });
    if (day(m, 15) <= today) await api("POST", `/debts/${carLoan.id}/pay`, { amount: 340, date: iso(day(m, 15)), note: null });
  }
  await api("POST", `/debts/${card.id}/pay`, { amount: 250, date: iso(day(1, 2)), note: null });
  await api("POST", `/debts/${card.id}/pay`, { amount: 250, date: iso(day(2, 2)), note: null });

  // The opening balances were never spent from Checking: drop their ledger rows (goal balances stay).
  cats = await api("GET", "/categories");
  const transfers = await api("GET", `/transactions?categoryId=${cat("Savings Transfer")}&dateFrom=${iso(start)}&dateTo=${iso(start)}&pageSize=100`);
  for (const t of transfers.items) await api("DELETE", `/transactions/${t.id}`);
  await api("POST", `/categories/${cat("Savings Transfer")}/group`, { group: "Goals" });
  await api("POST", `/categories/${cat("Debt Payment")}/group`, { group: "Goals" });

  // Day-to-day spending.
  const merchants = {
    Groceries: [["Fresh Market", 45, 140], ["Corner Grocer", 12, 45], ["Bulk Barn", 60, 170]],
    Dining: [["Noodle House", 18, 42], ["Café Lumen", 5, 14], ["Pizza Place", 22, 48], ["Taco Stand", 11, 26]],
    Transport: [["Fuel Stop", 38, 64], ["City Transit", 2.75, 2.75], ["Parking", 6, 18]],
    Entertainment: [["Cinema", 14, 32], ["Bookshop", 12, 38], ["Bowling Lanes", 20, 45]],
    Shopping: [["Hardware Store", 15, 75], ["Clothing Co.", 30, 95], ["Online order", 18, 60]],
    Health: [["Pharmacy", 9, 35]],
    Other: [["Gift", 20, 60], ["Haircut", 28, 28]],
  };
  const perWeek = { Groceries: 2, Dining: 2, Transport: 2, Entertainment: 0.6, Shopping: 0.5, Health: 0.3, Other: 0.3 };
  for (let d = new Date(start); d <= today; d = new Date(d.getTime() + 86400000)) {
    for (const [name, rate] of Object.entries(perWeek)) {
      if (rand() < rate / 7) {
        const [merchant, lo, hi] = pick(merchants[name]);
        await api("POST", "/transactions", { amount: between(lo, hi), categoryId: cat(name), date: iso(d), description: null, merchant });
      }
    }
  }
  for (let m = 0; m < 3; m++) {
    await api("POST", "/transactions", {
      amount: between(120, 380), categoryId: cat("Other Income"), date: iso(day(m, 24)), description: "Freelance work", merchant: null,
    });
  }

  return "Demo data seeded.";
})();
