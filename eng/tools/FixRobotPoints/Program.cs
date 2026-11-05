using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Domec.DPS.Eng.Tools;

/// <summary>
/// ROBOT-01/02 码垛机械手测点绑定治理与直接正交化热修复独立工具。
/// 功能：
/// 1. 修复 ROBOT-01 中误绑的 B 区 OPC UA 测点（替换为读取A区变量）；
/// 2. 彻底剔除 ROBOT-01 / ROBOT-02 台账中残留的历史过渡别名（Status.Online, Position.ActualX 等 11 项）；
/// 3. 自动补齐 ROBOT-01 / ROBOT-02 中对应的 A/B 区正交测点（Position.A/B.*, Status.A/B.*, Pallet.A/B.*）；
/// 4. 原子同步更新 device_ledger 与 device_config_assets。
/// </summary>
public static class Program
{
    private static readonly HashSet<string> LegacyKeys = new(StringComparer.Ordinal)
    {
        "Status.Online",
        "Status.RunState",
        "Position.ActualX",
        "Position.ActualY",
        "Position.ActualZ",
        "Position.ActualR",
        "Pallet.CurrentCode",
        "Pallet.CurrentTotalLayers",
        "Pallet.CurrentTotalBoxes",
        "Pallet.CurrentLayer",
        "Pallet.CurrentBox"
    };

    private static readonly Dictionary<string, (string nodeId, string? dataType)> AOrthoPoints = new(StringComparer.Ordinal)
    {
        ["Status.A.Online"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"机械手在线状态\"", null),
        ["Status.A.RunState"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"机械手运行状态\"", "Int32"),
        ["Position.A.ActualX"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"X轴当前坐标\"", "Double"),
        ["Position.A.ActualY"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"Y轴当前坐标\"", "Double"),
        ["Position.A.ActualZ"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"Z轴当前坐标\"", "Double"),
        ["Position.A.ActualR"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"R轴当前坐标\"", "Double"),
        ["Pallet.A.CurrentCode"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前码垛编号\"", null),
        ["Pallet.A.CurrentTotalLayers"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前垛总层数\"", "Int32"),
        ["Pallet.A.CurrentTotalBoxes"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前垛总箱数\"", "Int32"),
        ["Pallet.A.CurrentLayer"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前码层数\"", "Int32"),
        ["Pallet.A.CurrentBox"] = ("ns=3;s=\"PLC状态变量\".\"读取A区变量\".\"当前码箱数\"", "Int32"),
    };

    private static readonly Dictionary<string, (string nodeId, string? dataType)> BOrthoPoints = new(StringComparer.Ordinal)
    {
        ["Status.B.Online"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"机械手在线状态\"", null),
        ["Status.B.RunState"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"机械手运行状态\"", "Int32"),
        ["Position.B.ActualX"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"X轴当前坐标\"", "Double"),
        ["Position.B.ActualY"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"Y轴当前坐标\"", "Double"),
        ["Position.B.ActualZ"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"Z轴当前坐标\"", "Double"),
        ["Position.B.ActualR"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"R轴当前坐标\"", "Double"),
        ["Pallet.B.CurrentCode"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"当前码垛编号\"", null),
        ["Pallet.B.CurrentTotalLayers"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"当前垛总层数\"", "Int32"),
        ["Pallet.B.CurrentTotalBoxes"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"当前垛总箱数\"", "Int32"),
        ["Pallet.B.CurrentLayer"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"当前码层数\"", "Int32"),
        ["Pallet.B.CurrentBox"] = ("ns=3;s=\"PLC状态变量\".\"读取B区变量\".\"当前码箱数\"", "Int32"),
    };

    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var dbPath = ResolveDatabasePath(args);
        var checkOnly = args.Length > 1 && bool.TryParse(args[1], out var c) && c;

        if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
        {
            Console.WriteLine("[ERROR] 未能定位有效的数据库文件。");
            if (!string.IsNullOrWhiteSpace(dbPath))
            {
                Console.WriteLine($"        探测路径不存在: {dbPath}");
            }
            Console.WriteLine("        请通过命令行参数传入路径: dotnet run -- <path-to-db> [checkOnly:true|false]");
            Console.WriteLine("        或配置 DPS_DATA_ROOT 环境变量。");
            return 1;
        }

        Console.WriteLine($"[INFO] 锁定目标数据库: {dbPath}");

        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();

        using var checkTableCmd = conn.CreateCommand();
        checkTableCmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='device_ledger';";
        var tableExists = Convert.ToInt32(checkTableCmd.ExecuteScalar()) > 0;
        if (!tableExists)
        {
            Console.WriteLine("[INFO] 目标数据库尚未初始化 device_ledger 表，跳过处理。");
            return 0;
        }

        var robotIds = new[] { "ROBOT-01", "ROBOT-02" };
        bool hasChanges = false;

        foreach (var robotId in robotIds)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT binding_profile FROM device_ledger WHERE device_id = @id;";
            cmd.Parameters.AddWithValue("@id", robotId);
            var rawObj = cmd.ExecuteScalar();
            if (rawObj == null || rawObj is DBNull)
            {
                Console.WriteLine($"[INFO] device_ledger 表中未找到 {robotId} 记录，跳过。");
                continue;
            }

            var json = (string)rawObj;
            var node = JsonNode.Parse(json);
            if (node is not JsonObject rootObj || !rootObj.TryGetPropertyValue("points", out var pointsNode) || pointsNode is not JsonObject pointsObj)
            {
                continue;
            }

            int legacyRemoved = 0;
            foreach (var key in LegacyKeys)
            {
                if (pointsObj.Remove(key))
                {
                    legacyRemoved++;
                }
            }

            int fixedNamespace = 0;
            if (robotId == "ROBOT-01")
            {
                // 确保 A 区机械手测点全部使用读取A区变量
                foreach (var prop in pointsObj)
                {
                    if (prop.Value is JsonObject pointObj && pointObj.TryGetPropertyValue("nodeId", out var nodeIdNode))
                    {
                        var rawNodeId = nodeIdNode?.ToString();
                        if (rawNodeId != null && rawNodeId.Contains("读取B区变量", StringComparison.Ordinal))
                        {
                            var fixedNodeId = rawNodeId.Replace("读取B区变量", "读取A区变量", StringComparison.Ordinal);
                            pointObj["nodeId"] = fixedNodeId;
                            fixedNamespace++;
                        }
                    }
                }
            }

            int orthoInjected = 0;
            var targetOrthoDict = robotId == "ROBOT-01" ? AOrthoPoints : BOrthoPoints;
            foreach (var (k, v) in targetOrthoDict)
            {
                if (!pointsObj.ContainsKey(k))
                {
                    var pNode = new JsonObject
                    {
                        ["kind"] = "Point",
                        ["nodeId"] = v.nodeId
                    };
                    if (v.dataType != null)
                    {
                        pNode["dataType"] = v.dataType;
                    }
                    pointsObj[k] = pNode;
                    orthoInjected++;
                }
            }

            Console.WriteLine($"[{robotId} 现状] 剔除旧别名: {legacyRemoved} 项, 补齐正交测点: {orthoInjected} 项, 修复区属命名空间: {fixedNamespace} 项 (总测点: {pointsObj.Count})");

            if (legacyRemoved > 0 || orthoInjected > 0 || fixedNamespace > 0)
            {
                hasChanges = true;
                if (!checkOnly)
                {
                    using var tx = conn.BeginTransaction();
                    try
                    {
                        var updatedJson = rootObj.ToJsonString(new JsonSerializerOptions { WriteIndented = false });
                        using var updateCmd = conn.CreateCommand();
                        updateCmd.Transaction = tx;
                        updateCmd.CommandText = @"
                            UPDATE device_ledger
                            SET binding_profile = @json, updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
                            WHERE device_id = @id;

                            UPDATE device_config_assets
                            SET content_json = @json
                            WHERE asset_key = @assetKey;
                        ";
                        updateCmd.Parameters.AddWithValue("@json", updatedJson);
                        updateCmd.Parameters.AddWithValue("@id", robotId);
                        updateCmd.Parameters.AddWithValue("@assetKey", $"{robotId}/binding");
                        var affected = updateCmd.ExecuteNonQuery();
                        tx.Commit();
                        Console.WriteLine($"[SUCCESS] {robotId} 修复与正交对齐成功，事务已提交！受影响行数: {affected}");
                    }
                    catch (Exception ex)
                    {
                        tx.Rollback();
                        Console.WriteLine($"[ERROR] {robotId} 修复失败，事务已回滚: {ex.Message}");
                        return 3;
                    }
                }
            }
        }

        if (!hasChanges)
        {
            Console.WriteLine("[SUCCESS] 机械手设备台账已完全符合直接正交化物理规范，零残留无区属别名！");
            return 0;
        }

        if (checkOnly)
        {
            Console.WriteLine("[INFO] 当前处于仅检查模式 (CheckOnly)，存在待优化项。");
            return 1;
        }

        Console.WriteLine("[VERIFIED] 实机数据库治理完成，双机械手台账已就绪！");
        return 0;
    }

    /// <summary>
    /// 智能解析与多级回退探测数据库路径。
    /// </summary>
    private static string? ResolveDatabasePath(string[] args)
    {
        if (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
        {
            return Path.GetFullPath(args[0]);
        }

        var envDataRoot = Environment.GetEnvironmentVariable("DPS_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(envDataRoot))
        {
            var p1 = Path.Combine(envDataRoot, "production.db");
            if (File.Exists(p1)) return Path.GetFullPath(p1);
            var p2 = Path.Combine(envDataRoot, "business.sqlite");
            if (File.Exists(p2)) return Path.GetFullPath(p2);
        }

        var searchRoots = new[]
        {
            Directory.GetCurrentDirectory(),
            AppContext.BaseDirectory
        };

        foreach (var root in searchRoots)
        {
            var current = new DirectoryInfo(root);
            while (current != null)
            {
                var candidates = new[]
                {
                    Path.Combine(current.FullName, "backend", "src", "Domec.DPS.Server", "data", "production.db"),
                    Path.Combine(current.FullName, "backend", "src", "Domec.DPS.Server", "data", "business.sqlite"),
                    Path.Combine(current.FullName, "data", "production.db"),
                    Path.Combine(current.FullName, "data", "business.sqlite"),
                    Path.Combine(current.FullName, "production.db"),
                    Path.Combine(current.FullName, "business.sqlite")
                };

                foreach (var c in candidates)
                {
                    if (File.Exists(c)) return c;
                }

                current = current.Parent;
            }
        }

        return null;
    }
}
