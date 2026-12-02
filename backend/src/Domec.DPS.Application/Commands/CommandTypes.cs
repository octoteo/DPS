namespace Domec.DPS.Application.Commands;

/// <summary>
/// 补充命令类型常量定义。
/// </summary>
public static partial class CommandTypes
{
    // Feature 16: Device.AcknowledgePlcDialog
    // 对应已在 CommandGatePolicy.cs 中声明的主命令常量

    /// <summary>标签物料异步补齐绑定命令。</summary>
    public const string LabelBindMaterial = "Label.BindMaterial";

    /// <summary>标签手动录入建档命令。</summary>
    public const string LabelCreate = "Label.Create";

    /// <summary>标签在途作废/移出命令。</summary>
    public const string LabelRemove = "Label.Remove";

    /// <summary>标签批量作废/物理删除命令。</summary>
    public const string LabelBatchRemove = "Label.BatchRemove";

    /// <summary>标签属性（物料换绑/修正重量）更新命令。</summary>
    public const string LabelUpdate = "Label.Update";

    /// <summary>标签 Excel 批量导入命令。</summary>
    public const string LabelBatchImport = "Label.BatchImport";

    /// <summary>标签从 MES 工单同步落库命令。</summary>
    public const string LabelSyncFromMes = "Label.SyncFromMes";

    /// <summary>设备台账草稿放弃并还原命令。</summary>
    public const string DeviceLedgerDraftDiscard = "Device.LedgerDraftDiscard";

    /// <summary>OPC UA / 连接观察基线重新同步命令。</summary>
    public const string ObservationResynchronize = "Observation.Resynchronize";

    /// <summary>OPC UA / 连接观察底层资源重建命令。</summary>
    public const string ObservationRebuild = "Observation.Rebuild";

    /// <summary>新增包装纸箱物料清单头部命令。</summary>
    public const string BomCreateHeader = "Bom.CreateHeader";

    /// <summary>更新包装纸箱物料清单头部命令。</summary>
    public const string BomUpdateHeader = "Bom.UpdateHeader";

    /// <summary>删除或停用包装纸箱物料清单头部命令。</summary>
    public const string BomDeleteHeader = "Bom.DeleteHeader";

    /// <summary>批量删除或停用包装纸箱物料清单头部命令。</summary>
    public const string BomBatchDeleteHeaders = "Bom.BatchDeleteHeaders";

    /// <summary>向物料清单添加成品物料明细命令。</summary>
    public const string BomAddItem = "Bom.AddItem";

    /// <summary>更新物料清单成品明细参数命令。</summary>
    public const string BomUpdateItem = "Bom.UpdateItem";

    /// <summary>删除或停用物料清单成品明细命令。</summary>
    public const string BomRemoveItem = "Bom.RemoveItem";

    /// <summary>批量删除或停用物料清单成品明细命令。</summary>
    public const string BomBatchRemoveItems = "Bom.BatchRemoveItems";

    /// <summary>扁平 Excel 物料清单聚合批量导入命令。</summary>
    public const string BomBatchImport = "Bom.BatchImport";
}
