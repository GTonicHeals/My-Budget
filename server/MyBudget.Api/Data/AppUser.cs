using Microsoft.AspNetCore.Identity;

namespace MyBudget.Data;

/// <summary>An account. Each user owns exactly one budget (the Budget owner is the user).</summary>
public class AppUser : IdentityUser
{
    public string? DisplayName { get; set; }
}
