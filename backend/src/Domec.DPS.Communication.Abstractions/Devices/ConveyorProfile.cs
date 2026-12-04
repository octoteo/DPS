namespace Domec.DPS.Communication.Abstractions.Devices;

/// <summary>
/// 输送线 Profile（依据《日丰输送线与DPS交互》权威点位定义）。
/// 包含：全线基础心跳与箱型尺寸、3011扫码位、3012称重位、3022复扫位、3026分流位、
/// 3028码垛抓取位(1#取料位/下层)、3032码垛抓取位(2#取料位/上层)及启停控制。
/// </summary>
public static class ConveyorProfile
{
    public const string ProfileId = "Conveyor.V1";

    #region 全线基础与心跳 (Watchdog & Recipe)

    public static class Watchdog
    {
        /// <summary>输送线 PLC 本站通讯心跳 (1S 脉冲，只读观察)。</summary>
        public static readonly DevicePoint<bool> LocalHeartbeat =
            new(new DevicePointKey(ProfileId, "Watchdog.LocalHeartbeat"), DeviceAccess.ReadObserve);

        /// <summary>DPS 上位机远程通讯心跳 (1S 脉冲，只写)。</summary>
        public static readonly DevicePoint<bool> RemoteHeartbeat =
            new(new DevicePointKey(ProfileId, "Watchdog.RemoteHeartbeat"), DeviceAccess.WriteOnly);
    }

    public static class Recipe
    {
        /// <summary>标准箱子长度 (mm, REAL)。</summary>
        public static readonly DevicePoint<float> BoxLength =
            new(new DevicePointKey(ProfileId, "Recipe.BoxLength"), DeviceAccess.WriteOnly);

        /// <summary>标准箱子宽度 (mm, REAL)。</summary>
        public static readonly DevicePoint<float> BoxWidth =
            new(new DevicePointKey(ProfileId, "Recipe.BoxWidth"), DeviceAccess.WriteOnly);

        /// <summary>标准箱子高度 (mm, REAL)。</summary>
        public static readonly DevicePoint<float> BoxHeight =
            new(new DevicePointKey(ProfileId, "Recipe.BoxHeight"), DeviceAccess.WriteOnly);
    }

    #endregion

    #region 1# 扫码工位 (3011)

    public static class Station3011
    {
        /// <summary>3011 扫码请求 (PLC -> DPS)。</summary>
        public static readonly DevicePoint<bool> ScanRequest =
            new(new DevicePointKey(ProfileId, "Station3011.ScanRequest"), DeviceAccess.ReadObserve);

        /// <summary>3011 扫码完成应答 (DPS -> PLC)。</summary>
        public static readonly DevicePoint<bool> ScanDone =
            new(new DevicePointKey(ProfileId, "Station3011.ScanDone"), DeviceAccess.WriteOnly);

        /// <summary>3011 扫码失败应答 (DPS -> PLC，用于 NoRead / 读码异常放行)。</summary>
        public static readonly DevicePoint<bool> ScanFailed =
            new(new DevicePointKey(ProfileId, "Station3011.ScanFailed"), DeviceAccess.WriteOnly);

        /// <summary>3011 识别条码回传 (DPS -> PLC, STRING[40])。</summary>
        public static readonly DevicePoint<string> Barcode =
            new(new DevicePointKey(ProfileId, "Station3011.Barcode"), DeviceAccess.WriteOnly);
    }

    #endregion

    #region 称重工位 (3012)

    public static class Station3012
    {
        /// <summary>3012 称重请求到位 (PLC -> DPS)。</summary>
        public static readonly DevicePoint<bool> ScaleRequest =
            new(new DevicePointKey(ProfileId, "Station3012.ScaleRequest"), DeviceAccess.ReadObserve);

        /// <summary>3012 请求 DPS 发送数据 (PLC -> DPS)。</summary>
        public static readonly DevicePoint<bool> DataRequest =
            new(new DevicePointKey(ProfileId, "Station3012.DataRequest"), DeviceAccess.ReadObserve);

        /// <summary>3012 回复 DPS 数据接收完成 (PLC -> DPS)。</summary>
        public static readonly DevicePoint<bool> DataAck =
            new(new DevicePointKey(ProfileId, "Station3012.DataAck"), DeviceAccess.ReadObserve);

        /// <summary>3012 称重完成应答 (DPS -> PLC)。</summary>
        public static readonly DevicePoint<bool> ScaleDone =
            new(new DevicePointKey(ProfileId, "Station3012.ScaleDone"), DeviceAccess.WriteOnly);

        /// <summary>3012 毛重 (DPS -> PLC, REAL)。</summary>
        public static readonly DevicePoint<float> GrossWeight =
            new(new DevicePointKey(ProfileId, "Station3012.GrossWeight"), DeviceAccess.WriteOnly);

        /// <summary>3012 净重 (DPS -> PLC, REAL)。</summary>
        public static readonly DevicePoint<float> NetWeight =
            new(new DevicePointKey(ProfileId, "Station3012.NetWeight"), DeviceAccess.WriteOnly);

        /// <summary>3012 不良品标识 (DPS -> PLC, INT, 1:OK, 2:NG)。</summary>
        public static readonly DevicePoint<short> QualityFlag =
            new(new DevicePointKey(ProfileId, "Station3012.QualityFlag"), DeviceAccess.WriteOnly);

        /// <summary>3012 当前纸箱条码 (PLC -> DPS, STRING[40])。</summary>
        public static readonly DevicePoint<string> Barcode =
            new(new DevicePointKey(ProfileId, "Station3012.Barcode"), DeviceAccess.ReadObserve);

        /// <summary>3012 PLC 传回毛重 (PLC -> DPS, REAL)。</summary>
        public static readonly DevicePoint<float> PlcGrossWeight =
            new(new DevicePointKey(ProfileId, "Station3012.PlcGrossWeight"), DeviceAccess.ReadObserve);

        /// <summary>3012 PLC 传回净重 (PLC -> DPS, REAL)。</summary>
        public static readonly DevicePoint<float> PlcNetWeight =
            new(new DevicePointKey(ProfileId, "Station3012.PlcNetWeight"), DeviceAccess.ReadObserve);

        /// <summary>3012 PLC 传回箱子长度 (PLC -> DPS, REAL, mm)。</summary>
        public static readonly DevicePoint<float> BoxLength =
            new(new DevicePointKey(ProfileId, "Station3012.BoxLength"), DeviceAccess.ReadObserve);

        /// <summary>3012 PLC 传回箱子宽度 (PLC -> DPS, REAL, mm)。</summary>
        public static readonly DevicePoint<float> BoxWidth =
            new(new DevicePointKey(ProfileId, "Station3012.BoxWidth"), DeviceAccess.ReadObserve);

        /// <summary>3012 PLC 传回箱子高度 (PLC -> DPS, REAL, mm)。</summary>
        public static readonly DevicePoint<float> BoxHeight =
            new(new DevicePointKey(ProfileId, "Station3012.BoxHeight"), DeviceAccess.ReadObserve);
    }

    #endregion

    #region 2# 扫码工位 (3022)

    public static class Station3022
    {
        /// <summary>3022 扫码请求到位 (PLC -> DPS)。</summary>
        public static readonly DevicePoint<bool> ScanRequest =
            new(new DevicePointKey(ProfileId, "Station3022.ScanRequest"), DeviceAccess.ReadObserve);

        /// <summary>3022 请求 DPS 发送数据 (PLC -> DPS)。</summary>
        public static readonly DevicePoint<bool> DataRequest =
            new(new DevicePointKey(ProfileId, "Station3022.DataRequest"), DeviceAccess.ReadObserve);

        /// <summary>3022 回复 DPS 数据接收完成 (PLC -> DPS)。</summary>
        public static readonly DevicePoint<bool> DataAck =
            new(new DevicePointKey(ProfileId, "Station3022.DataAck"), DeviceAccess.ReadObserve);

        /// <summary>3022 扫码完成应答 (DPS -> PLC)。</summary>
        public static readonly DevicePoint<bool> ScanDone =
            new(new DevicePointKey(ProfileId, "Station3022.ScanDone"), DeviceAccess.WriteOnly);

        /// <summary>3022 当前纸箱条码（可随请求提供，DPS 写回复扫结果，STRING[40]）。</summary>
        public static readonly DevicePoint<string> Barcode =
            new(new DevicePointKey(ProfileId, "Station3022.Barcode"), DeviceAccess.ReadWrite);
    }

    #endregion

    #region 分流工位 (3026)

    public static class Station3026
    {
        /// <summary>3026 分流目的地决策 (DPS -> PLC, INT, 1:下层, 2:上层)。</summary>
        public static readonly DevicePoint<short> Destination =
            new(new DevicePointKey(ProfileId, "Station3026.Destination"), DeviceAccess.WriteOnly);
    }

    #endregion

    #region 1# 码垛抓取位 (P3028, 下层/A区)

    public static class Station3028
    {
        /// <summary>3028 数据就绪发送 (PLC -> DPS)。</summary>
        public static readonly DevicePoint<bool> DataReady =
            new(new DevicePointKey(ProfileId, "Station3028.DataReady"), DeviceAccess.ReadObserve);

        /// <summary>3028 取料请求 (PLC -> DPS，触发机械手取料)。</summary>
        public static readonly DevicePoint<bool> PickRequest =
            new(new DevicePointKey(ProfileId, "Station3028.PickRequest"), DeviceAccess.ReadObserve);

        /// <summary>3028 当前纸箱条码 (PLC -> DPS, STRING[40])。</summary>
        public static readonly DevicePoint<string> Barcode =
            new(new DevicePointKey(ProfileId, "Station3028.Barcode"), DeviceAccess.ReadObserve);

        /// <summary>3028 箱体毛重 (PLC -> DPS, REAL)。</summary>
        public static readonly DevicePoint<float> GrossWeight =
            new(new DevicePointKey(ProfileId, "Station3028.GrossWeight"), DeviceAccess.ReadObserve);

        /// <summary>3028 箱体净重 (PLC -> DPS, REAL)。</summary>
        public static readonly DevicePoint<float> NetWeight =
            new(new DevicePointKey(ProfileId, "Station3028.NetWeight"), DeviceAccess.ReadObserve);

        /// <summary>3028 箱子长度 (PLC -> DPS, REAL, mm)。</summary>
        public static readonly DevicePoint<float> BoxLength =
            new(new DevicePointKey(ProfileId, "Station3028.BoxLength"), DeviceAccess.ReadObserve);

        /// <summary>3028 箱子宽度 (PLC -> DPS, REAL, mm)。</summary>
        public static readonly DevicePoint<float> BoxWidth =
            new(new DevicePointKey(ProfileId, "Station3028.BoxWidth"), DeviceAccess.ReadObserve);

        /// <summary>3028 箱子高度 (PLC -> DPS, REAL, mm)。</summary>
        public static readonly DevicePoint<float> BoxHeight =
            new(new DevicePointKey(ProfileId, "Station3028.BoxHeight"), DeviceAccess.ReadObserve);

        /// <summary>3028 数据接收完成 (DPS -> PLC)。</summary>
        public static readonly DevicePoint<bool> DataAck =
            new(new DevicePointKey(ProfileId, "Station3028.DataAck"), DeviceAccess.WriteOnly);

        /// <summary>3028 取料动作完成 (DPS -> PLC，放行信号)。</summary>
        public static readonly DevicePoint<bool> PickDone =
            new(new DevicePointKey(ProfileId, "Station3028.PickDone"), DeviceAccess.WriteOnly);

        /// <summary>3028 不良品标识 (DPS -> PLC, INT, 1:OK, 2:NG)。</summary>
        public static readonly DevicePoint<short> QualityFlag =
            new(new DevicePointKey(ProfileId, "Station3028.QualityFlag"), DeviceAccess.WriteOnly);
    }

    #endregion

    #region 2# 码垛抓取位 (P3032, 上层/B区)

    public static class Station3032
    {
        /// <summary>3032 数据就绪发送 (PLC -> DPS)。</summary>
        public static readonly DevicePoint<bool> DataReady =
            new(new DevicePointKey(ProfileId, "Station3032.DataReady"), DeviceAccess.ReadObserve);

        /// <summary>3032 取料请求 (PLC -> DPS，触发机械手取料)。</summary>
        public static readonly DevicePoint<bool> PickRequest =
            new(new DevicePointKey(ProfileId, "Station3032.PickRequest"), DeviceAccess.ReadObserve);

        /// <summary>3032 当前纸箱条码 (PLC -> DPS, STRING[40])。</summary>
        public static readonly DevicePoint<string> Barcode =
            new(new DevicePointKey(ProfileId, "Station3032.Barcode"), DeviceAccess.ReadObserve);

        /// <summary>3032 箱体毛重 (PLC -> DPS, REAL)。</summary>
        public static readonly DevicePoint<float> GrossWeight =
            new(new DevicePointKey(ProfileId, "Station3032.GrossWeight"), DeviceAccess.ReadObserve);

        /// <summary>3032 箱体净重 (PLC -> DPS, REAL)。</summary>
        public static readonly DevicePoint<float> NetWeight =
            new(new DevicePointKey(ProfileId, "Station3032.NetWeight"), DeviceAccess.ReadObserve);

        /// <summary>3032 箱子长度 (PLC -> DPS, REAL, mm)。</summary>
        public static readonly DevicePoint<float> BoxLength =
            new(new DevicePointKey(ProfileId, "Station3032.BoxLength"), DeviceAccess.ReadObserve);

        /// <summary>3032 箱子宽度 (PLC -> DPS, REAL, mm)。</summary>
        public static readonly DevicePoint<float> BoxWidth =
            new(new DevicePointKey(ProfileId, "Station3032.BoxWidth"), DeviceAccess.ReadObserve);

        /// <summary>3032 箱子高度 (PLC -> DPS, REAL, mm)。</summary>
        public static readonly DevicePoint<float> BoxHeight =
            new(new DevicePointKey(ProfileId, "Station3032.BoxHeight"), DeviceAccess.ReadObserve);

        /// <summary>3032 不良品标识 (PLC -> DPS, INT, 1:OK, 2:NG)。</summary>
        public static readonly DevicePoint<short> QualityFlag =
            new(new DevicePointKey(ProfileId, "Station3032.QualityFlag"), DeviceAccess.ReadObserve);

        /// <summary>3032 写入不良品标识 (DPS -> PLC, INT, 1:OK, 2:NG)。</summary>
        public static readonly DevicePoint<short> WriteQualityFlag =
            new(new DevicePointKey(ProfileId, "Station3032.WriteQualityFlag"), DeviceAccess.WriteOnly);

        /// <summary>3032 数据接收完成 (DPS -> PLC)。</summary>
        public static readonly DevicePoint<bool> DataAck =
            new(new DevicePointKey(ProfileId, "Station3032.DataAck"), DeviceAccess.WriteOnly);

        /// <summary>3032 取料动作完成 (DPS -> PLC，放行信号)。</summary>
        public static readonly DevicePoint<bool> PickDone =
            new(new DevicePointKey(ProfileId, "Station3032.PickDone"), DeviceAccess.WriteOnly);
    }

    #endregion

    /// <summary>Profile 描述符（非泛型，供 Binding 编译校验与枚举）。</summary>
    public static DeviceProfileDescriptor Descriptor { get; } = new(
        ProfileId,
        "V1",
        [
            // 全线基础与心跳
            new DevicePointDefinition("Watchdog.LocalHeartbeat", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Watchdog.RemoteHeartbeat", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Recipe.BoxLength", DeviceAccess.WriteOnly, typeof(float)),
            new DevicePointDefinition("Recipe.BoxWidth", DeviceAccess.WriteOnly, typeof(float)),
            new DevicePointDefinition("Recipe.BoxHeight", DeviceAccess.WriteOnly, typeof(float)),

            // 1# 扫码工位 (3011)
            new DevicePointDefinition("Station3011.ScanRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3011.ScanDone", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Station3011.ScanFailed", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Station3011.Barcode", DeviceAccess.WriteOnly, typeof(string)),

            // 称重工位 (3012)
            new DevicePointDefinition("Station3012.ScaleRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3012.DataRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3012.DataAck", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3012.ScaleDone", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Station3012.GrossWeight", DeviceAccess.WriteOnly, typeof(float)),
            new DevicePointDefinition("Station3012.NetWeight", DeviceAccess.WriteOnly, typeof(float)),
            new DevicePointDefinition("Station3012.QualityFlag", DeviceAccess.WriteOnly, typeof(short)),
            new DevicePointDefinition("Station3012.Barcode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Station3012.PlcGrossWeight", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3012.PlcNetWeight", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3012.BoxLength", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3012.BoxWidth", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3012.BoxHeight", DeviceAccess.ReadObserve, typeof(float)),

            // 2# 扫码工位 (3022)
            new DevicePointDefinition("Station3022.ScanRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3022.DataRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3022.DataAck", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3022.ScanDone", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Station3022.Barcode", DeviceAccess.ReadWrite, typeof(string)),

            // 分流工位 (3026)
            new DevicePointDefinition("Station3026.Destination", DeviceAccess.WriteOnly, typeof(short)),

            // 1# 码垛抓取位 (P3028)
            new DevicePointDefinition("Station3028.DataReady", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3028.PickRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3028.Barcode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Station3028.GrossWeight", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3028.NetWeight", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3028.BoxLength", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3028.BoxWidth", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3028.BoxHeight", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3028.DataAck", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Station3028.PickDone", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Station3028.QualityFlag", DeviceAccess.WriteOnly, typeof(short)),

            // 2# 码垛抓取位 (P3032)
            new DevicePointDefinition("Station3032.DataReady", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3032.PickRequest", DeviceAccess.ReadObserve, typeof(bool)),
            new DevicePointDefinition("Station3032.Barcode", DeviceAccess.ReadObserve, typeof(string)),
            new DevicePointDefinition("Station3032.GrossWeight", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3032.NetWeight", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3032.BoxLength", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3032.BoxWidth", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3032.BoxHeight", DeviceAccess.ReadObserve, typeof(float)),
            new DevicePointDefinition("Station3032.QualityFlag", DeviceAccess.ReadObserve, typeof(short)),
            new DevicePointDefinition("Station3032.WriteQualityFlag", DeviceAccess.WriteOnly, typeof(short)),
            new DevicePointDefinition("Station3032.DataAck", DeviceAccess.WriteOnly, typeof(bool)),
            new DevicePointDefinition("Station3032.PickDone", DeviceAccess.WriteOnly, typeof(bool)),
        ],
        []);

    /// <summary>输送线在现场西门子 S7-1500 PLC 环境下的默认 OPC UA NodeId 映射（对齐 Migration 0035 与生产环境 192.168.105.50）。</summary>
    public static IReadOnlyDictionary<string, string> DefaultOpcUaNodeIds { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Watchdog.LocalHeartbeat"] = "ns=3;s=\"PLC_TO\".\"本站通讯心跳\"",
        ["Watchdog.RemoteHeartbeat"] = "ns=3;s=\"TO_PLC\".\"远程通讯心跳\"",
        ["Recipe.BoxLength"] = "ns=3;s=\"TO_PLC\".\"箱子长度\"",
        ["Recipe.BoxWidth"] = "ns=3;s=\"TO_PLC\".\"箱子宽度\"",
        ["Recipe.BoxHeight"] = "ns=3;s=\"TO_PLC\".\"箱子高度\"",
        ["Station3011.ScanRequest"] = "ns=3;s=\"PLC_TO\".\"3011扫码请求\"",
        ["Station3011.ScanDone"] = "ns=3;s=\"TO_PLC\".\"3011扫码完成\"",
        ["Station3011.ScanFailed"] = "ns=3;s=\"TO_PLC\".\"3011扫码失败\"",
        ["Station3011.Barcode"] = "ns=3;s=\"TO_PLC\".\"3011条码\"",
        ["Station3012.ScaleRequest"] = "ns=3;s=\"PLC_TO\".\"3012称重请求\"",
        ["Station3012.DataRequest"] = "ns=3;s=\"PLC_TO\".\"3012数据请求\"",
        ["Station3012.DataAck"] = "ns=3;s=\"PLC_TO\".\"3012数据接收完成\"",
        ["Station3012.ScaleDone"] = "ns=3;s=\"TO_PLC\".\"3012称重完成\"",
        ["Station3012.GrossWeight"] = "ns=3;s=\"TO_PLC\".\"毛重\"",
        ["Station3012.NetWeight"] = "ns=3;s=\"TO_PLC\".\"净重\"",
        ["Station3012.QualityFlag"] = "ns=3;s=\"TO_PLC\".\"3012不良品标识\"",
        ["Station3012.Barcode"] = "ns=3;s=\"PLC_TO\".\"3012条码\"",
        ["Station3012.PlcGrossWeight"] = "ns=3;s=\"PLC_TO\".\"3012毛重\"",
        ["Station3012.PlcNetWeight"] = "ns=3;s=\"PLC_TO\".\"3012净重\"",
        ["Station3012.BoxLength"] = "ns=3;s=\"PLC_TO\".\"3012箱子长度\"",
        ["Station3012.BoxWidth"] = "ns=3;s=\"PLC_TO\".\"3012箱子宽度\"",
        ["Station3012.BoxHeight"] = "ns=3;s=\"PLC_TO\".\"3012箱子高度\"",
        ["Station3022.ScanRequest"] = "ns=3;s=\"PLC_TO\".\"3022扫码请求\"",
        ["Station3022.DataRequest"] = "ns=3;s=\"PLC_TO\".\"3022数据请求\"",
        ["Station3022.DataAck"] = "ns=3;s=\"PLC_TO\".\"3022数据接收完成\"",
        ["Station3022.ScanDone"] = "ns=3;s=\"TO_PLC\".\"3022扫码完成\"",
        ["Station3022.Barcode"] = "ns=3;s=\"TO_PLC\".\"3022条码\"",
        ["Station3026.Destination"] = "ns=3;s=\"TO_PLC\".\"3026目的地\"",
        ["Station3028.DataReady"] = "ns=3;s=\"PLC_TO\".\"3028数据发送\"",
        ["Station3028.PickRequest"] = "ns=3;s=\"PLC_TO\".\"3028取料请求\"",
        ["Station3028.Barcode"] = "ns=3;s=\"PLC_TO\".\"3028条码\"",
        ["Station3028.GrossWeight"] = "ns=3;s=\"PLC_TO\".\"3028毛重\"",
        ["Station3028.NetWeight"] = "ns=3;s=\"PLC_TO\".\"3028净重\"",
        ["Station3028.BoxLength"] = "ns=3;s=\"PLC_TO\".\"3028箱子长度\"",
        ["Station3028.BoxWidth"] = "ns=3;s=\"PLC_TO\".\"3028箱子宽度\"",
        ["Station3028.BoxHeight"] = "ns=3;s=\"PLC_TO\".\"3028箱子高度\"",
        ["Station3028.DataAck"] = "ns=3;s=\"TO_PLC\".\"3028数据接收完成\"",
        ["Station3028.PickDone"] = "ns=3;s=\"TO_PLC\".\"3028取料完成\"",
        ["Station3028.QualityFlag"] = "ns=3;s=\"TO_PLC\".\"3028不良品标识\"",
        ["Station3032.DataReady"] = "ns=3;s=\"PLC_TO\".\"3032数据发送\"",
        ["Station3032.PickRequest"] = "ns=3;s=\"PLC_TO\".\"3032取料请求\"",
        ["Station3032.Barcode"] = "ns=3;s=\"PLC_TO\".\"3032条码\"",
        ["Station3032.GrossWeight"] = "ns=3;s=\"PLC_TO\".\"3032毛重\"",
        ["Station3032.NetWeight"] = "ns=3;s=\"PLC_TO\".\"3032净重\"",
        ["Station3032.BoxLength"] = "ns=3;s=\"PLC_TO\".\"3032箱子长度\"",
        ["Station3032.BoxWidth"] = "ns=3;s=\"PLC_TO\".\"3032箱子宽度\"",
        ["Station3032.BoxHeight"] = "ns=3;s=\"PLC_TO\".\"3032箱子高度\"",
        ["Station3032.QualityFlag"] = "ns=3;s=\"PLC_TO\".\"3032不良品标识\"",
        ["Station3032.WriteQualityFlag"] = "ns=3;s=\"TO_PLC\".\"3032不良品标识\"",
        ["Station3032.DataAck"] = "ns=3;s=\"TO_PLC\".\"3032数据接收完成\"",
        ["Station3032.PickDone"] = "ns=3;s=\"TO_PLC\".\"3032取料完成\""
    };
}
