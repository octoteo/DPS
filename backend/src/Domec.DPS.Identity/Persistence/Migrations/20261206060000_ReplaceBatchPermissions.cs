using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Domec.DPS.Identity.Persistence.Migrations;

[DbContext(typeof(DpsIdentityDbContext))]
[Migration("20261206060000_ReplaceBatchPermissions")]
public sealed class ReplaceBatchPermissions : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql(
            """
            UPDATE role_claims SET ClaimValue = 'Label.Edit'
            WHERE ClaimType = 'permission' AND ClaimValue = 'Batch.Edit';
            UPDATE user_claims SET ClaimValue = 'Label.Edit'
            WHERE ClaimType = 'permission' AND ClaimValue = 'Batch.Edit';

            INSERT INTO role_claims (RoleId, ClaimType, ClaimValue)
            SELECT DISTINCT old.RoleId, 'permission', 'Production.Read' FROM role_claims old
            WHERE old.ClaimType = 'permission' AND old.ClaimValue = 'Batch.Read'
              AND NOT EXISTS (SELECT 1 FROM role_claims current WHERE current.RoleId = old.RoleId
                AND current.ClaimType = 'permission' AND current.ClaimValue = 'Production.Read');
            INSERT INTO user_claims (UserId, ClaimType, ClaimValue)
            SELECT DISTINCT old.UserId, 'permission', 'Production.Read' FROM user_claims old
            WHERE old.ClaimType = 'permission' AND old.ClaimValue = 'Batch.Read'
              AND NOT EXISTS (SELECT 1 FROM user_claims current WHERE current.UserId = old.UserId
                AND current.ClaimType = 'permission' AND current.ClaimValue = 'Production.Read');

            DELETE FROM role_claims WHERE ClaimType = 'permission' AND ClaimValue = 'Batch.Read';
            DELETE FROM user_claims WHERE ClaimType = 'permission' AND ClaimValue = 'Batch.Read';
            """);
    }

    protected override void Down(MigrationBuilder migrationBuilder) =>
        throw new NotSupportedException("请使用升级前的双库备份恢复旧版权限与生产数据。");
}
