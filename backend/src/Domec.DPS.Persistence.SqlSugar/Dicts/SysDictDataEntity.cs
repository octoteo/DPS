using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Dicts;

[SugarTable("sys_dict_data")]
internal sealed class SysDictDataEntity
{
    [SugarColumn(ColumnName = "id", IsPrimaryKey = true)]
    public string Id { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "type_code")]
    public string TypeCode { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "label")]
    public string Label { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "value")]
    public string Value { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "is_enabled")]
    public bool IsEnabled { get; set; }

    [SugarColumn(ColumnName = "is_system")]
    public bool IsSystem { get; set; }

    [SugarColumn(ColumnName = "is_core")]
    public bool IsCore { get; set; }

    [SugarColumn(ColumnName = "order_no")]
    public int OrderNo { get; set; }

    [SugarColumn(ColumnName = "remark", IsNullable = true)]
    public string? Remark { get; set; }

    [SugarColumn(ColumnName = "version")]
    public long Version { get; set; }

    [SugarColumn(ColumnName = "updated_by", IsNullable = true)]
    public string? UpdatedBy { get; set; }

    [SugarColumn(ColumnName = "updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;
}
