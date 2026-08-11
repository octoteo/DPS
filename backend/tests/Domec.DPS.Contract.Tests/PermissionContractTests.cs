using System.Reflection;
using System.Text.RegularExpressions;
using Domec.DPS.Contracts;

namespace Domec.DPS.Contract.Tests;

public sealed class PermissionContractTests
{
    private static readonly Regex PermissionName = new(
        "^[A-Z][A-Za-z0-9]*\\.[A-Z][A-Za-z0-9]*$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    [Fact]
    public void Permission_claim_type_is_stable()
    {
        Assert.Equal("permission", Permissions.ClaimType);
    }

    [Fact]
    public void Permission_values_are_unique_and_ordinal()
    {
        Assert.Equal(
            Permissions.All.Count,
            Permissions.All.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(
            Permissions.All,
            permission => string.IsNullOrWhiteSpace(permission));
    }

    [Fact]
    public void Permission_values_follow_domain_action_naming()
    {
        foreach (string permission in Permissions.All)
        {
            Assert.Matches(PermissionName, permission);
            Assert.False(permission.Contains('/'));
            Assert.False(permission.Contains(' '));
        }
    }

    [Fact]
    public void Permission_catalog_contains_every_public_permission_constant_exactly_once()
    {
        string[] constants = typeof(Permissions)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral &&
                            field.FieldType == typeof(string) &&
                            field.Name != nameof(Permissions.ClaimType))
            .Select(field => (string)field.GetRawConstantValue()!)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] catalog = Permissions.All
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(constants, catalog);
    }
}
