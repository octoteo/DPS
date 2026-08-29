using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Production;

public enum PalletRoute
{
    Upper,
    Lower,
}

/// <summary>
/// 版本化 S2 路由策略（SITE-005）：双域可用时的优先域。未配置时路由 fail-closed。
/// UPPER/LOWER 与 Robot1/Robot2/托盘区域的固定映射不受本策略与普通配方影响（RTE-007）。
/// </summary>
public sealed record RoutingPolicyV1(string PolicyVersion, PalletRoute Priority)
{
    public static RoutingPolicyV1 Create(string policyVersion, PalletRoute priority)
    {
        if (string.IsNullOrWhiteSpace(policyVersion))
        {
            throw new DomainRuleException("InvalidRoutingPolicy", "Routing policy version is required.");
        }
        return new RoutingPolicyV1(policyVersion.Trim(), priority);
    }
}

public abstract record RoutingDecisionOutcome
{
    /// <summary>路由决策成功：UPPER 或 LOWER，附带判定依据。</summary>
    public sealed record Decided(PalletRoute Route, string Reason) : RoutingDecisionOutcome;

    /// <summary>不可路由：不输出任何路由，进入 fail-closed 阻断。</summary>
    public sealed record NotRoutable(string Code, string Reason) : RoutingDecisionOutcome;
}

/// <summary>
/// 确定性路由判定引擎（RTE-003/006）：策略必须唯一解析，决策依据与输入一起可追溯。
/// 域可用性由活动托盘周期的固定层结构决定：Layer 2 = UPPER，Layer 1 = LOWER。
/// </summary>
public static class Routing
{
    public static RoutingDecisionOutcome Evaluate(
        RoutingPolicyV1? policy,
        IReadOnlyDictionary<PalletRoute, bool> availability)
    {
        ArgumentNullException.ThrowIfNull(availability);
        if (policy is null)
        {
            return new RoutingDecisionOutcome.NotRoutable(
                "RoutePolicyUnconfigured",
                "No versioned routing policy is configured; production routing stays fail-closed.");
        }
        var primary = policy.Priority;
        var secondary = primary == PalletRoute.Upper ? PalletRoute.Lower : PalletRoute.Upper;
        if (availability.TryGetValue(primary, out var primaryAvailable) && primaryAvailable)
        {
            return new RoutingDecisionOutcome.Decided(
                primary,
                $"Route {primary} selected by policy {policy.PolicyVersion} (primary domain available).");
        }
        if (availability.TryGetValue(secondary, out var secondaryAvailable) && secondaryAvailable)
        {
            return new RoutingDecisionOutcome.Decided(
                secondary,
                $"Route {secondary} selected by policy {policy.PolicyVersion} (primary {primary} unavailable, secondary available).");
        }
        return new RoutingDecisionOutcome.NotRoutable(
            "RouteDomainUnavailable",
            "Neither UPPER nor LOWER domain has available pallet positions; routing stays fail-closed.");
    }
}
