using Opc.Ua;

namespace Domec.DPS.Communication.OpcUa;

/// <summary>
/// 点绑定编译产物（文档 #16）：NodeId 预解析 + BuiltInType 预绑定，热路径零字符串解析。
/// </summary>
internal sealed record OpcUaPointTag(
    NodeId NodeId,
    BuiltInType ExpectedBuiltInType);

/// <summary>
/// 操作绑定编译产物（文档 #12）：优先 Method NodeId；无原生 Method 时降级为写点位序列。
/// TODO_SITE_CONFIRMATION：WriteStrategyNodeIds 语义（序列内容、写入顺序、参数绑定）待现场签署；
/// 当前约定 WriteStrategy 字符串为分号分隔的 NodeId 序列，Invoke 请求值按序写入。
/// </summary>
internal sealed record OpcUaOperationTag(
    NodeId? MethodNodeId,
    IReadOnlyList<NodeId> WriteStrategyNodeIds,
    bool UseRequestAsInput)
{
    public bool IsMethodCall => MethodNodeId is not null;
}
