using System.Data;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Application.Recipes;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Recipes;
using SqlSugar;

namespace Domec.DPS.Tools.RecipeDependencyRepair;

/// <summary>
/// 检测并受控修复已发布配方的依赖快照不一致。
///
/// 不变量：
/// 1. 已发布（Published）的 recipe_versions 记录是生产追溯事实，本类绝不 UPDATE/覆盖其任何字段；
/// 2. 修复只能基于已发布源版本创建新修订，调用真实 IRecipeCompilationService 重新编译，
///    再由领域方法 RecipeVersion.Publish 发布新版本（新 contentHash、新依赖快照、新版本号）；
/// 3. 新版本的落库经过 IRecipeRepository 的乐观锁与 outbox 原子写入，不手写 contentHash。
/// </summary>
public sealed class RecipeDependencyRepairer(
    ISqlSugarClient database,
    IRecipeRepository repository,
    IRecipeCompilationService compilationService,
    IRuntimeVersionClock versionClock,
    TimeProvider timeProvider)
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public ValueTask<IReadOnlyList<RecipeDependencyFinding>> DetectAsync(
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rows = ReadRows();
        var maxRevisionByRecipe = rows
            .GroupBy(row => row.RecipeId)
            .ToDictionary(group => group.Key, group => group.Max(row => row.Revision));
        var makeDefaultByRecipe = rows
            .GroupBy(row => row.RecipeId)
            .ToDictionary(group => group.Key, group => group.Any(row => row.IsDefault));

        var findings = new List<RecipeDependencyFinding>();
        foreach (var row in rows)
        {
            if (!string.Equals(row.Lifecycle, nameof(RecipeLifecycle.Published), StringComparison.Ordinal))
            {
                continue;
            }

            var reasons = new List<string>();
            RecipeDefinition? definition = null;
            RecipeCompilationResult? publication = null;

            if (string.IsNullOrWhiteSpace(row.DefinitionJson))
            {
                reasons.Add("DefinitionMissing");
            }
            else
            {
                try
                {
                    definition = JsonSerializer.Deserialize<RecipeDefinition>(row.DefinitionJson, JsonOptions);
                    if (definition is null)
                    {
                        reasons.Add("DefinitionMissing");
                    }
                }
                catch (JsonException)
                {
                    reasons.Add("DefinitionJsonInvalid");
                }
            }

            if (string.IsNullOrWhiteSpace(row.PublicationJson))
            {
                reasons.Add("PublicationMissing");
            }
            else
            {
                try
                {
                    publication = JsonSerializer.Deserialize<RecipeCompilationResult>(row.PublicationJson, JsonOptions);
                    if (publication is null)
                    {
                        reasons.Add("PublicationMissing");
                    }
                }
                catch (JsonException)
                {
                    reasons.Add("PublicationJsonInvalid");
                }
            }

            if (definition is not null)
            {
                if (definition.FinishedMaterialId != row.FinishedMaterialId)
                {
                    reasons.Add("DefinitionFinishedMaterialMismatch");
                }
                if (definition.PackagingMaterialId != row.PackagingMaterialId)
                {
                    reasons.Add("DefinitionPackagingMaterialMismatch");
                }
            }

            if (publication is not null)
            {
                var dependencies = publication.Dependencies;
                if (dependencies.FinishedMaterial.MaterialId != row.FinishedMaterialId ||
                    (definition is not null &&
                     dependencies.FinishedMaterial.MaterialId != definition.FinishedMaterialId))
                {
                    reasons.Add("PublicationFinishedMaterialMismatch");
                }
                if (dependencies.PackagingMaterial.MaterialId != row.PackagingMaterialId ||
                    (definition is not null &&
                     dependencies.PackagingMaterial.MaterialId != definition.PackagingMaterialId))
                {
                    reasons.Add("PublicationPackagingMaterialMismatch");
                }
                if (!string.Equals(row.RowContentHash, publication.ContentHash, StringComparison.Ordinal))
                {
                    reasons.Add("ContentHashColumnMismatch");
                }
                if (!string.Equals(
                        row.RowEligibilityStatus,
                        publication.Eligibility.Status.ToString(),
                        StringComparison.Ordinal))
                {
                    reasons.Add("EligibilityColumnMismatch");
                }
                if (definition is not null)
                {
                    try
                    {
                        // 使用真实 RecipeCompiler 的纯函数语义复算已落库 publication 的内容哈希：
                        // 不读取当前物料/约束，只验证 definition+dependencies+siteConstraints+ruleSetVersion
                        // 与落库 contentHash 是否自洽，因此可识别旧版脚本“改了 JSON 却保留旧 hash”的假对齐。
                        var recompiled = RecipeCompiler.Compile(
                            definition,
                            publication.Dependencies,
                            publication.SiteConstraints,
                            publication.RuleSetVersion);
                        if (!string.Equals(recompiled.ContentHash, publication.ContentHash, StringComparison.Ordinal))
                        {
                            reasons.Add("PublicationContentHashMismatch");
                        }
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        reasons.Add("PublicationNotReproducible");
                    }
                }
            }

            if (reasons.Count == 0)
            {
                continue;
            }

            findings.Add(new RecipeDependencyFinding(
                row.RecipeVersionId,
                row.RecipeId,
                row.Revision,
                row.Code,
                row.Version,
                true,
                row.Revision == maxRevisionByRecipe[row.RecipeId],
                makeDefaultByRecipe[row.RecipeId],
                reasons.Distinct(StringComparer.Ordinal).ToArray(),
                row.FinishedMaterialId,
                row.PackagingMaterialId,
                definition?.FinishedMaterialId ?? Guid.Empty,
                definition?.PackagingMaterialId ?? Guid.Empty,
                publication?.ContentHash,
                row.RowContentHash));
        }
        return ValueTask.FromResult<IReadOnlyList<RecipeDependencyFinding>>(findings);
    }

    public async ValueTask<IReadOnlyList<RecipeRepairOutcome>> RepairAsync(
        IReadOnlyDictionary<Guid, RecipeRepairPlanEntry>? plan,
        bool apply,
        string actor,
        string reason,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(actor) || actor.Trim().Length > 128)
        {
            throw new ArgumentException("actor 必须为 1..128 个字符。", nameof(actor));
        }
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 512)
        {
            throw new ArgumentException("reason 必须为 1..512 个字符。", nameof(reason));
        }

        var findings = await DetectAsync(cancellationToken).ConfigureAwait(false);
        var outcomes = new List<RecipeRepairOutcome>(findings.Count + (plan?.Count ?? 0));
        foreach (var finding in findings)
        {
            cancellationToken.ThrowIfCancellationRequested();
            outcomes.Add(await RepairOneAsync(finding, plan, apply, actor.Trim(), reason.Trim(), cancellationToken)
                .ConfigureAwait(false));
        }

        if (plan is not null)
        {
            var detectedIds = findings.Select(finding => finding.RecipeVersionId).ToHashSet();
            var rows = ReadRows();
            var maxRevisionByRecipe = rows
                .GroupBy(row => row.RecipeId)
                .ToDictionary(group => group.Key, group => group.Max(row => row.Revision));
            var makeDefaultByRecipe = rows
                .GroupBy(row => row.RecipeId)
                .ToDictionary(group => group.Key, group => group.Any(row => row.IsDefault));

            foreach (var (recipeVersionId, entry) in plan)
            {
                if (detectedIds.Contains(recipeVersionId))
                {
                    continue;
                }
                cancellationToken.ThrowIfCancellationRequested();
                var row = rows.FirstOrDefault(item => item.RecipeVersionId == recipeVersionId);
                if (row is null)
                {
                    outcomes.Add(new RecipeRepairOutcome(
                        recipeVersionId,
                        Guid.Empty,
                        0,
                        entry.Code ?? string.Empty,
                        "Blocked",
                        null,
                        null,
                        null,
                        ["PlanRecipeVersionNotFound"],
                        "修复计划中的配方版本在当前数据库中不存在，已跳过。"));
                    continue;
                }

                var reasonCode = string.IsNullOrWhiteSpace(entry.Reason) ? "RepairPlanRequested" : entry.Reason;
                var planFinding = new RecipeDependencyFinding(
                    row.RecipeVersionId,
                    row.RecipeId,
                    row.Revision,
                    row.Code,
                    row.Version,
                    string.Equals(row.Lifecycle, nameof(RecipeLifecycle.Published), StringComparison.Ordinal),
                    row.Revision == maxRevisionByRecipe[row.RecipeId],
                    makeDefaultByRecipe[row.RecipeId],
                    reasonCode.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
                    row.FinishedMaterialId,
                    row.PackagingMaterialId,
                    Guid.Empty,
                    Guid.Empty,
                    null,
                    row.RowContentHash);
                outcomes.Add(await RepairOneAsync(planFinding, plan, apply, actor.Trim(), reason.Trim(), cancellationToken)
                    .ConfigureAwait(false));
            }
        }
        return outcomes;
    }

    private async ValueTask<RecipeRepairOutcome> RepairOneAsync(
        RecipeDependencyFinding finding,
        IReadOnlyDictionary<Guid, RecipeRepairPlanEntry>? plan,
        bool apply,
        string actor,
        string reason,
        CancellationToken cancellationToken)
    {
        if (!finding.IsLatestRevision)
        {
            if (finding.IsPublished && !ReadRows().Any(row => row.RecipeId == finding.RecipeId &&
                row.Revision > finding.Revision && row.Lifecycle == nameof(RecipeLifecycle.Published)))
            {
                return Outcome(finding, "Blocked",
                    "存在尚未发布的新修订，可能是人工草稿或上次修复中断。请在配方管理中核对并完成发布后重新扫描。",
                    Append(finding.Reasons, "PendingRevision"));
            }
            return Outcome(
                finding,
                "Superseded",
                "存在更新的修订版本；历史已发布版本保持不可变，不做自动修复。",
                finding.Reasons);
        }

        if (!finding.IsPublished)
        {
            return Outcome(
                finding,
                "SkippedNonPublished",
                "该配方版本不是已发布状态；本工具只自动修复已发布配方，其他生命周期请在配方管理中人工修订。",
                finding.Reasons);
        }

        var targetFinished = finding.ColumnFinishedMaterialId;
        var targetPackaging = finding.ColumnPackagingMaterialId;
        if (targetFinished == Guid.Empty || targetPackaging == Guid.Empty)
        {
            return Outcome(
                finding,
                "Blocked",
                "关系列缺少有效的成品/包装物料标识，无法确定修复目标。",
                Append(finding.Reasons, "TargetRelationMissing"));
        }
        if (plan is not null && plan.TryGetValue(finding.RecipeVersionId, out var planEntry))
        {
            if (!Guid.TryParse(planEntry.TargetFinishedMaterialId, out targetFinished) ||
                !Guid.TryParse(planEntry.TargetPackagingMaterialId, out targetPackaging) ||
                targetFinished == Guid.Empty ||
                targetPackaging == Guid.Empty)
            {
                return Outcome(
                    finding,
                    "Blocked",
                    "修复计划中的目标物料标识无效。",
                    Append(finding.Reasons, "InvalidRepairPlanTarget"));
            }
        }

        RecipeVersion? source;
        try
        {
            source = await repository.FindAsync(finding.RecipeVersionId, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is InvalidDataException or JsonException or ArgumentException)
        {
            return Outcome(
                finding,
                "Blocked",
                $"已发布源版本无法加载：{exception.Message}",
                Append(finding.Reasons, "SourceRecipeUnreadable"));
        }
        if (source is null)
        {
            return Outcome(
                finding,
                "Blocked",
                "未找到已发布源版本。",
                Append(finding.Reasons, "SourceRecipeNotFound"));
        }
        if (source.Lifecycle != RecipeLifecycle.Published || source.Version != finding.Version)
        {
            return Outcome(
                finding,
                "Blocked",
                "源配方版本已发生变化（生命周期或乐观锁版本不一致），请重新扫描后再执行。",
                Append(finding.Reasons, "RecipeVersionConflict"));
        }

        var correctedDefinition = source.Definition with
        {
            FinishedMaterialId = targetFinished,
            PackagingMaterialId = targetPackaging,
        };

        RecipeCompilationResult compilation;
        try
        {
            compilation = await compilationService.CompileAsync(correctedDefinition, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (DomainRuleException exception)
        {
            return Outcome(
                finding,
                "Blocked",
                $"真实配方编译器拒绝修订：{exception.Code} {exception.Message}",
                Append(finding.Reasons, $"CompilationFailed:{exception.Code}"));
        }

        if (compilation.HasBlockingIssues)
        {
            var codes = compilation.Issues
                .Where(issue => issue.Severity == RecipeValidationSeverity.Blocking)
                .Select(issue => issue.Code)
                .Distinct(StringComparer.Ordinal)
                .Order(StringComparer.Ordinal)
                .ToArray();
            return Outcome(
                finding,
                "Blocked",
                $"真实配方编译器报告阻断问题：{string.Join(", ", codes)}",
                Append(finding.Reasons, "CompilationBlocked"));
        }

        if (!apply)
        {
            return new RecipeRepairOutcome(
                finding.RecipeVersionId,
                finding.RecipeId,
                finding.Revision,
                finding.Code,
                "Planned",
                null,
                source.Revision + 1,
                compilation.ContentHash,
                finding.Reasons,
                "将创建新修订、经真实编译器重编译并发布；当前为演练模式，未写入任何数据。");
        }

        var now = timeProvider.GetUtcNow();
        RecipeVersion revision;
        try
        {
            revision = source.CreateRevision(Guid.NewGuid(), actor, now);
            if (finding.MakeDefault)
            {
                revision.SetDefault(true, now);
            }
        }
        catch (DomainRuleException exception)
        {
            return Outcome(
                finding,
                "Blocked",
                $"无法创建新修订：{exception.Code} {exception.Message}",
                Append(finding.Reasons, $"RevisionFailed:{exception.Code}"));
        }

        var persistedVersion = revision.Version;
        try
        {
            await repository.CreateRevisionAsync(
                source.Id,
                source.Version,
                revision,
                NextCursor(),
                cancellationToken).ConfigureAwait(false);

            revision.SaveDraft(correctedDefinition, RecipeLifecycle.ReviewReady, now);
            await repository.SaveDraftAsync(revision, persistedVersion, NextCursor(), cancellationToken)
                .ConfigureAwait(false);
            persistedVersion = revision.Version;

            revision.SaveDraft(correctedDefinition, RecipeLifecycle.Approved, now);
            await repository.SaveDraftAsync(revision, persistedVersion, NextCursor(), cancellationToken)
                .ConfigureAwait(false);
            persistedVersion = revision.Version;

            revision.Publish(compilation, actor, reason, now);
            await repository.PublishAsync(revision, persistedVersion, NextCursor(), cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is DomainRuleException or InvalidOperationException)
        {
            return Outcome(
                finding,
                "Blocked",
                $"受控修订写入失败：{exception.Message}",
                Append(finding.Reasons, "RepairWriteFailed"));
        }

        return new RecipeRepairOutcome(
            finding.RecipeVersionId,
            finding.RecipeId,
            source.Revision,
            finding.Code,
            "Repaired",
            revision.Id,
            revision.Revision,
            compilation.ContentHash,
            finding.Reasons,
            "已创建并发布新修订；原已发布版本保持不可变。");
    }

    private List<RawRecipeRow> ReadRows()
    {
        var table = database.Ado.GetDataTable(
            """
            SELECT recipe_version_id, recipe_id, revision, code, lifecycle, version,
                   finished_material_id, packaging_material_id, definition_json, publication_json,
                   content_hash, eligibility_status, is_default
            FROM recipe_versions
            ORDER BY recipe_id, revision, recipe_version_id;
            """);
        var rows = new List<RawRecipeRow>(table.Rows.Count);
        foreach (DataRow row in table.Rows)
        {
            rows.Add(new RawRecipeRow(
                ParseGuid(Value(row, "recipe_version_id")),
                ParseGuid(Value(row, "recipe_id")),
                ParseLong(Value(row, "revision")),
                Value(row, "code") ?? string.Empty,
                Value(row, "lifecycle") ?? string.Empty,
                ParseLong(Value(row, "version")),
                ParseGuid(Value(row, "finished_material_id")),
                ParseGuid(Value(row, "packaging_material_id")),
                Value(row, "definition_json"),
                Value(row, "publication_json"),
                Value(row, "content_hash"),
                Value(row, "eligibility_status"),
                ParseLong(Value(row, "is_default")) != 0));
        }
        return rows;
    }

    private RuntimeEventCursor NextCursor()
    {
        var (snapshotVersion, streamSequence) = versionClock.Advance();
        return new RuntimeEventCursor(versionClock.ServerEpoch, snapshotVersion, streamSequence);
    }

    private static RecipeRepairOutcome Outcome(
        RecipeDependencyFinding finding,
        string status,
        string message,
        IReadOnlyList<string> reasons) => new(
        finding.RecipeVersionId,
        finding.RecipeId,
        finding.Revision,
        finding.Code,
        status,
        null,
        null,
        null,
        reasons,
        message);

    private static IReadOnlyList<string> Append(IReadOnlyList<string> reasons, string reason) =>
        [.. reasons, reason];

    private static string? Value(DataRow row, string column)
    {
        var value = row[column];
        return value is null or DBNull ? null : Convert.ToString(value, CultureInfo.InvariantCulture);
    }

    private static Guid ParseGuid(string? value) =>
        Guid.TryParse(value, out var parsed) ? parsed : Guid.Empty;

    private static long ParseLong(string? value) =>
        long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed record RawRecipeRow(
        Guid RecipeVersionId,
        Guid RecipeId,
        long Revision,
        string Code,
        string Lifecycle,
        long Version,
        Guid FinishedMaterialId,
        Guid PackagingMaterialId,
        string? DefinitionJson,
        string? PublicationJson,
        string? RowContentHash,
        string? RowEligibilityStatus,
        bool IsDefault);
}
