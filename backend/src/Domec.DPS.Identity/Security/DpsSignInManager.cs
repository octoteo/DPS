using Domec.DPS.Identity.Model;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Domec.DPS.Identity.Security;

public sealed class DpsSignInManager(
    UserManager<DpsUser> userManager,
    IHttpContextAccessor contextAccessor,
    IUserClaimsPrincipalFactory<DpsUser> claimsFactory,
    IOptions<IdentityOptions> optionsAccessor,
    ILogger<SignInManager<DpsUser>> logger,
    IAuthenticationSchemeProvider schemes,
    IUserConfirmation<DpsUser> confirmation)
    : SignInManager<DpsUser>(
        userManager,
        contextAccessor,
        claimsFactory,
        optionsAccessor,
        logger,
        schemes,
        confirmation)
{
    public override async Task<bool> CanSignInAsync(DpsUser user)
    {
        if (user.IsDisabled)
        {
            return false;
        }

        return await base.CanSignInAsync(user).ConfigureAwait(false);
    }
}
