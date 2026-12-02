using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using MyBudget.Data;
using MyBudget.Features.Budgeting.Domain;
using MyBudget.Features.Sharing.Domain;
using MyBudget.Features.Sharing.Services;

namespace MyBudget.Features.Budgeting.Services;

/// <summary>
/// Owner-scoped category listing, first-run seeding of a sensible default set, and user
/// management (create / rename / recolor / archive). Categories are never deleted: archiving
/// hides one from pickers while every historical transaction, Cap and report keeps working,
/// since all references are by id. Callers pass the already-resolved Budget owner's user id.
/// </summary>
public sealed class CategoryService(
    IDbContextFactory<AppDbContext> dbFactory, IBudgetNotificationWriter? notifications = null)
{
    public async Task<List<Category>> GetActiveAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Categories
            .Where(c => c.UserId == userId && !c.IsArchived)
            .OrderBy(c => c.Kind)
            .ThenBy(c => c.Name)
            .ToListAsync(ct);
    }

    /// <summary>Every category the user owns, archived included; feeds the manage-categories UI.</summary>
    public async Task<List<Category>> GetAllAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        return await db.Categories
            .Where(c => c.UserId == userId)
            .OrderBy(c => c.Kind)
            .ThenBy(c => c.Name)
            .ToListAsync(ct);
    }

    // Colours are written into style attributes by the SPA, so only a plain #rgb / #rrggbb hex code
    // is kept; anything else is dropped (renders the default).
    private static readonly Regex HexColor =
        new("^#(?:[0-9A-Fa-f]{3}|[0-9A-Fa-f]{6})$", RegexOptions.CultureInvariant);

    private static string? NormalizeColor(string? colorHex) =>
        colorHex is not null && HexColor.IsMatch(colorHex.Trim()) ? colorHex.Trim() : null;

    /// <summary>
    /// Adds a category. Names are unique per user (case-insensitive, archived included).
    /// <paramref name="showWeekly"/> (the Budgets weekly view) only sticks for expense categories.
    /// </summary>
    public async Task<Category> CreateAsync(
        string userId, string name, CategoryKind kind, string? colorHex = null, bool showWeekly = false,
        string? actorUserId = null, CancellationToken ct = default)
    {
        name = NormalizeName(name);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        await EnsureNameAvailableAsync(db, userId, name, excludeId: null, ct);

        var category = new Category
        {
            UserId = userId, Name = name, Kind = kind, ColorHex = NormalizeColor(colorHex),
            ShowWeekly = showWeekly && kind == CategoryKind.Expense,
        };
        db.Categories.Add(category);
        await db.SaveChangesAsync(ct);
        await NotifyAsync(userId, actorUserId, BudgetNotificationKind.CategoryAdded, category.Id, category.Name, ct);
        return category;
    }

    /// <summary>
    /// Renames and/or recolors an owned category. <see cref="Category.Kind"/> is deliberately not
    /// editable: flipping Expense/Income would silently reclassify the category's entire history.
    /// Archive it and create a new one instead.
    /// <paramref name="showWeekly"/> null leaves the weekly-view flag as it is; it never turns on for income.
    /// </summary>
    public async Task UpdateAsync(
        string userId, int categoryId, string name, string? colorHex, bool? showWeekly = null,
        string? actorUserId = null, CancellationToken ct = default)
    {
        name = NormalizeName(name);
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var category = await GetOwnedAsync(db, userId, categoryId, ct);
        await EnsureNameAvailableAsync(db, userId, name, excludeId: categoryId, ct);

        var oldName = category.Name;
        category.Name = name;
        category.ColorHex = NormalizeColor(colorHex);
        if (showWeekly is { } weekly)
            category.ShowWeekly = weekly && category.Kind == CategoryKind.Expense;
        await db.SaveChangesAsync(ct);
        if (oldName != name)
            await NotifyAsync(userId, actorUserId, BudgetNotificationKind.CategoryRenamed, categoryId, oldName, ct);
    }

    /// <summary>
    /// Hides a category from pickers and future reports. Nothing is deleted; <see cref="RestoreAsync"/>
    /// brings it back at any time.
    /// </summary>
    public async Task ArchiveAsync(string userId, int categoryId, string? actorUserId = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var category = await GetOwnedAsync(db, userId, categoryId, ct);
        if (category.IsArchived)
            return;
        category.IsArchived = true;
        await db.SaveChangesAsync(ct);
        await NotifyAsync(userId, actorUserId, BudgetNotificationKind.CategoryArchived, categoryId, category.Name, ct);
    }

    public async Task RestoreAsync(string userId, int categoryId, string? actorUserId = null, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var category = await GetOwnedAsync(db, userId, categoryId, ct);
        if (!category.IsArchived)
            return;
        category.IsArchived = false;
        await db.SaveChangesAsync(ct);
        await NotifyAsync(userId, actorUserId, BudgetNotificationKind.CategoryRestored, categoryId, category.Name, ct);
    }

    /// <summary>
    /// Sets a category's zero-based <see cref="BudgetGroup"/> (Essentials/Lifestyle/Goals).
    /// Throws <see cref="CategoryException"/> for a category the user doesn't own.
    /// </summary>
    public async Task SetGroupAsync(string userId, int categoryId, BudgetGroup group, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var category = await GetOwnedAsync(db, userId, categoryId, ct);
        category.Group = group;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Turns the weekly-allowance line on/off for an owned category without touching its name or colour.
    /// Never turns on for income. Throws <see cref="CategoryException"/> for a category the user doesn't own.
    /// </summary>
    public async Task SetShowWeeklyAsync(string userId, int categoryId, bool showWeekly, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        var category = await GetOwnedAsync(db, userId, categoryId, ct);
        category.ShowWeekly = showWeekly && category.Kind == CategoryKind.Expense;
        await db.SaveChangesAsync(ct);
    }

    // The writer owns the joint/partner checks and never throws; with no actor the budget owner is the actor.
    private Task NotifyAsync(string ledgerUserId, string? actorUserId, BudgetNotificationKind kind,
        int categoryId, string categoryName, CancellationToken ct) =>
        notifications is null
            ? Task.CompletedTask
            : notifications.NotifyPlanChangeAsync(new PlanChange(
                ledgerUserId, actorUserId ?? ledgerUserId, kind, categoryId, categoryName), ct);

    private static string NormalizeName(string name)
    {
        name = (name ?? "").Trim();
        if (name.Length == 0)
            throw new CategoryException("Category name can't be empty.");
        if (name.Length > 50)
            throw new CategoryException("Category name is too long (50 characters max).");
        return name;
    }

    private static async Task<Category> GetOwnedAsync(
        AppDbContext db, string userId, int categoryId, CancellationToken ct)
        => await db.Categories.FirstOrDefaultAsync(c => c.Id == categoryId && c.UserId == userId, ct)
           ?? throw new CategoryException("That category doesn't exist.");

    /// <summary>
    /// Case-insensitive per-user uniqueness, archived included, otherwise restoring an archived
    /// "Groceries" would collide with a newer one. The (UserId, Name) index is non-unique, so this
    /// service check is the enforcement point and yields a friendly message instead of a DB error.
    /// </summary>
    private static async Task EnsureNameAvailableAsync(
        AppDbContext db, string userId, string name, int? excludeId, CancellationToken ct)
    {
        var clash = await db.Categories.FirstOrDefaultAsync(
            c => c.UserId == userId && c.Id != excludeId && c.Name.ToLower() == name.ToLower(), ct);
        if (clash is not null)
            throw new CategoryException(clash.IsArchived
                ? $"An archived category is already named \"{clash.Name}\"; restore it instead."
                : $"You already have a category named \"{clash.Name}\".");
    }

    /// <summary>
    /// Seeds a default category set the first time a user has none. Idempotent: a no-op once the
    /// user owns any category, so it is safe to call on every page load.
    /// </summary>
    public async Task EnsureDefaultsAsync(string userId, CancellationToken ct = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(ct);
        if (await db.Categories.AnyAsync(c => c.UserId == userId, ct))
            return;

        db.Categories.AddRange(
            new Category { UserId = userId, Name = "Salary", Kind = CategoryKind.Income, ColorHex = "#2E7D32", Icon = "payments" },
            new Category { UserId = userId, Name = "Other Income", Kind = CategoryKind.Income, ColorHex = "#66BB6A", Icon = "savings" },
            new Category { UserId = userId, Name = "Groceries", Kind = CategoryKind.Expense, ColorHex = "#1565C0", Icon = "shopping_cart", ShowWeekly = true },
            new Category { UserId = userId, Name = "Housing", Kind = CategoryKind.Expense, ColorHex = "#6A1B9A", Icon = "home" },
            new Category { UserId = userId, Name = "Utilities", Kind = CategoryKind.Expense, ColorHex = "#00838F", Icon = "bolt" },
            new Category { UserId = userId, Name = "Transport", Kind = CategoryKind.Expense, ColorHex = "#EF6C00", Icon = "directions_car" },
            new Category { UserId = userId, Name = "Dining", Kind = CategoryKind.Expense, ColorHex = "#C62828", Icon = "restaurant" },
            new Category { UserId = userId, Name = "Health", Kind = CategoryKind.Expense, ColorHex = "#AD1457", Icon = "favorite" },
            new Category { UserId = userId, Name = "Entertainment", Kind = CategoryKind.Expense, ColorHex = "#4527A0", Icon = "movie" },
            new Category { UserId = userId, Name = "Other", Kind = CategoryKind.Expense, ColorHex = "#546E7A", Icon = "category" });

        await db.SaveChangesAsync(ct);
    }
}
