using System.Security.Cryptography;
using System.Text.Json;
using Domec.DPS.Application.Production;

namespace Domec.DPS.Runtime.Inspection;

/// <summary>将生产信号映射到可重放的命令身份，由命令日志原子受理。</summary>
internal static class InspectionSignalIdentity
{
    public static Guid CommandId(string source, InspectionSignalIntent intent)
    {
        var identity = JsonSerializer.SerializeToUtf8Bytes(new
        {
            source,
            intent.Kind,
            intent.ConveyorPoint,
            intent.Area,
            intent.CycleId,
            intent.RobotTaskId,
            barcode = intent.Kind == InspectionSignalKinds.MesEnriched ? intent.Barcode : null,
        });
        return new Guid(SHA256.HashData(identity).AsSpan(0, 16));
    }
}