using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Domec.DPS.Domain.Recipes;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Recipes;

[SugarTable("recipe_versions")]
internal sealed class RecipeVersionEntity
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    [SugarColumn(ColumnName = "recipe_version_id", IsPrimaryKey = true)]
    public string RecipeVersionId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "recipe_id")]
    public string RecipeId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "revision")]
    public long Revision { get; set; }

    [SugarColumn(ColumnName = "code")]
    public string Code { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "code_normalized")]
    public string CodeNormalized { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "name")]
    public string Name { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "lifecycle")]
    public string Lifecycle { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "finished_material_id")]
    public string FinishedMaterialId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "packaging_material_id")]
    public string PackagingMaterialId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "nominal_packed_unit_weight_kg", IsNullable = true)]
    public decimal? NominalPackedUnitWeightKg { get; set; }

    [SugarColumn(ColumnName = "definition_json")]
    public string DefinitionJson { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "publication_json", IsNullable = true)]
    public string? PublicationJson { get; set; }

    [SugarColumn(ColumnName = "eligibility_status")]
    public string EligibilityStatus { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "content_hash", IsNullable = true)]
    public string? ContentHash { get; set; }

    [SugarColumn(ColumnName = "created_by")]
    public string CreatedBy { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "published_by", IsNullable = true)]
    public string? PublishedBy { get; set; }

    [SugarColumn(ColumnName = "publish_reason", IsNullable = true)]
    public string? PublishReason { get; set; }

    [SugarColumn(ColumnName = "version")]
    public long Version { get; set; }

    [SugarColumn(ColumnName = "created_at")]
    public string CreatedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "published_at", IsNullable = true)]
    public string? PublishedAt { get; set; }

    [SugarColumn(ColumnName = "is_default")]
    public bool IsDefault { get; set; }

    public static RecipeVersionEntity FromDomain(RecipeVersion recipe) => new()
    {
        RecipeVersionId = recipe.Id.ToString("D"),
        RecipeId = recipe.RecipeId.ToString("D"),
        Revision = recipe.Revision,
        Code = recipe.Definition.Code.Trim().ToUpperInvariant(),
        CodeNormalized = recipe.Definition.Code.Trim().ToUpperInvariant(),
        Name = recipe.Definition.Name.Trim(),
        Lifecycle = recipe.Lifecycle.ToString(),
        FinishedMaterialId = recipe.Definition.FinishedMaterialId.ToString("D"),
        PackagingMaterialId = recipe.Definition.PackagingMaterialId.ToString("D"),
        NominalPackedUnitWeightKg = recipe.Definition.NominalPackedUnitWeightKg,
        DefinitionJson = JsonSerializer.Serialize(recipe.Definition, JsonOptions),
        PublicationJson = recipe.Publication is null
            ? null
            : JsonSerializer.Serialize(recipe.Publication, JsonOptions),
        EligibilityStatus = (recipe.ProductionEligibility?.Status ?? ProductionEligibilityStatus.NotEvaluated).ToString(),
        ContentHash = recipe.ContentHash,
        CreatedBy = recipe.CreatedBy,
        PublishedBy = recipe.PublishedBy,
        PublishReason = recipe.PublishReason,
        Version = recipe.Version,
        CreatedAt = recipe.CreatedAt.ToString("O"),
        UpdatedAt = recipe.UpdatedAt.ToString("O"),
        PublishedAt = recipe.PublishedAt?.ToString("O"),
        IsDefault = recipe.IsDefault,
    };

    public RecipeVersion ToDomain()
    {
        var definition = JsonSerializer.Deserialize<RecipeDefinition>(DefinitionJson, JsonOptions)
            ?? throw new InvalidDataException($"RecipeVersion '{RecipeVersionId}' has no definition.");
        var publication = PublicationJson is null
            ? null
            : JsonSerializer.Deserialize<RecipeCompilationResult>(PublicationJson, JsonOptions)
              ?? throw new InvalidDataException($"RecipeVersion '{RecipeVersionId}' has an invalid publication.");
        return RecipeVersion.Rehydrate(
            Guid.Parse(RecipeVersionId),
            Guid.Parse(RecipeId),
            Revision,
            definition,
            Enum.Parse<RecipeLifecycle>(Lifecycle, ignoreCase: false),
            publication,
            CreatedBy,
            PublishedBy,
            PublishReason,
            Version,
            ParseDate(CreatedAt),
            ParseDate(UpdatedAt),
            PublishedAt is null ? null : ParseDate(PublishedAt),
            IsDefault);
    }

    private static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }
}
