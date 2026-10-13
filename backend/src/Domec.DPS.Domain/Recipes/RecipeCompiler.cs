using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Domec.DPS.Domain.Common;

namespace Domec.DPS.Domain.Recipes;

public static class DeterministicLayoutGenerator
{
    public static IReadOnlyList<LayerPattern> Generate(AutoLayoutRequest request)
    {
        RequirePositive(request.PalletLengthMm, nameof(request.PalletLengthMm));
        RequirePositive(request.PalletWidthMm, nameof(request.PalletWidthMm));
        RequirePositive(request.BoxLengthMm, nameof(request.BoxLengthMm));
        RequirePositive(request.BoxWidthMm, nameof(request.BoxWidthMm));
        if (request.GapMm < 0)
        {
            throw new DomainRuleException("InvalidLayoutGap", "GapMm must be non-negative.");
        }

        var labelFace = Required(request.LabelFace, "LabelFace", 32);
        if (request.TargetBoxesPerLayer is < 1 or > 100)
            throw new DomainRuleException("InvalidTargetBoxesPerLayer", "目标每层箱数必须在 1～100 之间。");
        var candidates = new[]
        {
            Grid("GRID-0", request.PalletLengthMm, request.PalletWidthMm,
                request.BoxLengthMm, request.BoxWidthMm, request.GapMm, BoxRotation.Deg0, labelFace),
            Grid("GRID-90", request.PalletLengthMm, request.PalletWidthMm,
                request.BoxWidthMm, request.BoxLengthMm, request.GapMm, BoxRotation.Deg90, labelFace),
            OrthogonalRows(request, labelFace),
            OrthogonalColumns(request, labelFace),
            PerimeterRows(request, labelFace),
            PerimeterColumns(request, labelFace),
        };

        return candidates
            .Where(candidate => candidate.Placements.Count > 0)
            .Where(candidate => request.TargetBoxesPerLayer is null || candidate.Placements.Count >= request.TargetBoxesPerLayer)
            .Select(candidate => Center(candidate with { Placements = request.TargetBoxesPerLayer is { } target ? candidate.Placements.Take(target).ToArray() : candidate.Placements }, request))
            .OrderByDescending(candidate => candidate.Placements.Count)
            .ThenBy(candidate => BlankArea(candidate, request))
            .ThenBy(candidate => CenterOffset(candidate, request))
            .ThenBy(candidate => candidate.Key, StringComparer.Ordinal)
            .ToArray();
    }

    private static LayerPattern Grid(
        string key,
        decimal palletLength,
        decimal palletWidth,
        decimal footprintLength,
        decimal footprintWidth,
        decimal gap,
        BoxRotation rotation,
        string labelFace)
    {
        var columns = (int)Math.Floor((palletLength + gap) / (footprintLength + gap));
        var rows = (int)Math.Floor((palletWidth + gap) / (footprintWidth + gap));
        var placements = new List<BoxPlacement>(Math.Max(0, rows * columns));
        var sequence = 1;
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                placements.Add(new BoxPlacement(
                    DeterministicId(key, sequence),
                    sequence,
                    footprintLength / 2 + column * (footprintLength + gap),
                    footprintWidth / 2 + row * (footprintWidth + gap),
                    rotation,
                    labelFace));
                sequence++;
            }
        }

        return new LayerPattern(key, placements);
    }

    private static LayerPattern OrthogonalRows(AutoLayoutRequest request, string labelFace)
    {
        const string key = "ORTHO-ROWS-0-90";
        var primaryRows = Count(request.PalletWidthMm, request.BoxWidthMm, request.GapMm);
        List<BoxPlacement> best = [];
        for (var split = 1; split <= primaryRows; split++)
        {
            var placements = new List<BoxPlacement>();
            AddRegion(
                placements,
                key,
                0,
                0,
                request.PalletLengthMm,
                split * request.BoxWidthMm + (split - 1) * request.GapMm,
                request.BoxLengthMm,
                request.BoxWidthMm,
                request.GapMm,
                BoxRotation.Deg0,
                labelFace);
            var rotatedStartY = split * (request.BoxWidthMm + request.GapMm);
            AddRegion(
                placements,
                key,
                0,
                rotatedStartY,
                request.PalletLengthMm,
                request.PalletWidthMm - rotatedStartY,
                request.BoxWidthMm,
                request.BoxLengthMm,
                request.GapMm,
                BoxRotation.Deg90,
                labelFace);
            if (placements.Any(item => item.Rotation == BoxRotation.Deg0) &&
                placements.Any(item => item.Rotation == BoxRotation.Deg90) &&
                IsBetter(placements, best))
            {
                best = placements;
            }
        }
        return new LayerPattern(key, best);
    }

    private static LayerPattern OrthogonalColumns(AutoLayoutRequest request, string labelFace)
    {
        const string key = "ORTHO-COLUMNS-0-90";
        var primaryColumns = Count(request.PalletLengthMm, request.BoxLengthMm, request.GapMm);
        List<BoxPlacement> best = [];
        for (var split = 1; split <= primaryColumns; split++)
        {
            var placements = new List<BoxPlacement>();
            AddRegion(
                placements,
                key,
                0,
                0,
                split * request.BoxLengthMm + (split - 1) * request.GapMm,
                request.PalletWidthMm,
                request.BoxLengthMm,
                request.BoxWidthMm,
                request.GapMm,
                BoxRotation.Deg0,
                labelFace);
            var rotatedStartX = split * (request.BoxLengthMm + request.GapMm);
            AddRegion(
                placements,
                key,
                rotatedStartX,
                0,
                request.PalletLengthMm - rotatedStartX,
                request.PalletWidthMm,
                request.BoxWidthMm,
                request.BoxLengthMm,
                request.GapMm,
                BoxRotation.Deg90,
                labelFace);
            if (placements.Any(item => item.Rotation == BoxRotation.Deg0) &&
                placements.Any(item => item.Rotation == BoxRotation.Deg90) &&
                IsBetter(placements, best))
            {
                best = placements;
            }
        }
        return new LayerPattern(key, best);
    }

    private static void AddRegion(
        List<BoxPlacement> placements,
        string key,
        decimal originX,
        decimal originY,
        decimal regionLength,
        decimal regionWidth,
        decimal footprintLength,
        decimal footprintWidth,
        decimal gap,
        BoxRotation rotation,
        string labelFace)
    {
        var columns = Count(regionLength, footprintLength, gap);
        var rows = Count(regionWidth, footprintWidth, gap);
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var sequence = placements.Count + 1;
                placements.Add(new BoxPlacement(
                    DeterministicId(key, sequence),
                    sequence,
                    originX + footprintLength / 2 + column * (footprintLength + gap),
                    originY + footprintWidth / 2 + row * (footprintWidth + gap),
                    rotation,
                    labelFace));
            }
        }
    }

    private static LayerPattern PerimeterRows(AutoLayoutRequest request, string labelFace)
    {
        const string key = "PERIMETER-ROWS";
        var boxes = new List<BoxPlacement>();
        var rowWidth = Count(request.PalletLengthMm, request.BoxWidthMm, request.GapMm) * (request.BoxWidthMm + request.GapMm) - request.GapMm;
        var middleRows = Count(request.PalletWidthMm - 2 * request.BoxLengthMm - 2 * request.GapMm, request.BoxWidthMm, request.GapMm);
        var middleHeight = middleRows * (request.BoxWidthMm + request.GapMm) - (middleRows > 0 ? request.GapMm : 0);
        var totalHeight = 2 * request.BoxLengthMm + middleHeight + (middleRows > 0 ? 2 * request.GapMm : request.GapMm);
        if (totalHeight > request.PalletWidthMm) return new(key, boxes);
        AddRegion(boxes, key, (request.PalletLengthMm - rowWidth) / 2, 0, rowWidth, request.BoxLengthMm, request.BoxWidthMm, request.BoxLengthMm, request.GapMm, BoxRotation.Deg90, labelFace);
        if (middleRows > 0)
        {
            var middleWidth = Count(request.PalletLengthMm, request.BoxLengthMm, request.GapMm) * (request.BoxLengthMm + request.GapMm) - request.GapMm;
            AddRegion(boxes, key, (request.PalletLengthMm - middleWidth) / 2, request.BoxLengthMm + request.GapMm, middleWidth, middleHeight, request.BoxLengthMm, request.BoxWidthMm, request.GapMm, BoxRotation.Deg0, labelFace);
        }
        AddRegion(boxes, key, (request.PalletLengthMm - rowWidth) / 2, totalHeight - request.BoxLengthMm, rowWidth, request.BoxLengthMm, request.BoxWidthMm, request.BoxLengthMm, request.GapMm, BoxRotation.Deg90, labelFace);
        return new(key, boxes);
    }

    private static LayerPattern PerimeterColumns(AutoLayoutRequest request, string labelFace)
    {
        var transposed = PerimeterRows(request with { PalletLengthMm = request.PalletWidthMm, PalletWidthMm = request.PalletLengthMm }, labelFace);
        const string key = "PERIMETER-COLUMNS";
        return new(key, transposed.Placements.Select(p => p with
        {
            PlacementId = DeterministicId(key, p.Sequence), XMm = p.YMm, YMm = p.XMm,
            Rotation = p.Rotation == BoxRotation.Deg0 ? BoxRotation.Deg90 : BoxRotation.Deg0,
        }).ToArray());
    }

    private static decimal BlankArea(LayerPattern pattern, AutoLayoutRequest request)
    {
        var boxes = pattern.Placements.Select(p => RecipeGeometry.Bounds(p, request.BoxLengthMm, request.BoxWidthMm)).ToArray();
        return (boxes.Max(b => b.Right) - boxes.Min(b => b.Left)) * (boxes.Max(b => b.Top) - boxes.Min(b => b.Bottom)) - boxes.Sum(b => b.Area);
    }

    private static decimal CenterOffset(LayerPattern pattern, AutoLayoutRequest request)
    {
        var dx = pattern.Placements.Average(p => p.XMm) - request.PalletLengthMm / 2;
        var dy = pattern.Placements.Average(p => p.YMm) - request.PalletWidthMm / 2;
        return dx * dx + dy * dy;
    }

    private static LayerPattern Center(LayerPattern pattern, AutoLayoutRequest request)
    {
        var boxes = pattern.Placements.Select(p => RecipeGeometry.Bounds(p, request.BoxLengthMm, request.BoxWidthMm)).ToArray();
        var dx = (request.PalletLengthMm - boxes.Max(b => b.Right) - boxes.Min(b => b.Left)) / 2;
        var dy = (request.PalletWidthMm - boxes.Max(b => b.Top) - boxes.Min(b => b.Bottom)) / 2;
        return pattern with { Placements = pattern.Placements.Select(p => p with { XMm = p.XMm + dx, YMm = p.YMm + dy }).ToArray() };
    }

    public static LayerPattern? WithOutwardLabels(LayerPattern pattern, decimal length, decimal width)
    {
        var footprints = pattern.Placements.Select(p => RecipeGeometry.Bounds(p, length, width)).ToArray();
        var placements = new List<BoxPlacement>();
        for (var i = 0; i < footprints.Length; i++)
        {
            var box = pattern.Placements[i];
            var exposed = RecipeGeometry.ExposedDirections(footprints[i], footprints, i);
            if (exposed.Count > 0 && !exposed.Contains(RecipeGeometry.LabelDirection(box)))
            {
                box = box with { Rotation = (BoxRotation)(((int)box.Rotation + 180) % 360) };
                if (!exposed.Contains(RecipeGeometry.LabelDirection(box))) return null;
            }
            placements.Add(box);
        }
        return pattern with { Placements = placements };
    }

    private static int Count(decimal available, decimal footprint, decimal gap) =>
        available <= 0 ? 0 : Math.Max(0, (int)Math.Floor((available + gap) / (footprint + gap)));

    private static bool IsBetter(List<BoxPlacement> candidate, List<BoxPlacement> current) =>
        candidate.Count > current.Count;

    private static Guid DeterministicId(string key, int sequence)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{key}:{sequence}"));
        return new Guid(bytes.AsSpan(0, 16));
    }

    private static void RequirePositive(decimal value, string field)
    {
        if (value <= 0 || value > 100_000)
        {
            throw new DomainRuleException($"Invalid{field}", $"{field} must be within 0..100000 mm.");
        }
    }

    private static string Required(string value, string field, int maximumLength)
    {
        var normalized = value.Trim();
        if (normalized.Length is 0 || normalized.Length > maximumLength)
        {
            throw new DomainRuleException($"Invalid{field}", $"{field} must contain 1..{maximumLength} characters.");
        }

        return normalized;
    }
}

public static class RecipeCompiler
{
    public const decimal NominalPalletLengthMm = 1400m;
    public const decimal NominalPalletWidthMm = 1200m;

    private static readonly JsonSerializerOptions CanonicalJson = new(JsonSerializerDefaults.Web);

    public static RecipeCompilationResult Compile(
        RecipeDefinition definition,
        RecipeDependencySnapshot dependencies,
        RecipeSiteConstraints siteConstraints,
        string ruleSetVersion,
        string? historicalRuleSetVersion = null)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(dependencies);
        ArgumentNullException.ThrowIfNull(siteConstraints);
        var normalizedRuleSetVersion = Required(ruleSetVersion, "RuleSetVersion", 64);
        var issues = new List<RecipeValidationIssue>();
        if (historicalRuleSetVersion is not null && historicalRuleSetVersion != normalizedRuleSetVersion)
            Block(issues, "RecipeRuleSetRevalidationRequired", "publication.ruleSetVersion", "历史发布规则已变化，请创建新修订并重新验证发布。");

        ValidateDefinition(definition, issues);
        ValidateDependencies(definition, dependencies, issues);

        var palletLength = siteConstraints.PalletSpecification?.UsableLengthMm ?? NominalPalletLengthMm;
        var palletWidth = siteConstraints.PalletSpecification?.UsableWidthMm ?? NominalPalletWidthMm;
        ValidatePatterns(definition, dependencies.PackagingMaterial, palletLength, palletWidth, siteConstraints, issues);
        ValidateSiteConstraints(siteConstraints, issues);

        var layout = Expand(definition, dependencies.PackagingMaterial.HeightMm, palletLength, palletWidth, issues);
        ValidatePalletLimits(definition, dependencies.PackagingMaterial, layout, siteConstraints, issues);
        ValidatePhysicalLayout(definition, dependencies.PackagingMaterial, layout, siteConstraints, issues);

        var blockingCodes = issues
            .Where(issue => issue.Severity == RecipeValidationSeverity.Blocking)
            .Select(issue => issue.Code)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var notEvaluatedCodes = issues
            .Where(issue => issue.Severity == RecipeValidationSeverity.NotEvaluated)
            .Select(issue => issue.Code)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        var eligibility = blockingCodes.Length > 0
            ? new ProductionEligibility(ProductionEligibilityStatus.Ineligible, blockingCodes)
            : notEvaluatedCodes.Length > 0
                ? new ProductionEligibility(ProductionEligibilityStatus.NotEvaluated, notEvaluatedCodes)
                : new ProductionEligibility(ProductionEligibilityStatus.Eligible, []);
        var orderedIssues = issues
            .OrderBy(issue => issue.Severity)
            .ThenBy(issue => issue.Code, StringComparer.Ordinal)
            .ThenBy(issue => issue.Path, StringComparer.Ordinal)
            .ToArray();
        var hash = ComputeHash(definition, dependencies, siteConstraints, normalizedRuleSetVersion, layout, eligibility);
        return new RecipeCompilationResult(
            layout,
            dependencies,
            siteConstraints,
            normalizedRuleSetVersion,
            orderedIssues,
            eligibility,
            hash);
    }

    private static void ValidateDefinition(RecipeDefinition definition, List<RecipeValidationIssue> issues)
    {
        AddRequired(definition.Code, "RecipeCode", 64, "code", issues);
        AddRequired(definition.Name, "RecipeName", 128, "name", issues);
        if (definition.FinishedMaterialId == Guid.Empty)
        {
            Block(issues, "FinishedMaterialRequired", "finishedMaterialId", "Finished Material is required.");
        }
        if (definition.PackagingMaterialId == Guid.Empty)
        {
            Block(issues, "PackagingMaterialRequired", "packagingMaterialId", "Packaging Material is required.");
        }
        if (definition.NominalPackedUnitWeightKg is <= 0 or > 100_000)
        {
            Block(issues, "InvalidNominalPackedUnitWeight", "nominalPackedUnitWeightKg",
                "Nominal packed unit weight must be positive when configured.");
        }
        if (definition.Patterns.Count == 0)
        {
            Block(issues, "LayerPatternRequired", "patterns", "At least one LayerPattern is required.");
        }
        if (definition.LayerRule.LayerCount is < 1 or > 200)
        {
            Block(issues, "InvalidLayerCount", "layerRule.layerCount", "LayerCount must be within 1..200.");
        }

        var duplicateKeys = definition.Patterns
            .GroupBy(pattern => pattern.Key.Trim(), StringComparer.Ordinal)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key);
        foreach (var duplicate in duplicateKeys)
        {
            Block(issues, "LayerPatternKeyConflict", "patterns", $"LayerPattern key '{duplicate}' is duplicated.");
        }
    }

    private static void ValidateDependencies(
        RecipeDefinition definition,
        RecipeDependencySnapshot dependencies,
        List<RecipeValidationIssue> issues)
    {
        var finished = dependencies.FinishedMaterial;
        var packaging = dependencies.PackagingMaterial;
        var capability = dependencies.OperationalCapability;
        if (finished.MaterialId != definition.FinishedMaterialId ||
            !string.Equals(finished.Kind, "FinishedGoods", StringComparison.Ordinal) ||
            !string.Equals(finished.Status, "Active", StringComparison.Ordinal))
        {
            Block(issues, "ActiveFinishedMaterialRequired", "finishedMaterialId",
                "The frozen Finished Material must match the Recipe and be Active FinishedGoods.");
        }
        if (packaging.MaterialId != definition.PackagingMaterialId ||
            !string.Equals(packaging.Kind, "Packaging", StringComparison.Ordinal) ||
            !string.Equals(packaging.Status, "Active", StringComparison.Ordinal) ||
            !packaging.EnabledForPalletizing)
        {
            Block(issues, "EligiblePackagingMaterialRequired", "packagingMaterialId",
                "The frozen Packaging Material must match the Recipe, be Active and enabled for palletizing.");
        }

        if (packaging.LengthMm <= 0 || packaging.WidthMm <= 0 || packaging.HeightMm <= 0)
        {
            Block(issues, "InvalidPackagingDimensions", "dependencies.packagingMaterial",
                "Frozen Packaging dimensions must be positive.");
            return;
        }

        var (horizontalA, horizontalB) = string.Equals(
            capability.DimensionPolicy,
            "NormalizedHorizontalSides",
            StringComparison.Ordinal)
            ? (Math.Max(packaging.LengthMm, packaging.WidthMm), Math.Min(packaging.LengthMm, packaging.WidthMm))
            : (packaging.LengthMm, packaging.WidthMm);
        if (horizontalA < capability.MinLengthMm || horizontalA > capability.MaxLengthMm ||
            horizontalB < capability.MinWidthMm || horizontalB > capability.MaxWidthMm ||
            packaging.HeightMm < capability.MinHeightMm || packaging.HeightMm > capability.MaxHeightMm)
        {
            Block(issues, "PackagingDimensionsOutsideOperationalCapability", "dependencies.operationalCapability",
                "Packaging dimensions are outside the frozen Operational Capability revision.");
        }
    }

    private static void ValidatePatterns(
        RecipeDefinition definition,
        PackagingMaterialRevisionSnapshot packaging,
        decimal palletLength,
        decimal palletWidth,
        RecipeSiteConstraints siteConstraints,
        List<RecipeValidationIssue> issues)
    {
        foreach (var pattern in definition.Patterns.OrderBy(item => item.Key, StringComparer.Ordinal))
        {
            AddRequired(pattern.Key, "LayerPatternKey", 32, "patterns.key", issues);
            if (pattern.Placements.Count == 0)
            {
                Block(issues, "BoxPlacementRequired", $"patterns.{pattern.Key}.placements",
                    "Every LayerPattern requires at least one BoxPlacement.");
                continue;
            }

            var orderedSequences = pattern.Placements.Select(item => item.Sequence).Order().ToArray();
            var expectedSequences = Enumerable.Range(1, pattern.Placements.Count).ToArray();
            if (!orderedSequences.SequenceEqual(expectedSequences))
            {
                Block(issues, "LayerSequenceInvalid", $"patterns.{pattern.Key}.placements",
                    "Layer placement Sequence must be unique and continuous from 1.");
            }
            if (pattern.Placements.Select(item => item.PlacementId).Distinct().Count() != pattern.Placements.Count)
            {
                Block(issues, "PlacementIdConflict", $"patterns.{pattern.Key}.placements",
                    "PlacementId must be unique within a LayerPattern.");
            }

            var placements = pattern.Placements.OrderBy(item => item.Sequence).ThenBy(item => item.PlacementId).ToArray();
            for (var index = 0; index < placements.Length; index++)
            {
                var current = placements[index];
                if (!Enum.IsDefined(current.Rotation))
                {
                    Block(issues, "UnsupportedBoxRotation", $"patterns.{pattern.Key}.placements[{index}].rotation",
                        "Rotation must be 0, 90, 180 or 270 degrees.");
                    continue;
                }
                var bounds = Bounds(current, packaging);
                if (bounds.Left < 0 || bounds.Bottom < 0 || bounds.Right > palletLength || bounds.Top > palletWidth)
                {
                    Block(issues, "PlacementOutsideNominalPallet", $"patterns.{pattern.Key}.placements[{index}]",
                        "Placement footprint crosses the configured or nominal pallet boundary.");
                }
                if (string.IsNullOrWhiteSpace(current.LabelFace))
                {
                    Block(issues, "LabelFaceRequired", $"patterns.{pattern.Key}.placements[{index}].labelFace",
                        "LabelFace is required.");
                }
                else if (!string.IsNullOrEmpty(packaging.LabelFace) &&
                    !string.Equals(current.LabelFace, packaging.LabelFace, StringComparison.OrdinalIgnoreCase))
                {
                    Block(issues, "LabelFaceInconsistentWithMaterial", $"patterns.{pattern.Key}.placements[{index}].labelFace",
                        $"箱位 #{current.Sequence} 的贴标面 '{current.LabelFace}' 与包装箱物料物理贴标面 '{packaging.LabelFace}' 不一致，必须严格保持整批物理一致。");
                }
                else if (siteConstraints.GripperAndLabelRulesVersion is not null &&
                    !siteConstraints.AllowedLabelFaces.Contains(current.LabelFace))
                {
                    Block(issues, "LabelFaceNotAllowed", $"patterns.{pattern.Key}.placements[{index}].labelFace",
                        "LabelFace is not allowed by the frozen site rule version.");
                }

                for (var otherIndex = index + 1; otherIndex < placements.Length; otherIndex++)
                {
                    if (Overlaps(bounds, Bounds(placements[otherIndex], packaging)))
                    {
                        Block(issues, "PlacementOverlap", $"patterns.{pattern.Key}.placements",
                            $"Placements {current.Sequence} and {placements[otherIndex].Sequence} overlap.");
                    }
                }
            }
        }
    }

    private static void ValidateSiteConstraints(
        RecipeSiteConstraints siteConstraints,
        List<RecipeValidationIssue> issues)
    {
        if (siteConstraints.GripperAndLabelRulesVersion is null ||
            siteConstraints.MinimumSupportRatio is null ||
            siteConstraints.MaximumCenterOfMassOffsetMm is null)
        {
            NotEvaluated(issues, "SITE-008", "siteConstraints",
                "Gripper, label, support and center-of-mass constraints are not frozen.");
        }
        if (siteConstraints.MinimumBoxGapMm is null)
            NotEvaluated(issues, "SITE-022", "siteConstraints.minimumBoxGapMm", "最小箱间间隙及抓具释放、退出空间尚未确认。");
        if (siteConstraints.PalletSpecification is null)
        {
            NotEvaluated(issues, "SITE-009", "siteConstraints.palletSpecification",
                "Usable pallet area, maximum height and load are not frozen.");
        }
    }

    private static ExpandedPalletLayout Expand(
        RecipeDefinition definition,
        decimal boxHeight,
        decimal palletLength,
        decimal palletWidth,
        List<RecipeValidationIssue> issues)
    {
        var byKey = definition.Patterns
            .GroupBy(pattern => pattern.Key.Trim(), StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        var primary = definition.LayerRule.PrimaryPatternKey.Trim();
        var alternate = definition.LayerRule.AlternatePatternKey?.Trim();
        if (!byKey.ContainsKey(primary))
        {
            Block(issues, "LayerRulePatternNotFound", "layerRule.primaryPatternKey",
                $"LayerRule references missing pattern '{primary}'.");
        }
        if (definition.LayerRule.Kind == LayerRuleKind.Alternating &&
            (string.IsNullOrEmpty(alternate) || !byKey.ContainsKey(alternate)))
        {
            Block(issues, "LayerRuleAlternatePatternNotFound", "layerRule.alternatePatternKey",
                "Alternating LayerRule requires an existing alternate pattern.");
        }

        var expanded = new List<ExpandedBoxPlacement>();
        var globalSequence = 1;
        var layerCount = Math.Clamp(definition.LayerRule.LayerCount, 0, 200);
        for (var layerNumber = 1; layerNumber <= layerCount; layerNumber++)
        {
            var key = definition.LayerRule.Kind == LayerRuleKind.Alternating && layerNumber % 2 == 0
                ? alternate ?? string.Empty
                : primary;
            if (!byKey.TryGetValue(key, out var pattern))
            {
                continue;
            }
            foreach (var placement in pattern.Placements.OrderBy(item => item.Sequence).ThenBy(item => item.PlacementId))
            {
                expanded.Add(new ExpandedBoxPlacement(
                    globalSequence++,
                    layerNumber,
                    pattern.Key,
                    placement.PlacementId,
                    placement.Sequence,
                    placement.XMm,
                    placement.YMm,
                    (layerNumber - 1) * boxHeight,
                    placement.Rotation,
                    placement.LabelFace.Trim()));
            }
        }

        return new ExpandedPalletLayout(
            palletLength,
            palletWidth,
            layerCount,
            expanded.Count,
            layerCount * boxHeight,
            expanded);
    }

    private static void ValidatePhysicalLayout(
        RecipeDefinition definition,
        PackagingMaterialRevisionSnapshot packaging,
        ExpandedPalletLayout layout,
        RecipeSiteConstraints site,
        List<RecipeValidationIssue> issues)
    {
        if (site.MinimumBoxGapMm is < 0 or > 500 || site.MinimumSupportRatio is < 0 or > 1 ||
            site.MaximumCenterOfMassOffsetMm is < 0)
        {
            Block(issues, "InvalidRecipeSiteConstraints", "siteConstraints", "现场间隙、支撑率或重心阈值无效。");
            return;
        }
        foreach (var pattern in definition.Patterns)
        {
            var boxes = pattern.Placements.Select(b => RecipeGeometry.Bounds(b, packaging.LengthMm, packaging.WidthMm)).ToArray();
            for (var i = 0; i < boxes.Length; i++)
            {
                if (site.MinimumBoxGapMm is { } gap)
                    for (var j = i + 1; j < boxes.Length; j++)
                        if (!RecipeGeometry.Interferes(boxes[i], boxes[j]) && RecipeGeometry.Interferes(boxes[i], boxes[j], gap))
                            Block(issues, "PlacementGapInsufficient", $"patterns.{pattern.Key}.placements", $"箱位 {pattern.Placements[i].Sequence} 与 {pattern.Placements[j].Sequence} 的间隙不足。");
                if (site.GripperAndLabelRulesVersion is not null || packaging.LabelFace is not null)
                {
                    var exposed = RecipeGeometry.ExposedDirections(boxes[i], boxes, i);
                    if (exposed.Count > 0 && !exposed.Contains(RecipeGeometry.LabelDirection(pattern.Placements[i])))
                        Block(issues, "LabelNotOutward", $"patterns.{pattern.Key}.placements[{i}]", "外围箱标签未朝向外周。");
                }
            }
        }
        var layers = layout.Placements.GroupBy(p => p.LayerNumber).OrderBy(g => g.Key).ToArray();
        IReadOnlyList<RecipeGeometry.Footprint>? below = null;
        foreach (var layer in layers)
        {
            var boxes = layer.Select(p => RecipeGeometry.Bounds(new BoxPlacement(p.PlacementId, p.LayerSequence, p.XMm, p.YMm, p.Rotation, p.LabelFace), packaging.LengthMm, packaging.WidthMm)).ToArray();
            if (below is not null && site.MinimumSupportRatio is { } minimum)
                for (var i = 0; i < boxes.Length; i++)
                    if (boxes[i].Area > 0 && RecipeGeometry.SupportedArea(boxes[i], below) / boxes[i].Area < minimum)
                        Block(issues, "PlacementSupportInsufficient", $"layout.layers[{layer.Key}].placements[{i}]", "箱位层间支撑率不足。");
            if (site.MaximumCenterOfMassOffsetMm is { } maximum)
            {
                var dx = layer.Average(p => p.XMm) - layout.NominalPalletLengthMm / 2;
                var dy = layer.Average(p => p.YMm) - layout.NominalPalletWidthMm / 2;
                if (dx * dx + dy * dy > maximum * maximum)
                    Block(issues, "LayerCenterOfMassOffsetExceeded", $"layout.layers[{layer.Key}]", "按同规格箱标称重量计算的层重心偏移超限。");
            }
            below = boxes;
        }
    }

    private static void ValidatePalletLimits(
        RecipeDefinition definition,
        PackagingMaterialRevisionSnapshot packaging,
        ExpandedPalletLayout layout,
        RecipeSiteConstraints siteConstraints,
        List<RecipeValidationIssue> issues)
    {
        var pallet = siteConstraints.PalletSpecification;
        if (pallet is null)
        {
            return;
        }
        if (layout.TotalHeightMm > pallet.MaximumHeightMm)
        {
            Block(issues, "PalletMaximumHeightExceeded", "layout.totalHeightMm",
                "Expanded pallet height exceeds the frozen site limit.");
        }
        if (definition.NominalPackedUnitWeightKg is not null &&
            layout.TotalBoxes * definition.NominalPackedUnitWeightKg.Value > pallet.MaximumLoadKg)
        {
            Block(issues, "PalletMaximumLoadExceeded", "layout.totalBoxes",
                "Expanded pallet load exceeds the frozen site limit.");
        }
        _ = packaging;
    }

    private static string ComputeHash(
        RecipeDefinition definition,
        RecipeDependencySnapshot dependencies,
        RecipeSiteConstraints siteConstraints,
        string ruleSetVersion,
        ExpandedPalletLayout layout,
        ProductionEligibility eligibility)
    {
        var canonical = new
        {
            definition = new
            {
                code = definition.Code.Trim().ToUpperInvariant(),
                name = definition.Name.Trim(),
                definition.FinishedMaterialId,
                definition.PackagingMaterialId,
                definition.NominalPackedUnitWeightKg,
                patterns = definition.Patterns
                    .OrderBy(pattern => pattern.Key, StringComparer.Ordinal)
                    .Select(pattern => new
                    {
                        key = pattern.Key.Trim(),
                        placements = pattern.Placements
                            .OrderBy(placement => placement.Sequence)
                            .ThenBy(placement => placement.PlacementId)
                            .Select(placement => new
                            {
                                placement.PlacementId,
                                placement.Sequence,
                                placement.XMm,
                                placement.YMm,
                                rotation = (int)placement.Rotation,
                                labelFace = placement.LabelFace.Trim(),
                            }),
                    }),
                layerRule = new
                {
                    kind = definition.LayerRule.Kind.ToString(),
                    primaryPatternKey = definition.LayerRule.PrimaryPatternKey.Trim(),
                    alternatePatternKey = definition.LayerRule.AlternatePatternKey?.Trim(),
                    definition.LayerRule.LayerCount,
                },
            },
            dependencies,
            siteConstraints = new
            {
                siteConstraints.GripperAndLabelRulesVersion,
                allowedLabelFaces = siteConstraints.AllowedLabelFaces.Order(StringComparer.Ordinal),
                siteConstraints.MinimumSupportRatio,
                siteConstraints.MinimumBoxGapMm,
                siteConstraints.MaximumCenterOfMassOffsetMm,
                siteConstraints.PalletSpecification,
            },
            ruleSetVersion,
            layout,
            eligibility,
        };
        var json = JsonSerializer.Serialize(canonical, CanonicalJson);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }

    private static (decimal Left, decimal Right, decimal Bottom, decimal Top) Bounds(
        BoxPlacement placement,
        PackagingMaterialRevisionSnapshot packaging)
    {
        var rotated = placement.Rotation is BoxRotation.Deg90 or BoxRotation.Deg270;
        var length = rotated ? packaging.WidthMm : packaging.LengthMm;
        var width = rotated ? packaging.LengthMm : packaging.WidthMm;
        return (
            placement.XMm - length / 2,
            placement.XMm + length / 2,
            placement.YMm - width / 2,
            placement.YMm + width / 2);
    }

    private static bool Overlaps(
        (decimal Left, decimal Right, decimal Bottom, decimal Top) first,
        (decimal Left, decimal Right, decimal Bottom, decimal Top) second) =>
        first.Left < second.Right && first.Right > second.Left &&
        first.Bottom < second.Top && first.Top > second.Bottom;

    private static void AddRequired(
        string value,
        string codeSuffix,
        int maximumLength,
        string path,
        List<RecipeValidationIssue> issues)
    {
        var length = value.Trim().Length;
        if (length is 0 || length > maximumLength)
        {
            Block(issues, $"Invalid{codeSuffix}", path,
                $"{codeSuffix} must contain 1..{maximumLength} characters.");
        }
    }

    private static string Required(string value, string field, int maximumLength)
    {
        var normalized = value.Trim();
        if (normalized.Length is 0 || normalized.Length > maximumLength)
        {
            throw new DomainRuleException($"Invalid{field}", $"{field} must contain 1..{maximumLength} characters.");
        }
        return normalized;
    }

    private static void Block(List<RecipeValidationIssue> issues, string code, string path, string message) =>
        issues.Add(new RecipeValidationIssue(code, RecipeValidationSeverity.Blocking, path, message));

    private static void NotEvaluated(List<RecipeValidationIssue> issues, string code, string path, string message) =>
        issues.Add(new RecipeValidationIssue(code, RecipeValidationSeverity.NotEvaluated, path, message));
}
