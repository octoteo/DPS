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

    /// <summary>标签属性（物料换绑/修正重量）更新命令。</summary>
    public const string LabelUpdate = "Label.Update";
}
