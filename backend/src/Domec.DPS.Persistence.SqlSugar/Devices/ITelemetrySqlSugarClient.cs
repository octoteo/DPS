using SqlSugar;

namespace Domec.DPS.Persistence.SqlSugar.Devices;

/// <summary>
/// 专用于设备通信与时序遥测日志存储（telemetry.db）的 SqlSugar 客户端接口。
/// 彻底脱离主业务库（production.db/business.db）物理文件与文件写锁，捍卫 Single Writer 生产规约。
/// </summary>
public interface ITelemetrySqlSugarClient : ISqlSugarClient
{
}

/// <summary>
/// 遥测时序数据库专用 SqlSugarScope 实例。
/// </summary>
public sealed class TelemetrySqlSugarClient : SqlSugarScope, ITelemetrySqlSugarClient
{
    public TelemetrySqlSugarClient(ConnectionConfig config) : base(config)
    {
    }
}
