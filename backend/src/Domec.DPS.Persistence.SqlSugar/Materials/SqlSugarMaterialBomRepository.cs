using System.Data;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Domec.DPS.Application.Materials;
using Domec.DPS.Application.Runtime;
using Domec.DPS.Domain.Common;
using Domec.DPS.Domain.Materials;
using Domec.DPS.Domain.Production;
using Domec.DPS.Domain.Recipes;
using Domec.DPS.Persistence.SqlSugar.Commands;
using Domec.DPS.Persistence.SqlSugar.Recipes;
using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Materials;

internal sealed class SqlSugarMaterialBomRepository(ISqlSugarClient database) : IMaterialBomRepository
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public ValueTask<BomHeaderPage> ReadHeaderPageAsync(BomHeaderQuery query, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var whereBuilder = new StringBuilder("WHERE 1 = 1");
        var parameters = new List<SugarParameter>();

        if (!string.IsNullOrWhiteSpace(query.Keyword))
        {
            var like = $"%{query.Keyword.Trim()}%";
            parameters.Add(new SugarParameter("@kw", like));
            whereBuilder.Append(
                """
                 AND (
                    h.bom_code LIKE @kw
                    OR pkg.code LIKE @kw
                    OR pkg.name LIKE @kw
                    OR EXISTS (
                        SELECT 1
                        FROM material_bom_items i2
                        INNER JOIN materials fg2 ON fg2.material_id = i2.finished_material_id
                        WHERE i2.bom_id = h.bom_id
                          AND (i2.finished_material_code LIKE @kw OR fg2.name LIKE @kw)
                    )
                 )
                """);
        }

        if (query.IsEnabled is bool isEnabled)
        {
            parameters.Add(new SugarParameter("@isEnabled", isEnabled ? 1 : 0));
            whereBuilder.Append(" AND h.is_enabled = @isEnabled");
        }

        var whereClause = whereBuilder.ToString();
        var countSql =
            $"""
            SELECT COUNT(*)
            FROM material_bom_headers h
            INNER JOIN materials pkg ON pkg.material_id = h.packaging_material_id
            {whereClause};
            """;
        var total = database.Ado.GetInt(countSql, parameters.ToArray());

        var offset = (query.Page - 1) * query.PageSize;
        var pageParameters = parameters.Select(p => new SugarParameter(p.ParameterName, p.Value)).ToList();
        pageParameters.Add(new SugarParameter("@limit", query.PageSize));
        pageParameters.Add(new SugarParameter("@offset", offset));

        var listSql =
            $"""
            SELECT
                h.bom_id,
                h.bom_code,
                h.packaging_material_id,
                h.packaging_material_code,
                pkg.name AS packaging_material_name,
                pkg.status AS packaging_material_status,
                pkg.length_mm,
                pkg.width_mm,
                pkg.height_mm,
                pkg.tare_weight_kg,
                h.is_enabled,
                h.notes,
                h.version,
                h.created_at,
                h.updated_at,
                (SELECT COUNT(*) FROM material_bom_items i WHERE i.bom_id = h.bom_id AND i.is_enabled = 1) AS enabled_item_count,
                (SELECT COUNT(*) FROM material_bom_items i WHERE i.bom_id = h.bom_id) AS total_item_count
            FROM material_bom_headers h
            INNER JOIN materials pkg ON pkg.material_id = h.packaging_material_id
            {whereClause}
            ORDER BY h.is_enabled DESC, h.packaging_material_code ASC
            LIMIT @limit OFFSET @offset;
            """;

        var table = database.Ado.GetDataTable(listSql, pageParameters.ToArray());
        var items = new List<BomHeaderSummary>(table.Rows.Count);
        foreach (DataRow row in table.Rows)
        {
            items.Add(MapHeaderSummary(row));
        }

        var kpi = ReadKpiSummary();
        return ValueTask.FromResult(new BomHeaderPage(items, query.Page, query.PageSize, total, kpi));
    }

    public ValueTask<UnboundFinishedMaterialPage> ReadUnboundFinishedMaterialsAsync(
        int page,
        int pageSize,
        string? keyword,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var whereBuilder = new StringBuilder(
            """
            WHERE m.kind = 'FinishedGoods'
              AND m.status <> 'Inactive'
              AND NOT EXISTS (
                  SELECT 1
                  FROM material_bom_items i
                  INNER JOIN material_bom_headers h ON h.bom_id = i.bom_id
                  WHERE i.finished_material_id = m.material_id
                    AND i.is_enabled = 1
                    AND h.is_enabled = 1
              )
            """);
        var parameters = new List<SugarParameter>();
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            parameters.Add(new SugarParameter("@kw", $"%{keyword.Trim()}%"));
            whereBuilder.Append(" AND (m.code LIKE @kw OR m.name LIKE @kw OR IFNULL(m.spec, '') LIKE @kw)");
        }

        var whereClause = whereBuilder.ToString();
        var total = database.Ado.GetInt(
            $"SELECT COUNT(*) FROM materials m {whereClause};",
            parameters.ToArray());

        var offset = (page - 1) * pageSize;
        var pageParameters = parameters.Select(p => new SugarParameter(p.ParameterName, p.Value)).ToList();
        pageParameters.Add(new SugarParameter("@limit", pageSize));
        pageParameters.Add(new SugarParameter("@offset", offset));

        var table = database.Ado.GetDataTable(
            $"""
            SELECT m.material_id, m.code, m.name, m.spec, m.status, m.unit_of_measure
            FROM materials m
            {whereClause}
            ORDER BY m.code_normalized ASC
            LIMIT @limit OFFSET @offset;
            """,
            pageParameters.ToArray());

        var items = new List<UnboundFinishedMaterialView>(table.Rows.Count);
        foreach (DataRow row in table.Rows)
        {
            items.Add(new UnboundFinishedMaterialView(
                Guid.Parse(Convert.ToString(row["material_id"], CultureInfo.InvariantCulture)!),
                Convert.ToString(row["code"], CultureInfo.InvariantCulture)!,
                Convert.ToString(row["name"], CultureInfo.InvariantCulture)!,
                GetNullableString(row, "spec"),
                Convert.ToString(row["status"], CultureInfo.InvariantCulture)!,
                Convert.ToString(row["unit_of_measure"], CultureInfo.InvariantCulture)!));
        }

        return ValueTask.FromResult(new UnboundFinishedMaterialPage(items, page, pageSize, total));
    }

    public ValueTask<BomDetailView?> GetHeaderDetailAsync(Guid bomId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var headerSql =
            """
            SELECT
                h.bom_id,
                h.bom_code,
                h.packaging_material_id,
                h.packaging_material_code,
                pkg.name AS packaging_material_name,
                pkg.status AS packaging_material_status,
                pkg.length_mm,
                pkg.width_mm,
                pkg.height_mm,
                pkg.tare_weight_kg,
                h.is_enabled,
                h.notes,
                h.version,
                h.created_at,
                h.updated_at,
                (SELECT COUNT(*) FROM material_bom_items i WHERE i.bom_id = h.bom_id AND i.is_enabled = 1) AS enabled_item_count,
                (SELECT COUNT(*) FROM material_bom_items i WHERE i.bom_id = h.bom_id) AS total_item_count
            FROM material_bom_headers h
            INNER JOIN materials pkg ON pkg.material_id = h.packaging_material_id
            WHERE h.bom_id = @bomId
            LIMIT 1;
            """;
        var headerTable = database.Ado.GetDataTable(headerSql, new SugarParameter("@bomId", bomId.ToString("D")));
        if (headerTable.Rows.Count == 0)
        {
            return ValueTask.FromResult<BomDetailView?>(null);
        }

        var header = MapHeaderSummary(headerTable.Rows[0]);
        var itemsSql =
            """
            SELECT
                i.item_id,
                i.bom_id,
                i.finished_material_id,
                i.finished_material_code,
                fg.name AS finished_material_name,
                fg.spec AS finished_material_spec,
                fg.status AS finished_material_status,
                fg.unit_of_measure,
                i.pack_quantity,
                i.nominal_gross_weight_kg,
                i.nominal_net_weight_kg,
                i.is_enabled,
                i.notes,
                i.version,
                i.created_at,
                i.updated_at
            FROM material_bom_items i
            INNER JOIN materials fg ON fg.material_id = i.finished_material_id
            WHERE i.bom_id = @bomId
            ORDER BY i.is_enabled DESC, i.finished_material_code ASC;
            """;
        var itemsTable = database.Ado.GetDataTable(itemsSql, new SugarParameter("@bomId", bomId.ToString("D")));
        var items = new List<BomItemView>(itemsTable.Rows.Count);
        foreach (DataRow row in itemsTable.Rows)
        {
            items.Add(new BomItemView(
                Guid.Parse(Convert.ToString(row["item_id"], CultureInfo.InvariantCulture)!),
                Guid.Parse(Convert.ToString(row["bom_id"], CultureInfo.InvariantCulture)!),
                Guid.Parse(Convert.ToString(row["finished_material_id"], CultureInfo.InvariantCulture)!),
                Convert.ToString(row["finished_material_code"], CultureInfo.InvariantCulture)!,
                Convert.ToString(row["finished_material_name"], CultureInfo.InvariantCulture)!,
                GetNullableString(row, "finished_material_spec"),
                Convert.ToString(row["finished_material_status"], CultureInfo.InvariantCulture)!,
                Convert.ToString(row["unit_of_measure"], CultureInfo.InvariantCulture)!,
                Convert.ToInt32(row["pack_quantity"], CultureInfo.InvariantCulture),
                GetNullableDecimal(row, "nominal_gross_weight_kg"),
                GetNullableDecimal(row, "nominal_net_weight_kg"),
                Convert.ToInt32(row["is_enabled"], CultureInfo.InvariantCulture) != 0,
                GetNullableString(row, "notes"),
                Convert.ToInt64(row["version"], CultureInfo.InvariantCulture),
                ParseDate(row["created_at"]),
                ParseDate(row["updated_at"])));
        }

        return ValueTask.FromResult<BomDetailView?>(new BomDetailView(header, items));
    }

    public ValueTask<MaterialBomHeader?> FindHeaderAsync(Guid bomId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var headerEntity = database.Queryable<MaterialBomHeaderEntity>()
            .InSingle(bomId.ToString("D"));
        if (headerEntity is null)
        {
            return ValueTask.FromResult<MaterialBomHeader?>(null);
        }

        var itemEntities = database.Queryable<MaterialBomItemEntity>()
            .Where(item => item.BomId == headerEntity.BomId)
            .ToList();
        return ValueTask.FromResult<MaterialBomHeader?>(
            headerEntity.ToDomain(itemEntities.Select(item => item.ToDomain())));
    }

    public ValueTask<MaterialBomHeader?> FindHeaderByPackagingMaterialIdAsync(
        Guid packagingMaterialId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var pkgIdStr = packagingMaterialId.ToString("D");
        var headerEntity = database.Queryable<MaterialBomHeaderEntity>()
            .First(header => header.PackagingMaterialId == pkgIdStr);
        if (headerEntity is null)
        {
            return ValueTask.FromResult<MaterialBomHeader?>(null);
        }

        var itemEntities = database.Queryable<MaterialBomItemEntity>()
            .Where(item => item.BomId == headerEntity.BomId)
            .ToList();
        return ValueTask.FromResult<MaterialBomHeader?>(
            headerEntity.ToDomain(itemEntities.Select(item => item.ToDomain())));
    }

    public ValueTask<MaterialBomItem?> FindItemAsync(Guid itemId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = database.Queryable<MaterialBomItemEntity>()
            .InSingle(itemId.ToString("D"));
        return ValueTask.FromResult(entity?.ToDomain());
    }

    public ValueTask<ResolvedMaterialBom?> FindActiveByFinishedMaterialCodeAsync(
        string finishedMaterialCode,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(finishedMaterialCode))
        {
            return ValueTask.FromResult<ResolvedMaterialBom?>(null);
        }

        var normalized = finishedMaterialCode.Trim().ToUpperInvariant();
        const string sql =
            """
            SELECT
                h.bom_id,
                h.bom_code,
                h.packaging_material_id,
                h.packaging_material_code,
                pkg.name AS packaging_material_name,
                pkg.length_mm,
                pkg.width_mm,
                pkg.height_mm,
                pkg.tare_weight_kg,
                i.finished_material_id,
                i.finished_material_code,
                fg.name AS finished_material_name,
                i.pack_quantity,
                i.nominal_gross_weight_kg,
                i.nominal_net_weight_kg
            FROM material_bom_items i
            INNER JOIN material_bom_headers h ON h.bom_id = i.bom_id
            INNER JOIN materials pkg ON pkg.material_id = h.packaging_material_id
            INNER JOIN materials fg ON fg.material_id = i.finished_material_id
            WHERE i.is_enabled = 1
              AND h.is_enabled = 1
              AND pkg.status <> 'Inactive'
              AND fg.status <> 'Inactive'
              AND UPPER(i.finished_material_code) = @code
            LIMIT 1;
            """;
        var table = database.Ado.GetDataTable(sql, new SugarParameter("@code", normalized));
        if (table.Rows.Count == 0)
        {
            return ValueTask.FromResult<ResolvedMaterialBom?>(null);
        }

        var row = table.Rows[0];
        return ValueTask.FromResult<ResolvedMaterialBom?>(new ResolvedMaterialBom(
            Guid.Parse(Convert.ToString(row["bom_id"], CultureInfo.InvariantCulture)!),
            Convert.ToString(row["bom_code"], CultureInfo.InvariantCulture)!,
            Guid.Parse(Convert.ToString(row["packaging_material_id"], CultureInfo.InvariantCulture)!),
            Convert.ToString(row["packaging_material_code"], CultureInfo.InvariantCulture)!,
            Convert.ToString(row["packaging_material_name"], CultureInfo.InvariantCulture)!,
            GetNullableDecimal(row, "length_mm"),
            GetNullableDecimal(row, "width_mm"),
            GetNullableDecimal(row, "height_mm"),
            GetNullableDecimal(row, "tare_weight_kg"),
            Guid.Parse(Convert.ToString(row["finished_material_id"], CultureInfo.InvariantCulture)!),
            Convert.ToString(row["finished_material_code"], CultureInfo.InvariantCulture)!,
            Convert.ToString(row["finished_material_name"], CultureInfo.InvariantCulture)!,
            Convert.ToInt32(row["pack_quantity"], CultureInfo.InvariantCulture),
            GetNullableDecimal(row, "nominal_gross_weight_kg"),
            GetNullableDecimal(row, "nominal_net_weight_kg")));
    }

    /// <inheritdoc />
    public ValueTask<OrderableFinishedMaterialPage> ReadOrderableFinishedMaterialsAsync(
        string? keyword,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // 两阶段判定，保证与开工命令完全同源（单一事实来源 = ProductionRecipeGate）：
        //   阶段 1（SQL 粗筛）：成品 → 生效 BOM → 包装物料未停用 → 存在已发布配方，
        //                        并带出 BOM 包装三维尺寸供阶段 2 使用。
        //   阶段 2（内存精判）：用 ProductionRecipeGate.TryResolve 做几何匹配、
        //                        多候选优选、箱规严格一致校验，并取得实际采用的配方编码。
        //
        // 为何必须做阶段 2：几何匹配（±5mm 容差、允许 90° 旋转）与「最优配方」选择
        // 是 C# 领域逻辑，SQL 无法等价表达。只靠 SQL JOIN 会把箱规不匹配的成品也列出来，
        // 造成「下拉选得到、提交被拒」。
        const string sql =
            """
            SELECT
                fg.material_id            AS material_id,
                fg.code                   AS code,
                fg.name                   AS name,
                fg.spec                   AS spec,
                pkg.code                  AS packaging_material_code,
                h.packaging_material_id   AS packaging_material_id,
                pkg.length_mm             AS packaging_length_mm,
                pkg.width_mm              AS packaging_width_mm,
                pkg.height_mm             AS packaging_height_mm
            FROM material_bom_items i
            INNER JOIN material_bom_headers h ON h.bom_id = i.bom_id
            INNER JOIN materials pkg ON pkg.material_id = h.packaging_material_id
            INNER JOIN materials fg  ON fg.material_id  = i.finished_material_id
            WHERE i.is_enabled = 1
              AND h.is_enabled = 1
              AND pkg.status <> 'Inactive'
              AND fg.status  <> 'Inactive'
              AND fg.kind = 'FinishedGoods'
              AND (@keyword IS NULL OR UPPER(fg.code) LIKE @keyword OR UPPER(fg.name) LIKE @keyword)
              AND EXISTS (
                  SELECT 1 FROM recipe_versions r
                  WHERE r.packaging_material_id = h.packaging_material_id
                    AND r.lifecycle = 'Published')
            GROUP BY fg.material_id, fg.code, fg.name, fg.spec,
                     pkg.code, h.packaging_material_id, pkg.length_mm, pkg.width_mm, pkg.height_mm
            ORDER BY fg.code COLLATE NOCASE;
            """;

        var normalizedKeyword = string.IsNullOrWhiteSpace(keyword)
            ? null
            : "%" + keyword.Trim().ToUpperInvariant() + "%";

        var table = database.Ado.GetDataTable(sql, new SugarParameter("@keyword", normalizedKeyword));
        if (table.Rows.Count == 0)
        {
            return ValueTask.FromResult(new OrderableFinishedMaterialPage([], 0));
        }

        // 一次性载入涉及的已发布配方，避免逐行查询。
        var packagingIds = table.Rows
            .Cast<DataRow>()
            .Select(row => Convert.ToString(row["packaging_material_id"], CultureInfo.InvariantCulture) ?? string.Empty)
            .Where(id => id.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var recipesByPackaging = LoadPublishedRecipes(packagingIds);

        var items = new List<OrderableFinishedMaterialView>(table.Rows.Count);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (DataRow row in table.Rows)
        {
            var packagingIdText = Convert.ToString(row["packaging_material_id"], CultureInfo.InvariantCulture);
            if (!Guid.TryParse(packagingIdText, out var packagingId) ||
                !recipesByPackaging.TryGetValue(packagingId.ToString("D"), out var published))
            {
                continue;
            }

            var snapshot = ProductionRecipeGate.TryResolve(
                published,
                packagingId,
                GetNullableDecimal(row, "packaging_length_mm"),
                GetNullableDecimal(row, "packaging_width_mm"),
                GetNullableDecimal(row, "packaging_height_mm"),
                out _,
                out _);
            if (snapshot is null)
            {
                // 箱规不匹配或无可用配方：不列入候选，保证「列出的必然能开工」。
                continue;
            }

            var code = Convert.ToString(row["code"], CultureInfo.InvariantCulture)!;
            if (!seen.Add(code))
            {
                continue;
            }

            items.Add(new OrderableFinishedMaterialView(
                Guid.Parse(Convert.ToString(row["material_id"], CultureInfo.InvariantCulture)!),
                code,
                Convert.ToString(row["name"], CultureInfo.InvariantCulture)!,
                row["spec"] is DBNull ? null : Convert.ToString(row["spec"], CultureInfo.InvariantCulture),
                Convert.ToString(row["packaging_material_code"], CultureInfo.InvariantCulture)!,
                snapshot.RecipeCode));
        }

        return ValueTask.FromResult(new OrderableFinishedMaterialPage(items, items.Count));
    }

    /// <summary>
    /// 批量载入指定包装物料下的已发布配方，按包装物料 ID 分组。
    ///
    /// 为何用 Ado 而不是 Queryable：SqlSugar 的 <c>In</c> 存在重载二义性，
    /// 且此处只需取最小字段集构造领域对象，原生 SQL 更直接、可读且无歧义。
    /// </summary>
    private Dictionary<string, IReadOnlyList<RecipeVersion>> LoadPublishedRecipes(string[] packagingMaterialIds)
    {
        var result = new Dictionary<string, IReadOnlyList<RecipeVersion>>(StringComparer.OrdinalIgnoreCase);
        if (packagingMaterialIds.Length == 0)
        {
            return result;
        }

        // 参数化 IN 子句，避免拼接字符串带来的注入风险。
        var placeholders = string.Join(", ", packagingMaterialIds.Select((_, index) => "@p" + index.ToString(CultureInfo.InvariantCulture)));
        var sql =
            $"""
            SELECT recipe_version_id
            FROM recipe_versions
            WHERE lifecycle = 'Published'
              AND packaging_material_id IN ({placeholders});
            """;
        var parameters = packagingMaterialIds
            .Select((id, index) => (SugarParameter)new SugarParameter("@p" + index.ToString(CultureInfo.InvariantCulture), id))
            .ToArray();

        var ids = database.Ado
            .GetDataTable(sql, parameters)
            .Rows
            .Cast<DataRow>()
            .Select(row => Convert.ToString(row["recipe_version_id"], CultureInfo.InvariantCulture) ?? string.Empty)
            .Where(id => id.Length > 0)
            .ToArray();

        // 复用既有实体的完整反序列化逻辑（definition_json / publication_json）。
        foreach (var id in ids)
        {
            var entity = database.Queryable<RecipeVersionEntity>().InSingle(id);
            if (entity is null)
            {
                continue;
            }

            var recipe = entity.ToDomain();
            var key = entity.PackagingMaterialId;
            if (!result.TryGetValue(key, out var list))
            {
                list = new List<RecipeVersion>();
                result[key] = list;
            }

            ((List<RecipeVersion>)list).Add(recipe);
        }

        return result;
    }

    public ValueTask<BomActiveConflict?> FindActiveConflictAsync(
        Guid finishedMaterialId,
        Guid? excludeBomId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var parameters = new List<SugarParameter>
        {
            new("@fgId", finishedMaterialId.ToString("D")),
        };
        var excludeSql = string.Empty;
        if (excludeBomId is Guid exclude)
        {
            excludeSql = " AND i.bom_id <> @excludeBomId";
            parameters.Add(new SugarParameter("@excludeBomId", exclude.ToString("D")));
        }

        var sql =
            $"""
            SELECT
                i.item_id,
                i.bom_id,
                h.bom_code,
                h.packaging_material_code,
                i.version
            FROM material_bom_items i
            INNER JOIN material_bom_headers h ON h.bom_id = i.bom_id
            WHERE i.finished_material_id = @fgId
              AND i.is_enabled = 1
              {excludeSql}
            LIMIT 1;
            """;
        var table = database.Ado.GetDataTable(sql, parameters.ToArray());
        if (table.Rows.Count == 0)
        {
            return ValueTask.FromResult<BomActiveConflict?>(null);
        }

        var row = table.Rows[0];
        return ValueTask.FromResult<BomActiveConflict?>(new BomActiveConflict(
            Guid.Parse(Convert.ToString(row["item_id"], CultureInfo.InvariantCulture)!),
            Guid.Parse(Convert.ToString(row["bom_id"], CultureInfo.InvariantCulture)!),
            Convert.ToString(row["bom_code"], CultureInfo.InvariantCulture)!,
            Convert.ToString(row["packaging_material_code"], CultureInfo.InvariantCulture)!,
            Convert.ToInt64(row["version"], CultureInfo.InvariantCulture)));
    }

    public ValueTask<int> CountEnabledItemsAsync(Guid bomId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var bomIdStr = bomId.ToString("D");
        var count = database.Queryable<MaterialBomItemEntity>()
            .Where(item => item.BomId == bomIdStr && item.IsEnabled == 1)
            .Count();
        return ValueTask.FromResult(count);
    }

    public ValueTask SaveHeaderAsync(
        MaterialBomHeader header,
        long? expectedVersion,
        string changeKind,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = MaterialBomHeaderEntity.FromDomain(header);
        ExecuteAtomic(
            header.BomCode,
            header.PackagingMaterialCode,
            null,
            BomChangedOutbox(header.Id, header.BomCode, header.PackagingMaterialCode, changeKind, header.Version, header.UpdatedAt, cursor),
            () =>
            {
                if (expectedVersion is null)
                {
                    database.Insertable(entity).ExecuteCommand();
                    return;
                }
                var updated = database.Updateable(entity)
                    .Where(current => current.BomId == entity.BomId && current.Version == expectedVersion.Value)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BomHeaderVersionConflict",
                        $"BOM 头部「{header.BomCode}」已被其他操作并发修改（期望版本 {expectedVersion.Value}），请刷新后重试。");
                }
            });
        return ValueTask.CompletedTask;
    }

    public ValueTask DeleteHeaderAsync(
        MaterialBomHeader header,
        long expectedVersion,
        bool physicalDelete,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var changeKind = physicalDelete ? "HeaderDeleted" : "HeaderDisabled";
        ExecuteAtomic(
            header.BomCode,
            header.PackagingMaterialCode,
            null,
            BomChangedOutbox(header.Id, header.BomCode, header.PackagingMaterialCode, changeKind, header.Version, header.UpdatedAt, cursor),
            () =>
            {
                if (physicalDelete)
                {
                    var bomIdStr = header.Id.ToString("D");
                    var affected = database.Ado.ExecuteCommand(
                        "DELETE FROM material_bom_headers WHERE bom_id = @bomId AND version = @expectedVersion;",
                        new SugarParameter("@bomId", bomIdStr),
                        new SugarParameter("@expectedVersion", expectedVersion));
                    if (affected != 1)
                    {
                        throw new DomainRuleException(
                            "BomHeaderVersionConflict",
                            $"BOM 头部「{header.BomCode}」已被并发更新（期望版本 {expectedVersion}），请刷新后重试。");
                    }
                }
                else
                {
                    var entity = MaterialBomHeaderEntity.FromDomain(header);
                    var updated = database.Updateable(entity)
                        .Where(current => current.BomId == entity.BomId && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BomHeaderVersionConflict",
                            $"BOM 头部「{header.BomCode}」已被并发更新（期望版本 {expectedVersion}），请刷新后重试。");
                    }
                }
            });
        return ValueTask.CompletedTask;
    }

    public ValueTask<BomBatchRemoveResult> BatchDeleteHeadersAsync(
        IReadOnlyList<(MaterialBomHeader Header, long ExpectedVersion)> toDisable,
        IReadOnlyList<(MaterialBomHeader Header, long ExpectedVersion)> toPhysicalDelete,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (toDisable.Count == 0 && toPhysicalDelete.Count == 0)
        {
            return ValueTask.FromResult(new BomBatchRemoveResult(0, 0));
        }

        var representative = toDisable.Count > 0 ? toDisable[0].Header : toPhysicalDelete[0].Header;
        var changeKind = toPhysicalDelete.Count > 0 && toDisable.Count == 0 ? "HeadersDeleted" : "HeadersDisabled";
        var outbox = BomChangedOutbox(
            representative.Id,
            representative.BomCode,
            representative.PackagingMaterialCode,
            changeKind,
            representative.Version,
            representative.UpdatedAt,
            cursor);

        ExecuteAtomic(
            representative.BomCode,
            representative.PackagingMaterialCode,
            null,
            outbox,
            () =>
            {
                foreach (var (header, expectedVersion) in toDisable)
                {
                    var entity = MaterialBomHeaderEntity.FromDomain(header);
                    var updated = database.Updateable(entity)
                        .Where(current => current.BomId == entity.BomId && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BomHeaderVersionConflict",
                            $"BOM 头部「{header.BomCode}」已被并发更新（期望版本 {expectedVersion}），整批操作已安全回滚。");
                    }
                }

                foreach (var (header, expectedVersion) in toPhysicalDelete)
                {
                    var bomIdStr = header.Id.ToString("D");
                    var affected = database.Ado.ExecuteCommand(
                        "DELETE FROM material_bom_headers WHERE bom_id = @bomId AND version = @expectedVersion;",
                        new SugarParameter("@bomId", bomIdStr),
                        new SugarParameter("@expectedVersion", expectedVersion));
                    if (affected != 1)
                    {
                        throw new DomainRuleException(
                            "BomHeaderVersionConflict",
                            $"BOM 头部「{header.BomCode}」已被并发更新（期望版本 {expectedVersion}），整批操作已安全回滚。");
                    }
                }
            });

        return ValueTask.FromResult(new BomBatchRemoveResult(toDisable.Count, toPhysicalDelete.Count));
    }

    public ValueTask SaveItemAsync(
        MaterialBomItem item,
        long? expectedVersion,
        MaterialBomHeader parentHeader,
        MaterialBomItem? conflictToDisable,
        long? conflictExpectedVersion,
        string changeKind,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var entity = MaterialBomItemEntity.FromDomain(item);
        ExecuteAtomic(
            parentHeader.BomCode,
            parentHeader.PackagingMaterialCode,
            item.FinishedMaterialCode,
            BomChangedOutbox(parentHeader.Id, parentHeader.BomCode, parentHeader.PackagingMaterialCode, changeKind, parentHeader.Version, item.UpdatedAt, cursor),
            () =>
            {
                if (conflictToDisable is not null && conflictExpectedVersion.HasValue)
                {
                    var conflictEntity = MaterialBomItemEntity.FromDomain(conflictToDisable);
                    var disabled = database.Updateable(conflictEntity)
                        .Where(current => current.ItemId == conflictEntity.ItemId && current.Version == conflictExpectedVersion.Value)
                        .ExecuteCommand();
                    if (disabled != 1)
                    {
                        throw new DomainRuleException(
                            "BomItemVersionConflict",
                            $"原冲突纸箱明细已被并发修改（期望版本 {conflictExpectedVersion.Value}），请刷新后重试。");
                    }
                }

                if (expectedVersion is null)
                {
                    database.Insertable(entity).ExecuteCommand();
                    return;
                }

                var updated = database.Updateable(entity)
                    .Where(current => current.ItemId == entity.ItemId && current.Version == expectedVersion.Value)
                    .ExecuteCommand();
                if (updated != 1)
                {
                    throw new DomainRuleException(
                        "BomItemVersionConflict",
                        $"BOM 明细「{item.FinishedMaterialCode}」已被并发修改（期望版本 {expectedVersion.Value}），请刷新后重试。");
                }
            });
        return ValueTask.CompletedTask;
    }

    public ValueTask RemoveItemAsync(
        MaterialBomItem item,
        long expectedVersion,
        MaterialBomHeader parentHeader,
        bool physicalDelete,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var changeKind = physicalDelete ? "ItemDeleted" : "ItemDisabled";
        ExecuteAtomic(
            parentHeader.BomCode,
            parentHeader.PackagingMaterialCode,
            item.FinishedMaterialCode,
            BomChangedOutbox(parentHeader.Id, parentHeader.BomCode, parentHeader.PackagingMaterialCode, changeKind, parentHeader.Version, item.UpdatedAt, cursor),
            () =>
            {
                if (physicalDelete)
                {
                    var affected = database.Ado.ExecuteCommand(
                        "DELETE FROM material_bom_items WHERE item_id = @itemId AND version = @expectedVersion;",
                        new SugarParameter("@itemId", item.Id.ToString("D")),
                        new SugarParameter("@expectedVersion", expectedVersion));
                    if (affected != 1)
                    {
                        throw new DomainRuleException(
                            "BomItemVersionConflict",
                            $"BOM 明细「{item.FinishedMaterialCode}」已被并发修改（期望版本 {expectedVersion}），请刷新后重试。");
                    }
                }
                else
                {
                    var entity = MaterialBomItemEntity.FromDomain(item);
                    var updated = database.Updateable(entity)
                        .Where(current => current.ItemId == entity.ItemId && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BomItemVersionConflict",
                            $"BOM 明细「{item.FinishedMaterialCode}」已被并发修改（期望版本 {expectedVersion}），请刷新后重试。");
                    }
                }
            });
        return ValueTask.CompletedTask;
    }

    public ValueTask<BomBatchRemoveResult> BatchRemoveItemsAsync(
        MaterialBomHeader parentHeader,
        IReadOnlyList<(MaterialBomItem Item, long ExpectedVersion)> toDisable,
        IReadOnlyList<(MaterialBomItem Item, long ExpectedVersion)> toPhysicalDelete,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (toDisable.Count == 0 && toPhysicalDelete.Count == 0)
        {
            return ValueTask.FromResult(new BomBatchRemoveResult(0, 0));
        }

        var now = toDisable.Count > 0 ? toDisable[0].Item.UpdatedAt : toPhysicalDelete[0].Item.UpdatedAt;
        var outbox = BomChangedOutbox(
            parentHeader.Id,
            parentHeader.BomCode,
            parentHeader.PackagingMaterialCode,
            "ItemsChanged",
            parentHeader.Version,
            now,
            cursor);

        ExecuteAtomic(
            parentHeader.BomCode,
            parentHeader.PackagingMaterialCode,
            null,
            outbox,
            () =>
            {
                foreach (var (item, expectedVersion) in toDisable)
                {
                    var entity = MaterialBomItemEntity.FromDomain(item);
                    var updated = database.Updateable(entity)
                        .Where(current => current.ItemId == entity.ItemId && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BomItemVersionConflict",
                            $"BOM 明细「{item.FinishedMaterialCode}」已被并发修改（期望版本 {expectedVersion}），整批操作已安全回滚。");
                    }
                }

                foreach (var (item, expectedVersion) in toPhysicalDelete)
                {
                    var affected = database.Ado.ExecuteCommand(
                        "DELETE FROM material_bom_items WHERE item_id = @itemId AND version = @expectedVersion;",
                        new SugarParameter("@itemId", item.Id.ToString("D")),
                        new SugarParameter("@expectedVersion", expectedVersion));
                    if (affected != 1)
                    {
                        throw new DomainRuleException(
                            "BomItemVersionConflict",
                            $"BOM 明细「{item.FinishedMaterialCode}」已被并发修改（期望版本 {expectedVersion}），整批操作已安全回滚。");
                    }
                }
            });

        return ValueTask.FromResult(new BomBatchRemoveResult(toDisable.Count, toPhysicalDelete.Count));
    }

    public ValueTask<BomBatchImportReport> BatchImportAsync(
        IReadOnlyList<MaterialBomHeader> newHeaders,
        IReadOnlyList<(MaterialBomItem Item, long? ExpectedVersion, bool IsNew)> itemWrites,
        IReadOnlyList<(MaterialBomItem ConflictItem, long ExpectedVersion)> conflictsToDisable,
        int skippedCount,
        int reassignedCount,
        int autoDisabledInactiveCount,
        IReadOnlyList<string> messages,
        RuntimeEventCursor cursor,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var createdItemCount = itemWrites.Count(w => w.IsNew);
        var updatedItemCount = itemWrites.Count(w => !w.IsNew);

        if (newHeaders.Count == 0 && itemWrites.Count == 0 && conflictsToDisable.Count == 0)
        {
            return ValueTask.FromResult(new BomBatchImportReport(
                0, 0, 0, skippedCount, reassignedCount, autoDisabledInactiveCount, messages));
        }

        var repHeader = newHeaders.Count > 0 ? newHeaders[0] : null;
        var outbox = BomChangedOutbox(
            repHeader?.Id ?? Guid.Empty,
            repHeader?.BomCode ?? "BATCH-IMPORT",
            repHeader?.PackagingMaterialCode ?? "BATCH",
            "BatchImported",
            repHeader?.Version ?? 1,
            DateTimeOffset.UtcNow,
            cursor);

        ExecuteAtomic(
            repHeader?.BomCode ?? "BATCH-IMPORT",
            repHeader?.PackagingMaterialCode ?? "BATCH",
            null,
            outbox,
            () =>
            {
                foreach (var header in newHeaders)
                {
                    database.Insertable(MaterialBomHeaderEntity.FromDomain(header)).ExecuteCommand();
                }

                // 先停用冲突的旧箱启用行，再写入新启用行，保证 ux_material_bom_items_active_fg 不冲突
                foreach (var (conflictItem, expectedVersion) in conflictsToDisable)
                {
                    var entity = MaterialBomItemEntity.FromDomain(conflictItem);
                    var updated = database.Updateable(entity)
                        .Where(current => current.ItemId == entity.ItemId && current.Version == expectedVersion)
                        .ExecuteCommand();
                    if (updated != 1)
                    {
                        throw new DomainRuleException(
                            "BomItemVersionConflict",
                            $"成品「{conflictItem.FinishedMaterialCode}」原冲突明细已被并发修改，整批导入已回滚。");
                    }
                }

                foreach (var (item, expectedVersion, isNew) in itemWrites)
                {
                    var entity = MaterialBomItemEntity.FromDomain(item);
                    if (isNew)
                    {
                        database.Insertable(entity).ExecuteCommand();
                    }
                    else
                    {
                        var updated = database.Updateable(entity)
                            .Where(current => current.ItemId == entity.ItemId && current.Version == expectedVersion!.Value)
                            .ExecuteCommand();
                        if (updated != 1)
                        {
                            throw new DomainRuleException(
                                "BomItemVersionConflict",
                                $"成品「{item.FinishedMaterialCode}」BOM 明细已被并发修改，整批导入已回滚。");
                        }
                    }
                }
            });

        return ValueTask.FromResult(new BomBatchImportReport(
            newHeaders.Count,
            createdItemCount,
            updatedItemCount,
            skippedCount,
            reassignedCount,
            autoDisabledInactiveCount,
            messages));
    }

    private BomKpiSummary ReadKpiSummary()
    {
        const string sql =
            """
            SELECT
                (SELECT COUNT(*) FROM material_bom_headers) AS total_headers,
                (SELECT COUNT(*) FROM material_bom_headers WHERE is_enabled = 1) AS enabled_headers,
                (SELECT COUNT(DISTINCT i.finished_material_id)
                 FROM material_bom_items i
                 INNER JOIN material_bom_headers h ON h.bom_id = i.bom_id
                 WHERE i.is_enabled = 1 AND h.is_enabled = 1) AS bound_fg,
                (SELECT COUNT(*)
                 FROM materials m
                 WHERE m.kind = 'FinishedGoods'
                   AND m.status <> 'Inactive'
                   AND NOT EXISTS (
                       SELECT 1
                       FROM material_bom_items i
                       INNER JOIN material_bom_headers h ON h.bom_id = i.bom_id
                       WHERE i.finished_material_id = m.material_id
                         AND i.is_enabled = 1
                         AND h.is_enabled = 1
                   )) AS unbound_fg;
            """;
        var table = database.Ado.GetDataTable(sql);
        var row = table.Rows[0];
        return new BomKpiSummary(
            Convert.ToInt32(row["total_headers"], CultureInfo.InvariantCulture),
            Convert.ToInt32(row["enabled_headers"], CultureInfo.InvariantCulture),
            Convert.ToInt32(row["bound_fg"], CultureInfo.InvariantCulture),
            Convert.ToInt32(row["unbound_fg"], CultureInfo.InvariantCulture));
    }

    private void ExecuteAtomic(
        string bomCode,
        string packagingCode,
        string? finishedCode,
        OutboxEventEntity outbox,
        Action write)
    {
        var result = database.Ado.UseTran(() =>
        {
            write();
            database.Insertable(outbox).ExecuteCommand();
        });
        if (result.IsSuccess)
        {
            return;
        }
        if (result.ErrorException is DomainRuleException domain)
        {
            throw domain;
        }

        var detail = result.ErrorException?.ToString() ?? string.Empty;
        if (detail.Contains("UNIQUE constraint failed: material_bom_headers.bom_code_normalized", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException("BomCodeConflict", $"BOM 编码「{bomCode}」已存在，请使用唯一的 BOM 编码。");
        }
        if (detail.Contains("UNIQUE constraint failed: material_bom_headers.packaging_material_id", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException("PackagingMaterialBomAlreadyExists", $"包装纸箱「{packagingCode}」已建立物料清单头部，同一纸箱仅允许建立一套 BOM。");
        }
        if (detail.Contains("UNIQUE constraint failed: material_bom_items.bom_id, material_bom_items.finished_material_id", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException("DuplicateBomFinishedMaterial", $"包装纸箱「{packagingCode}」的物料清单中已存在成品「{finishedCode}」。");
        }
        if (detail.Contains("UNIQUE constraint failed: material_bom_items.finished_material_id", StringComparison.OrdinalIgnoreCase))
        {
            throw new DomainRuleException("FinishedMaterialAlreadyBoundToActiveBom", $"成品「{finishedCode}」已在其他包装纸箱的启用清单中生效，同一成品同一时刻仅允许归属一个启用纸箱。");
        }

        throw new InvalidOperationException("Material BOM persistence transaction failed.", result.ErrorException);
    }

    private static OutboxEventEntity BomChangedOutbox(
        Guid bomId,
        string bomCode,
        string packagingMaterialCode,
        string changeKind,
        long version,
        DateTimeOffset occurredAt,
        RuntimeEventCursor cursor) => new()
        {
            EventId = Guid.NewGuid().ToString("D"),
            AggregateId = bomId.ToString("D"),
            AggregateType = "MaterialBom",
            EventType = "BomChanged",
            PayloadJson = JsonSerializer.Serialize(new
            {
                bomId,
                bomCode,
                packagingMaterialCode,
                changeKind,
                version,
            }, JsonOptions),
            OccurredAt = occurredAt.ToString("O"),
            ServerEpoch = cursor.ServerEpoch,
            SnapshotVersion = cursor.SnapshotVersion,
            StreamSequence = cursor.StreamSequence,
            Attempts = 0,
        };

    private static BomHeaderSummary MapHeaderSummary(DataRow row)
    {
        return new BomHeaderSummary(
            Guid.Parse(Convert.ToString(row["bom_id"], CultureInfo.InvariantCulture)!),
            Convert.ToString(row["bom_code"], CultureInfo.InvariantCulture)!,
            Guid.Parse(Convert.ToString(row["packaging_material_id"], CultureInfo.InvariantCulture)!),
            Convert.ToString(row["packaging_material_code"], CultureInfo.InvariantCulture)!,
            Convert.ToString(row["packaging_material_name"], CultureInfo.InvariantCulture)!,
            Convert.ToString(row["packaging_material_status"], CultureInfo.InvariantCulture)!,
            GetNullableDecimal(row, "length_mm"),
            GetNullableDecimal(row, "width_mm"),
            GetNullableDecimal(row, "height_mm"),
            GetNullableDecimal(row, "tare_weight_kg"),
            Convert.ToInt32(row["is_enabled"], CultureInfo.InvariantCulture) != 0,
            GetNullableString(row, "notes"),
            Convert.ToInt32(row["enabled_item_count"], CultureInfo.InvariantCulture),
            Convert.ToInt32(row["total_item_count"], CultureInfo.InvariantCulture),
            Convert.ToInt64(row["version"], CultureInfo.InvariantCulture),
            ParseDate(row["created_at"]),
            ParseDate(row["updated_at"]));
    }

    private static string? GetNullableString(DataRow row, string column) =>
        row[column] is DBNull or null ? null : Convert.ToString(row[column], CultureInfo.InvariantCulture);

    private static decimal? GetNullableDecimal(DataRow row, string column) =>
        row[column] is DBNull or null ? null : Convert.ToDecimal(row[column], CultureInfo.InvariantCulture);

    private static DateTimeOffset ParseDate(object value) =>
        DateTimeOffset.Parse(
            Convert.ToString(value, CultureInfo.InvariantCulture)!,
            CultureInfo.InvariantCulture,
            DateTimeStyles.RoundtripKind);
}
