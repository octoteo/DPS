using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Tools.RecipeDependencyRepair;

internal static class Program
{
    private const string DefaultActor = "system:recipe-dependency-repair";
    private const string DefaultReason =
        "受控修复：旧版物料导入遗留的配方依赖快照不一致，创建新修订并经真实编译器重新编译发布。";
    private static readonly JsonSerializerOptions PlanJsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<int> Main(string[] args)
    {
        if (args.Length == 0 || args.Contains("-h", StringComparer.Ordinal) ||
            args.Contains("--help", StringComparer.Ordinal))
        {
            PrintUsage();
            return 0;
        }

        string? databasePath = null;
        string? planPath = null;
        string? configPath = null;
        var apply = false;
        var actor = DefaultActor;
        var reason = DefaultReason;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--db":
                    databasePath = NextValue(args, ref index, "--db");
                    break;
                case "--plan":
                    planPath = NextValue(args, ref index, "--plan");
                    break;
                case "--config":
                    configPath = NextValue(args, ref index, "--config");
                    break;
                case "--actor":
                    actor = NextValue(args, ref index, "--actor");
                    break;
                case "--reason":
                    reason = NextValue(args, ref index, "--reason");
                    break;
                case "--apply":
                    apply = true;
                    break;
                default:
                    Console.Error.WriteLine($"未知参数：{args[index]}");
                    PrintUsage();
                    return 1;
            }
        }

        if (string.IsNullOrWhiteSpace(databasePath))
        {
            Console.Error.WriteLine("缺少 --db <production.db>。");
            return 1;
        }
        if (!File.Exists(databasePath))
        {
            Console.Error.WriteLine($"数据库不存在：{databasePath}");
            return 1;
        }
        if (string.IsNullOrWhiteSpace(actor) || actor.Trim().Length > 128)
        {
            Console.Error.WriteLine("--actor 必须为 1..128 个字符。");
            return 1;
        }
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 512)
        {
            Console.Error.WriteLine("--reason 必须为 1..512 个字符。");
            return 1;
        }

        var configuration = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(configPath))
        {
            if (!File.Exists(configPath))
            {
                Console.Error.WriteLine($"配置文件不存在：{configPath}");
                return 1;
            }
            using var document = JsonDocument.Parse(File.ReadAllText(configPath));
            FlattenConfiguration(document.RootElement, null, configuration);
        }

        Dictionary<Guid, RecipeRepairPlanEntry>? plan = null;
        if (!string.IsNullOrWhiteSpace(planPath))
        {
            if (!File.Exists(planPath))
            {
                Console.Error.WriteLine($"修复计划不存在：{planPath}");
                return 1;
            }
            try
            {
                var planDocument = JsonSerializer.Deserialize<RecipeRepairPlan>(
                    File.ReadAllText(planPath),
                    PlanJsonOptions);
                if (planDocument is null || planDocument.SchemaVersion != 1 || planDocument.Recipes is null)
                {
                    Console.Error.WriteLine("修复计划格式无效或 schemaVersion 不为 1。");
                    return 1;
                }
                plan = new Dictionary<Guid, RecipeRepairPlanEntry>();
                foreach (var entry in planDocument.Recipes)
                {
                    if (!Guid.TryParse(entry.RecipeVersionId, out var id))
                    {
                        Console.Error.WriteLine($"修复计划包含无效的 recipeVersionId：{entry.RecipeVersionId}");
                        return 1;
                    }
                    plan[id] = entry;
                }
            }
            catch (JsonException exception)
            {
                Console.Error.WriteLine($"修复计划无法解析：{exception.Message}");
                return 1;
            }
        }

        Console.WriteLine($"数据库：{Path.GetFullPath(databasePath)}");
        Console.WriteLine($"模式：{(apply ? "执行受控修订并发布（--apply）" : "只读检测/演练（未传 --apply）")}");
        if (plan is not null)
        {
            Console.WriteLine($"修复计划：{planPath}（{plan.Count} 条）");
        }

        using var provider = RecipeDependencyRepairHost.CreateProvider(databasePath, configuration);
        var repairer = provider.GetRequiredService<RecipeDependencyRepairer>();

        var findings = await repairer.DetectAsync().ConfigureAwait(false);
        Console.WriteLine($"检测到不一致的已发布配方版本：{findings.Count} 个。");
        foreach (var finding in findings)
        {
            Console.WriteLine(
                $"  - {finding.Code} rev={finding.Revision} id={finding.RecipeVersionId:D} " +
                $"latest={finding.IsLatestRevision} reasons={string.Join(',', finding.Reasons)}");
        }

        var outcomes = await repairer.RepairAsync(plan, apply, actor.Trim(), reason.Trim())
            .ConfigureAwait(false);
        foreach (var outcome in outcomes)
        {
            var newVersion = outcome.NewRecipeVersionId is null
                ? string.Empty
                : $" newVersionId={outcome.NewRecipeVersionId:D} newRev={outcome.NewRevision}";
            Console.WriteLine(
                $"  [{outcome.Status}] {outcome.Code} rev={outcome.SourceRevision} " +
                $"id={outcome.SourceRecipeVersionId:D}{newVersion} reasons={string.Join(',', outcome.Reasons)}");
            if (!string.IsNullOrWhiteSpace(outcome.Message))
            {
                Console.WriteLine($"      {outcome.Message}");
            }
        }

        if (plan is not null)
        {
            var nonPublishedPlanEntries = plan.Values
                .Count(entry => !string.Equals(entry.Lifecycle, "Published", StringComparison.Ordinal));
            if (nonPublishedPlanEntries > 0)
            {
                Console.WriteLine(
                    $"提示：修复计划中有 {nonPublishedPlanEntries} 条非已发布配方条目；" +
                    "本工具只自动修复已发布配方，其他生命周期请在配方管理中人工修订。");
            }
        }

        if (!apply)
        {
            Console.WriteLine("演练完成：未写入任何配方版本。确认无误后追加 --apply 执行。");
            return 0;
        }

        var blocked = outcomes.Count(outcome =>
            string.Equals(outcome.Status, "Blocked", StringComparison.Ordinal));
        Console.WriteLine(blocked == 0
            ? "受控修复完成。原已发布版本保持不可变，新修订已由真实编译器重新编译并发布。"
            : $"受控修复结束，但有 {blocked} 项被阻断；请按上一条原因处理后重新运行检测。");
        return blocked == 0 ? 0 : 2;
    }

    private static string NextValue(string[] args, ref int index, string option)
    {
        if (index + 1 >= args.Length)
        {
            throw new ArgumentException($"参数 {option} 缺少值。");
        }
        index++;
        return args[index];
    }

    private static void FlattenConfiguration(
        JsonElement element,
        string? prefix,
        Dictionary<string, string?> destination)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var key = string.IsNullOrEmpty(prefix) ? property.Name : $"{prefix}:{property.Name}";
                    FlattenConfiguration(property.Value, key, destination);
                }
                break;
            case JsonValueKind.Array:
                var arrayIndex = 0;
                foreach (var item in element.EnumerateArray())
                {
                    FlattenConfiguration(item, $"{prefix}:{arrayIndex}", destination);
                    arrayIndex++;
                }
                break;
            case JsonValueKind.String:
                if (prefix is not null)
                {
                    destination[prefix] = element.GetString();
                }
                break;
            case JsonValueKind.Number:
                if (prefix is not null)
                {
                    destination[prefix] = element.GetRawText();
                }
                break;
            case JsonValueKind.True:
            case JsonValueKind.False:
                if (prefix is not null)
                {
                    destination[prefix] = element.GetBoolean() ? "true" : "false";
                }
                break;
            case JsonValueKind.Null:
            case JsonValueKind.Undefined:
                if (prefix is not null)
                {
                    destination[prefix] = null;
                }
                break;
        }
    }

    private static void PrintUsage()
    {
        Console.WriteLine(
            """
            RecipeDependencyRepair — 已发布配方依赖快照受控修复工具（离线维护窗口使用）

            用法：
              RecipeDependencyRepair --db <production.db> [--config <appsettings.json>] [--plan <plan.json>] [--apply]
                                     [--actor <actor>] [--reason <reason>]

            行为：
              1. 只读扫描 Published 配方，比较关系列、definition_json、publication_json 与 content_hash；
                 并用真实 RecipeCompiler 复算已落库 publication 的内容哈希，识别“改 JSON 但保留旧 hash”。
              2. 默认演练不改库；传 --apply 后仅对最新修订的已发布配方执行：
                 已发布源版本 -> 创建新修订 -> 真实 IRecipeCompilationService 重新编译 -> 发布新版本。
                 原已发布版本的任何字段都不会被改写。
              3. --plan 可传入 rifeng_material_importer.py 生成的 <db>.recipe-repair-plan.json，
                 用于导入前关系列仍指向旧编码的存量库；不传时以已对齐的关系列为修复目标。
              4. --config 用于加载与生产 Server 相同的 Recipes:SiteConstraints 配置（托盘规格实时读库）。
                 务必在停止 Server 的维护窗口运行，避免绕过 Single Writer。
            """);
    }
}
