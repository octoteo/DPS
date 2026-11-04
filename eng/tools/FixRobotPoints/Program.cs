using System;
using System.IO;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Domec.DPS.Eng.Tools;

public static class Program
{
    public static int Main(string[] args)
    {
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var dbPath = args.Length > 0 ? args[0] : @"D:\Dev\Domec\DPS\backend\src\Domec.DPS.Server\data\production.db";
        var checkOnly = args.Length > 1 && bool.TryParse(args[1], out var c) && c;

        if (!File.Exists(dbPath))
        {
            Console.WriteLine($"[ERROR] 指定的数据库文件不存在: {dbPath}");
            return 1;
        }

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
}
