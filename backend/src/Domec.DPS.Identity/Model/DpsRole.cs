using Microsoft.AspNetCore.Identity;

namespace Domec.DPS.Identity.Model;

public sealed class DpsRole : IdentityRole<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsSystemRole { get; set; }

    /// <summary>乐观并发版本（R14-b：Role.SavePermissions expectedVersion 载体）。</summary>
    public long RowVersion { get; set; } = 1;
}
