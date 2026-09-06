using Microsoft.AspNetCore.Identity;

namespace Domec.DPS.Identity.Model;

public sealed class DpsUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = string.Empty;

    public bool RequiresPasswordChange { get; set; } = true;

    public bool IsDisabled { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>乐观并发版本（R14-b：管理命令 expectedVersion 载体）。</summary>
    public long RowVersion { get; set; } = 1;
}
