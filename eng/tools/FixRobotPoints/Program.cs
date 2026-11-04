using System;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Domec.DPS.Eng.Tools;

/// <summary>
/// ROBOT-01 A 区码垛机械手测点绑定治理与热修复独立工具。
/// 用于自动化诊断与原子修复生产数据库中 ROBOT-01 误绑的 B 区 OPC UA 测点。
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        var dbPath = ResolveDatabasePath(args);
        var checkOnly = args.Length > 1 && bool.TryParse(args[1], out var c) && c;

        if (string.IsNullOrWhiteSpace(dbPath) || !File.Exists(dbPath))
        {
            Console.WriteLine("[ERROR] 未能定位有效的 production.db 数据库文件。");
            if (!string.IsNullOrWhiteSpace(dbPath))
            {
                Console.WriteLine($"        探测路径不存在: {dbPath}");
            }
            Console.WriteLine("        请通过命令行参数传入路径: dotnet run -- <path-to-production.db> [checkOnly:true|false]");
            Console.WriteLine("        或配置 DPS_DATA_ROOT 环境变量。");
            return 1;
        }

        Console.WriteLine($"[INFO] 锁定目标数据库: {dbPath}");

        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-01';";
        var rawObj = cmd.ExecuteScalar();
        if (rawObj == null || rawObj is DBNull)
        {
            Console.WriteLine("[ERROR] device_ledger 表中未找到 ROBOT-01 的设备台账记录！");
            return 2;
        }

        var json = (string)rawObj;
        using var doc = JsonDocument.Parse(json);
        var points = doc.RootElement.GetProperty("points");

        var badMarker = "读取B区变量";
        var goodMarker = "读取A区变量";

        int snippetIdx = json.IndexOf(badMarker, StringComparison.Ordinal);
        if (snippetIdx >= 0)
        {
            int start = Math.Max(0, snippetIdx - 25);
            int len = Math.Min(json.Length - start, 50);
            Console.WriteLine($"[诊断] 原始 JSON 片段: {json.Substring(start, len)}");
        }

        int wrongBCount = 0;
        int correctACount = 0;
        foreach (var p in points.EnumerateObject())
        {
            var s = p.Value.ToString();
            if (s.Contains(badMarker, StringComparison.Ordinal))
            {
                wrongBCount++;
                Console.WriteLine($"[发现异常误绑] {p.Name} => {s}");
            }
            else if (s.Contains(goodMarker, StringComparison.Ordinal))
            {
                correctACount++;
            }
        }

        Console.WriteLine($"\n[检测现状] ROBOT-01 绑定中: 异常 '{badMarker}' = {wrongBCount} 项, 正确 '{goodMarker}' = {correctACount} 项");

        if (wrongBCount == 0)
        {
            Console.WriteLine("[SUCCESS] ROBOT-01 点位台账已完全符合 A 区物理命名空间规范，无需修复！");
            return 0;
        }

        if (checkOnly)
        {
            Console.WriteLine("[INFO] 当前处于仅检查模式 (CheckOnly)，未对数据库执行写入。");
            return 1;
        }

        Console.WriteLine("\n[执行修复] 正在原子事务中更正 ROBOT-01 的 11 项核心测点至 '读取A区变量'...");
        using var tx = conn.BeginTransaction();
        try
        {
            using var updateCmd = conn.CreateCommand();
            updateCmd.Transaction = tx;
            updateCmd.CommandText = @"
                UPDATE device_ledger
                SET
                    binding_profile = REPLACE(binding_profile, '\""读取B区变量\""', '\""读取A区变量\""'),
                    updated_at_utc = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
                WHERE device_id = 'ROBOT-01';

                UPDATE device_config_assets
                SET
                    content_json = (SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-01')
                WHERE asset_key = 'ROBOT-01/binding';
            ";

            var affected = updateCmd.ExecuteNonQuery();
            tx.Commit();
            Console.WriteLine($"[SUCCESS] 数据库事务提交成功！受影响行数: {affected}");
        }
        catch (Exception ex)
        {
            tx.Rollback();
            Console.WriteLine($"[ERROR] 修复失败，事务已回滚: {ex.Message}");
            return 3;
        }

        // 复验
        using var verifyCmd = conn.CreateCommand();
        verifyCmd.CommandText = "SELECT binding_profile FROM device_ledger WHERE device_id = 'ROBOT-01';";
        var verifiedRaw = verifyCmd.ExecuteScalar();
        if (verifiedRaw is string verifiedJson)
        {
            using var verifiedDoc = JsonDocument.Parse(verifiedJson);
            var verifiedPoints = verifiedDoc.RootElement.GetProperty("points");

            int finalWrong = 0;
            foreach (var p in verifiedPoints.EnumerateObject())
            {
                if (p.Value.ToString().Contains(badMarker, StringComparison.Ordinal)) finalWrong++;
            }

            if (finalWrong == 0)
            {
                Console.WriteLine("[VERIFIED] 复验证明：ROBOT-01 异常 B 区变量残留已清零 (0)，全部就绪！");
                return 0;
            }
            else
            {
                Console.WriteLine($"[WARNING] 复验仍存在 {finalWrong} 项未纠正变量！");
                return 4;
            }
        }

        return 0;
    }

    /// <summary>
    /// 智能解析与多级回退探测 production.db 路径。
    /// 优先级：命令行参数 -> 环境变量 DPS_DATA_ROOT -> 工作目录与程序目录向上回溯探测。
    /// </summary>
    private static string? ResolveDatabasePath(string[] args)
    {
        // 1. 显式命令行参数第一优先
        if (args.Length > 0 && !string.IsNullOrWhiteSpace(args[0]))
        {
            return Path.GetFullPath(args[0]);
        }

        // 2. 环境变量 DPS_DATA_ROOT 第二优先
        var envDataRoot = Environment.GetEnvironmentVariable("DPS_DATA_ROOT");
        if (!string.IsNullOrWhiteSpace(envDataRoot))
        {
            var envCandidate = Path.Combine(envDataRoot, "production.db");
            if (File.Exists(envCandidate)) return Path.GetFullPath(envCandidate);
        }

        // 3. 基于当前工作目录及应用程序所在基目录向上回溯探测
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
                // 常见开发目录结构
                var candidateDev = Path.Combine(current.FullName, "backend", "src", "Domec.DPS.Server", "data", "production.db");
                if (File.Exists(candidateDev)) return candidateDev;

                // 独立部署/发布目录结构
                var candidateDeploy = Path.Combine(current.FullName, "data", "production.db");
                if (File.Exists(candidateDeploy)) return candidateDeploy;

                // 就地同级目录结构
                var candidateLocal = Path.Combine(current.FullName, "production.db");
                if (File.Exists(candidateLocal)) return candidateLocal;

                current = current.Parent;
            }
        }

        return null;
    }
}
