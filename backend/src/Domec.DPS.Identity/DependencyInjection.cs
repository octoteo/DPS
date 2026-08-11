using Domec.DPS.Identity.Model;
using Domec.DPS.Identity.Persistence;
using Domec.DPS.Identity.Security;
using Domec.DPS.Identity.Sessions;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Identity;

public static class DependencyInjection
{
    public static IServiceCollection AddDpsIdentity(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<DpsIdentityOptions>()
            .Bind(configuration.GetSection(DpsIdentityOptions.SectionName))
            .Validate(options => !string.IsNullOrWhiteSpace(options.DatabasePath), "Identity DatabasePath is required.")
            .Validate(options => options.PasswordRequiredLength is >= 10 and <= 128,
                "PasswordRequiredLength must be between 10 and 128.")
            .Validate(options => options.MaxFailedAccessAttempts is >= 3 and <= 20,
                "MaxFailedAccessAttempts must be between 3 and 20.")
            .Validate(options => options.BusyTimeoutSeconds is >= 1 and <= 60,
                "Identity BusyTimeoutSeconds must be between 1 and 60.")
            .ValidateOnStart();

        services.AddDbContextFactory<DpsIdentityDbContext>((provider, builder) =>
        {
            var options = provider.GetRequiredService<Microsoft.Extensions.Options.IOptions<DpsIdentityOptions>>().Value;
            var path = Path.GetFullPath(options.DatabasePath, AppContext.BaseDirectory);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var connectionString = new SqliteConnectionStringBuilder
            {
                DataSource = path,
                Cache = SqliteCacheMode.Shared,
                Pooling = true,
                ForeignKeys = true,
                DefaultTimeout = options.BusyTimeoutSeconds,
            }.ToString();
            builder.UseSqlite(connectionString);
        });

        var identityOptions = configuration.GetSection(DpsIdentityOptions.SectionName).Get<DpsIdentityOptions>()
            ?? new DpsIdentityOptions();

        services.AddIdentityCore<DpsUser>(options =>
            {
                options.Password.RequiredLength = identityOptions.PasswordRequiredLength;
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = true;
                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = identityOptions.MaxFailedAccessAttempts;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(identityOptions.LockoutMinutes);
                options.User.RequireUniqueEmail = false;
                options.SignIn.RequireConfirmedAccount = false;
            })
            .AddRoles<DpsRole>()
            .AddSignInManager<DpsSignInManager>()
            .AddEntityFrameworkStores<DpsIdentityDbContext>()
            .AddDefaultTokenProviders();

        services.AddScoped<IUserClaimsPrincipalFactory<DpsUser>, DpsClaimsPrincipalFactory>();
        services.AddScoped<IDpsSessionStore, EfDpsSessionStore>();
        services.AddScoped<IDpsSessionPrincipalValidator, DpsSessionPrincipalValidator>();
        services.AddAuthentication(IdentityConstants.ApplicationScheme)
            .AddIdentityCookies();
        services.AddAuthorization();
        services.AddSingleton<IIdentityDatabaseMigrator, IdentityDatabaseMigrator>();
        return services;
    }
}
