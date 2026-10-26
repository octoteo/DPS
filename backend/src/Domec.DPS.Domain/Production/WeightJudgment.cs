using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Devices;

namespace Domec.DPS.Domain.Production;

public enum WeightVerdict
{
    Continue,
    Ng,
}

/// <summary>
/// 版本化 S1 重量判定策略（SITE-001）。未配置时判定 fail-closed，不得输出正常 CONTINUE。
/// </summary>
public sealed record WeightPolicyV1(string PolicyVersion, decimal TolerancePercent)
{
    public static WeightPolicyV1 Create(string policyVersion, decimal tolerancePercent)
    {
        if (string.IsNullOrWhiteSpace(policyVersion))
        {
            throw new DomainRuleException("InvalidWeightPolicy", "Weight policy version is required.");
        }
        if (tolerancePercent is <= 0 or > 100)
        {
            throw new DomainRuleException(
                "InvalidWeightPolicy",
                "Weight tolerance percent must be within (0, 100].");
        }
        return new WeightPolicyV1(policyVersion.Trim(), tolerancePercent);
    }
}

/// <summary>
/// 已通过设备证据核验的重量读数。质量、新鲜度与稳定标志由调用方从 DeviceValue 提取，
/// 判定引擎只在证据齐备时给出业务结论。
/// </summary>
public sealed record WeightEvidence(
    decimal WeightKg,
    string Unit,
    DeviceQuality Quality,
    DeviceFreshness Freshness,
    bool Stable,
    DateTimeOffset ObservedAt);

public abstract record WeightJudgmentOutcome
{
    /// <summary>判定成功：CONTINUE 或 NG，附带偏差与判定依据。</summary>
    public sealed record Judged(
        WeightVerdict Verdict,
        decimal DeviationKg,
        decimal DeviationPercent,
        string Reason) : WeightJudgmentOutcome;

    /// <summary>系统性不可判定：不得输出任何业务判定，进入 fail-closed 阻断。</summary>
    public sealed record NotJudgable(string Code, string Reason) : WeightJudgmentOutcome;
}

/// <summary>
/// 确定性重量判定引擎（INS-005/008/010）：
/// 基准与策略必须唯一解析，重量证据必须 Good + Fresh + Stable，否则一律不可判定。
/// </summary>
public static class WeightJudgment
{
    /// <summary>工业单箱包装物毛重物理合理下限（1克）。</summary>
    public const decimal MinPlausibleWeightKg = 0.001m;

    /// <summary>工业单箱包装物毛重物理合理上限（50吨）。</summary>
    public const decimal MaxPlausibleWeightKg = 50000m;

    public static WeightJudgmentOutcome Evaluate(
        decimal? nominalKg,
        WeightPolicyV1? policy,
        WeightEvidence evidence)
    {
        ArgumentNullException.ThrowIfNull(evidence);
        if (policy is null)
        {
            return new WeightJudgmentOutcome.NotJudgable(
                "WeightPolicyUnconfigured",
                "No versioned weight judgment policy is configured; production judgment stays fail-closed.");
        }
        if (nominalKg is null or <= 0)
        {
            return new WeightJudgmentOutcome.NotJudgable(
                "WeightBaselineMissing",
                "The frozen production snapshot does not contain a unique nominal packed unit weight.");
        }
        if (evidence.Quality != DeviceQuality.Good || evidence.Freshness != DeviceFreshness.Fresh || !evidence.Stable)
        {
            return new WeightJudgmentOutcome.NotJudgable(
                "WeightEvidenceInvalid",
                $"Weight evidence requires Good quality, Fresh freshness and a stable indication; got Quality={evidence.Quality}, Freshness={evidence.Freshness}, Stable={evidence.Stable}.");
        }
        if (evidence.WeightKg <= 0)
        {
            return new WeightJudgmentOutcome.NotJudgable(
                "WeightEvidenceInvalid",
                "Weight evidence must be a positive quantity.");
        }
        if (evidence.WeightKg < MinPlausibleWeightKg || evidence.WeightKg > MaxPlausibleWeightKg)
        {
            return new WeightJudgmentOutcome.NotJudgable(
                "WeightEvidenceInvalid",
                $"Weight evidence must be within [{MinPlausibleWeightKg}, {MaxPlausibleWeightKg}] kg; got {evidence.WeightKg}.");
        }
        if (nominalKg.Value < MinPlausibleWeightKg || nominalKg.Value > MaxPlausibleWeightKg)
        {
            return new WeightJudgmentOutcome.NotJudgable(
                "WeightBaselineMissing",
                $"Nominal packed unit weight must be within [{MinPlausibleWeightKg}, {MaxPlausibleWeightKg}] kg; got {nominalKg.Value}.");
        }

        var deviation = evidence.WeightKg - nominalKg.Value;
        decimal deviationPercent;
        try
        {
            // 先求比率避免直接乘以 100 造成极大值溢出
            var ratio = deviation / nominalKg.Value;
            // 超过 ±10000 倍（±1,000,000%）时直接饱和截断，避免舍入时溢出
            if (Math.Abs(ratio) > 10000m)
            {
                deviationPercent = ratio > 0 ? 1000000m : -1000000m;
            }
            else
            {
                deviationPercent = decimal.Round(ratio * 100m, 4, MidpointRounding.ToEven);
            }
        }
        catch (OverflowException)
        {
            return new WeightJudgmentOutcome.NotJudgable(
                "WeightEvidenceInvalid",
                $"Weight deviation calculation overflowed for evidence={evidence.WeightKg} kg and nominal={nominalKg.Value} kg.");
        }

        if (Math.Abs(deviationPercent) <= policy.TolerancePercent)
        {
            return new WeightJudgmentOutcome.Judged(
                WeightVerdict.Continue,
                decimal.Round(deviation, 4, MidpointRounding.ToEven),
                deviationPercent,
                $"Weight {evidence.WeightKg} {evidence.Unit} is within ±{policy.TolerancePercent}% of nominal {nominalKg} kg per policy {policy.PolicyVersion}.");
        }
        return new WeightJudgmentOutcome.Judged(
            WeightVerdict.Ng,
            decimal.Round(deviation, 4, MidpointRounding.ToEven),
            deviationPercent,
            $"Weight {evidence.WeightKg} {evidence.Unit} deviates {deviationPercent}% from nominal {nominalKg} kg and exceeds ±{policy.TolerancePercent}% per policy {policy.PolicyVersion}.");
    }
}
