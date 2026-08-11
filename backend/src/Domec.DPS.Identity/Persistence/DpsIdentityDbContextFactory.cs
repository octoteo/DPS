using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Domec.DPS.Identity.Persistence;

public sealed class DpsIdentityDbContextFactory : IDesignTimeDbContextFactory<DpsIdentityDbContext>
{
    public DpsIdentityDbContext CreateDbContext(string[] args)
    {
        var builder = new DbContextOptionsBuilder<DpsIdentityDbContext>();
        builder.UseSqlite("Data Source=identity-design.db");
        return new DpsIdentityDbContext(builder.Options);
    }
}
