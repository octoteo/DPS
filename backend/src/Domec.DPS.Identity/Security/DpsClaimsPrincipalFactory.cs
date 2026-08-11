using System.Security.Claims;
using Domec.DPS.Identity.Model;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Identity.Security;

internal sealed class DpsClaimsPrincipalFactory(
    UserManager<DpsUser> userManager,
    RoleManager<DpsRole> roleManager,
    IOptions<IdentityOptions> optionsAccessor)
    : UserClaimsPrincipalFactory<DpsUser, DpsRole>(userManager, roleManager, optionsAccessor)
{
    protected override async Task<ClaimsIdentity> GenerateClaimsAsync(DpsUser user)
    {
        var identity = await base.GenerateClaimsAsync(user).ConfigureAwait(false);
        identity.AddClaim(new Claim("display_name", user.DisplayName));
        identity.AddClaim(new Claim("requires_password_change", user.RequiresPasswordChange ? "true" : "false"));
        return identity;
    }
}
