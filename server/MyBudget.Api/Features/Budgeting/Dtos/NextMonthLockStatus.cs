namespace MyBudget.Features.Budgeting.Dtos;

/// <summary>
/// The Lock state of the (server-authoritative, UTC) next month for one user. <see cref="Locked"/> is true
/// for a manual or an automatic Lock; <see cref="LockedAuto"/> tells the two apart; <see cref="AutoLockEnabled"/>
/// is the user's standing preference.
/// </summary>
public sealed record NextMonthLockStatus(
    int Year, int Month, string MonthLabel, bool Locked, bool LockedAuto, bool AutoLockEnabled);
