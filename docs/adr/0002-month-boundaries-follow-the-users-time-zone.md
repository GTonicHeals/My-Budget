# Month boundaries follow the user's time zone

The ported backend worked out "today", "this month" and "next month" in UTC. For anyone west of UTC that flipped the month early: at 8 pm on Jan 31 in New York, the Lock banner already offered March, and recurring items were posted a day ahead. Transaction dates are calendar dates the user picks, so they were never affected.

Each user now has a stored IANA time zone (`AppUser.TimeZone`). The SPA sends the browser's zone in an `X-Time-Zone` header on every API call, and the server saves it whenever it changes. There is no setting to manage, and the zone follows the user when they travel. Until a zone arrives, or if it names a zone the server doesn't know, the user's calendar is UTC.

Every server-side "today" goes through `UserCalendar`. A budget's calendar follows its owner: in a joint budget the ledger owner's zone decides the Lock month, the reports and when recurring items are posted. Things that belong to one person, such as their notification feed or a check on their own input, use that person's zone.

## Considered options

- **Browser's zone sent with each request, nothing stored.** Rejected because the recurring-transaction generator runs in the background with no request, so it would have stayed on UTC.
- **Zone picked in Settings.** Rejected because it adds a setting most people would never touch, and it goes stale when someone travels.

## Consequences

- The background pass first selects anyone for whom an item could already be due (the date in the zone furthest ahead, UTC+14). Each user's own pass then applies their exact zone.
- Writing the zone on a GET is acceptable: a cross-site page can't add a custom header without a CORS preflight, and the API grants none.
