using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Dicts;

[SugarTable("sys_dict_types")]
internal sealed class SysDictTypeEntity
{
    [SugarColumn(ColumnName = "code", IsPrimaryKey = true)]
    public string Code { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "name")]
    public string Name { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "is_system")]
    public bool IsSystem { get; set; }

    [SugarColumn(ColumnName = "is_closed")]
    public bool IsClosed { get; set; }

    [SugarColumn(ColumnName = "order_no")]
    public int OrderNo { get; set; }

    [SugarColumn(ColumnName = "remark", IsNullable = true)]
    public string? Remark { get; set; }

    [SugarColumn(ColumnName = "type_instance_id")]
    public string TypeInstanceId { get; set; } = string.Empty;

    [SugarColumn(ColumnName = "version")]
    public long Version { get; set; }

    [SugarColumn(ColumnName = "updated_by", IsNullable = true)]
    public string? UpdatedBy { get; set; }

    [SugarColumn(ColumnName = "updated_at")]
    public string UpdatedAt { get; set; } = string.Empty;
}
