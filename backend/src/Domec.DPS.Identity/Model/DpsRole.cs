using Microsoft.AspNetCore.Identity;

namespace Domec.DPS.Identity.Model;

public sealed class DpsRole : IdentityRole<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    public string? Description { get; set; }

    public bool IsSystemRole { get; set; }
}
