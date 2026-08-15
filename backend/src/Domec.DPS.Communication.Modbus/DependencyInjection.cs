using Domec.DPS.Communication.Runtime;
using Microsoft.Extensions.DependencyInjection;

namespace Domec.DPS.Communication.Modbus;

/// <summary>
/// Communication.Modbus DI 注册（文档 #14）：
/// ModbusTcpDriver 经 <see cref="DependencyInjection.AddProtocolDriver{TDriver}"/> 进入
/// ProtocolDriverRegistry，业务/运行时代码按 ProtocolId = "ModbusTcp" 统一分派。
/// </summary>
public static class DependencyInjection
{
    /// <summary>注册 Modbus TCP 协议驱动。</summary>
    public static IServiceCollection AddDpsModbusTcpDriver(this IServiceCollection services)
    {
        services.AddProtocolDriver<ModbusTcpDriver>();
        return services;
    }
}
