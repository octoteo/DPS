using System.Collections.Concurrent;
using System.Globalization;
using Domec.DPS.Communication.Abstractions.Bindings;
using Domec.DPS.Simulation.Configuration;
using Domec.DPS.Simulation.Modbus;
using Domec.DPS.Simulation.OpcUa;
using Domec.DPS.Simulation.Tcp;
using Microsoft.Extensions.Logging;

namespace Domec.DPS.Simulation;

public sealed record SimulatedDeviceStatusDto(
    string Id,
    string Type,
    string Endpoint,
    int Port,
    bool Running,
    IReadOnlyList<string> InjectedFaults);

public sealed record SimulationStatusResponseDto(
    bool IsReady,
    int DeviceCount,
    IReadOnlyList<SimulatedDeviceStatusDto> Devices);

/// <summary>已启动的虚拟设备条目（统一寻址：控制台命令按 Id 解析）。</summary>
internal sealed record SimulatedDevice(string Id, SimulatedDeviceType Type, object Simulator);

/// <summary>
/// 模拟器宿主（Task 12.1）：按 simulation.json 启动三类虚拟设备，
/// 提供控制台命令（stdin）与 HTTP API 运行时控制——set 点位值 / inject fault / resume / restart / status / quit。
/// </summary>
public sealed class SimulationHost : IAsyncDisposable
{
    private static readonly string[] KnownFaultKinds =
    [
        "exception", "latency", "silent", "noreply", "delay", "duplicate", "garbage",
        "split", "sticky", "disconnect", "uncertain", "bad", "timeout",
    ];

    private readonly SimulationConfiguration _configuration;
    private readonly ILogger _logger;
    private readonly List<SimulatedDevice> _devices = [];
    private readonly ConcurrentDictionary<string, HashSet<string>> _activeFaults = new(StringComparer.OrdinalIgnoreCase);
    private int _disposed;

    private SimulationHost(SimulationConfiguration configuration, ILogger logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    /// <summary>按配置启动全部虚拟设备（单台启动失败抛异常，宿主退出码非 0）。</summary>
    public static async Task<SimulationHost> StartAsync(
        SimulationConfiguration configuration,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        var host = new SimulationHost(configuration, logger);
        foreach (var device in configuration.Devices)
        {
            await host.StartDeviceAsync(device, cancellationToken).ConfigureAwait(false);
        }

        SimulationLog.HostReady(logger, host._devices.Count);
        return host;
    }

    private async Task StartDeviceAsync(SimulatedDeviceConfiguration device, CancellationToken cancellationToken)
    {
        switch (device.Type)
        {
            case SimulatedDeviceType.OpcUa:
            {
                var isPlcHandshake = string.Equals(device.Preset, "PlcHandshake", StringComparison.Ordinal);
                var options = new OpcUaDeviceSimulatorOptions
                {
                    DeviceId = device.Id,
                    Host = device.Host ?? "127.0.0.1",
                    Port = device.Port ?? 0,
                    ExecutionDelayMs = device.ExecutionDelayMs ?? 500,
                    PkiRoot = device.PkiRoot,
                    ValueOverrides = ConvertValueOverrides(device.Values),
                    Script = isPlcHandshake ? "PlcHandshake" : null,
                    Variables = isPlcHandshake ? OpcUaDeviceSimulator.PlcHandshakeVariables() : null,
                    BoxCount = ParseIntOverride(device.Values, "simBoxCount", 3),
                    NgEvery = ParseIntOverride(device.Values, "simNgEvery", 0),
                    ScriptStartDelayMs = ParseIntOverride(device.Values, "simStartDelayMs", 0),
                };
                var simulator = await OpcUaDeviceSimulator.StartAsync(options, _logger, cancellationToken).ConfigureAwait(false);
                _devices.Add(new SimulatedDevice(device.Id, device.Type, simulator));
                break;
            }

            case SimulatedDeviceType.ModbusTcp:
            {
                var options = new ModbusSlaveSimulatorOptions
                {
                    DeviceId = device.Id,
                    Host = device.Host ?? "127.0.0.1",
                    Port = device.Port ?? 0,
                    UnitId = device.UnitId ?? 1,
                    InitialCoils = ParseAddressMap(device.Coils),
                    InitialDiscreteInputs = ParseAddressMap(device.DiscreteInputs),
                    InitialHoldingRegisters = ParseAddressMap(device.HoldingRegisters),
                    InitialInputRegisters = ParseAddressMap(device.InputRegisters),
                    Toggles = device.Toggles ?? [],
                    Counters = device.Counters ?? [],
                };
                var simulator = await ModbusSlaveSimulator.StartAsync(options, _logger, cancellationToken).ConfigureAwait(false);
                _devices.Add(new SimulatedDevice(device.Id, device.Type, simulator));
                break;
            }

            case SimulatedDeviceType.CustomTcp:
            {
                var options = new CustomTcpDeviceSimulatorOptions
                {
                    DeviceId = device.Id,
                    Host = device.Host ?? "127.0.0.1",
                    Port = device.Port ?? 0,
                    Preset = ParsePreset(device.Preset),
                    PushIntervalMs = device.PushIntervalMs ?? 0,
                    NgEvery = ParseIntOverride(device.Values, "simNgEvery", 0),
                    InitialValues = device.Values ?? new Dictionary<string, System.Text.Json.JsonElement>(),
                };
                var simulator = await CustomTcpDeviceSimulator.StartAsync(options, _logger, cancellationToken).ConfigureAwait(false);
                _devices.Add(new SimulatedDevice(device.Id, device.Type, simulator));
                break;
            }

            default:
                throw new ArgumentOutOfRangeException(nameof(device), device.Type, "未知虚拟设备类型");
        }
    }

    /// <summary>执行一行控制台命令（quit 返回 false 表示退出）。</summary>
    public bool ExecuteCommand(string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return true;
        }

        var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        switch (parts[0].ToLowerInvariant())
        {
            case "help":
                PrintHelp();
                return true;
            case "status":
                PrintStatus();
                return true;
            case "set":
                ExecuteSet(parts);
                return true;
            case "inject":
                ExecuteInject(parts);
                return true;
            case "resume":
                ExecuteResume(parts);
                return true;
            case "restart":
                ExecuteRestart(parts);
                return true;
            case "quit":
            case "exit":
                return false;
            default:
                Console.WriteLine($"未知命令：{parts[0]}（输入 help 查看用法）");
                return true;
        }
    }

    /// <summary>等待控制台输入并分发命令，直到 quit/EOF/Ctrl+C。</summary>
    public async Task RunConsoleAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            string? line;
            try
            {
                line = await Console.In.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            if (line is null)
            {
                // stdin 关闭（EOF，如后台启动方收拢管道）：视为停机请求，优雅退出。
                SimulationLog.HostConsoleInputClosed(_logger);
                break;
            }

            if (!ExecuteCommand(line))
            {
                break;
            }
        }
    }

    private static void PrintHelp() => Console.WriteLine(
        """
        可用命令：
          status                                  列出全部虚拟设备与端口
          set <device> <path>=<value>             设置点位/变量/寄存器值
                                                  Modbus: set CONVEYOR-01 holding[100]=1234 | coil[0]=true
                                                  CustomTcp: set CAM-01 Data.LastCode=DPS000001
                                                  OpcUa: set ROBOT-01 Status.Ready=false
          inject fault <device> <kind>            故障注入（兼容 <devicePrefix>-<kind>，如 scale-timeout）
                                                  Modbus: exception[=02]|latency-<ms>|silent|disconnect
                                                  CustomTcp: noreply[=N]|delay-<ms>|duplicate|garbage|split-<ms>|sticky|disconnect
                                                  OpcUa: uncertain|bad|disconnect
          resume [device]                         清除故障注入（缺省=全部设备）
          restart <device>                        重启设备模拟器（当前仅 OpcUa：模拟断电重启）
          quit                                    退出模拟器
        """);

    private void PrintStatus()
    {
        foreach (var device in _devices)
        {
            var endpoint = device.Simulator switch
            {
                ModbusSlaveSimulator modbus => $"modbustcp tcp://{modbus.Host}:{modbus.Port} unitId={modbus.UnitId}",
                CustomTcpDeviceSimulator tcp => $"customtcp tcp://127.0.0.1:{tcp.Port}",
                OpcUaDeviceSimulator opcua => $"opcua {opcua.EndpointUrl} ns={opcua.NamespaceIndex}",
                _ => device.Type.ToString(),
            };
            Console.WriteLine($"  {device.Id,-12} {endpoint}");
        }
    }

    public SimulationStatusResponseDto GetStatusDto()
    {
        var list = new List<SimulatedDeviceStatusDto>(_devices.Count);
        foreach (var device in _devices)
        {
            var (endpoint, port) = device.Simulator switch
            {
                ModbusSlaveSimulator modbus => ($"modbustcp://{modbus.Host}:{modbus.Port} (unitId={modbus.UnitId})", modbus.Port),
                CustomTcpDeviceSimulator tcp => ($"tcp://127.0.0.1:{tcp.Port}", tcp.Port),
                OpcUaDeviceSimulator opcua => (opcua.EndpointUrl, opcua.Port),
                _ => (device.Type.ToString(), 0),
            };

            var faults = _activeFaults.TryGetValue(device.Id, out var set)
                ? set.ToArray()
                : [];

            // 一次性 TCP 故障（垃圾帧/重复/分包/粘包/不应答）不进入持久标签，
            // 但已注入未消费时应在查询时刻合并呈现为"待触发"状态。
            if (device.Simulator is CustomTcpDeviceSimulator tcpSim)
            {
                var armed = tcpSim.GetArmedOneShotFaults();
                if (armed.Count > 0)
                {
                    var merged = faults.ToList();
                    foreach (var kind in armed)
                    {
                        if (!merged.Contains(kind, StringComparer.Ordinal))
                        {
                            merged.Add(kind);
                        }
                    }

                    faults = merged.ToArray();
                }
            }

            var isRunning = device.Simulator switch
            {
                OpcUaDeviceSimulator opcua => opcua.IsRunning,
                CustomTcpDeviceSimulator tcp => tcp.IsRunning,
                ModbusSlaveSimulator modbus => modbus.IsRunning,
                _ => true,
            };

            list.Add(new SimulatedDeviceStatusDto(device.Id, device.Type.ToString(), endpoint, port, isRunning, faults));
        }

        return new SimulationStatusResponseDto(IsReady: true, _devices.Count, list);
    }

    // ---- set 命令 -----------------------------------------------------------

    private void ExecuteSet(string[] parts)
    {
        if (parts.Length != 3 || !parts[2].Contains('=', StringComparison.Ordinal))
        {
            Console.WriteLine("用法：set <device> <path>=<value>（示例：set ROBOT-01 Status.Ready=false）");
            return;
        }

        var separator = parts[2].IndexOf('=', StringComparison.Ordinal);
        var path = parts[2][..separator];
        var rawValue = parts[2][(separator + 1)..];
        if (TrySetValue(parts[1], path, rawValue, out var message))
        {
            Console.WriteLine(message);
        }
        else
        {
            Console.WriteLine($"设置失败：{message}");
        }
    }

    public bool TrySetValue(string deviceId, string path, string rawValue, out string message, string? explicitDataType = null)
    {
        var device = ResolveDevice(deviceId);
        if (device is null)
        {
            message = $"未找到设备：{deviceId}";
            return false;
        }

        try
        {
            switch (device.Simulator)
            {
                case ModbusSlaveSimulator modbus:
                    if (!modbus.IsRunning)
                    {
                        message = $"设备 {device.Id} 当前处于停机状态，无法设值。";
                        return false;
                    }
                    SetModbusValue(modbus, path, rawValue);
                    break;
                case CustomTcpDeviceSimulator tcp:
                {
                    if (!tcp.TrySetPointValue(path, ParsePointValue(path, rawValue, explicitDataType), out var setMsg))
                    {
                        message = setMsg;
                        return false;
                    }
                    break;
                }
                case OpcUaDeviceSimulator opcua:
                {
                    var (ok, setMsg) = opcua.TrySetVariableAsync(path, rawValue, explicitDataType).GetAwaiter().GetResult();
                    if (!ok)
                    {
                        message = setMsg;
                        return false;
                    }

                    break;
                }
            }

            message = $"已设置 {device.Id} {path}={rawValue}";
            return true;
        }
        catch (Exception exception) when (
            exception is FormatException or ArgumentOutOfRangeException or OverflowException or InvalidCastException or InvalidOperationException)
        {
            message = exception.Message;
            return false;
        }
    }

    private static object ParsePointValue(string path, string rawValue, string? explicitDataType)
    {
        if (string.Equals(explicitDataType, "String", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("Code", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("Barcode", StringComparison.OrdinalIgnoreCase) ||
            path.Contains("Text", StringComparison.OrdinalIgnoreCase))
        {
            return rawValue;
        }

        return ParseScalarText(rawValue);
    }

    private static void SetModbusValue(ModbusSlaveSimulator simulator, string path, string rawValue)
    {
        var openBracket = path.IndexOf('[', StringComparison.Ordinal);
        if (openBracket < 0 || !path.EndsWith(']'))
        {
            throw new FormatException($"Modbus 点位格式应为 area[address]（如 holding[100]）：{path}");
        }

        var areaName = path[..openBracket].ToLowerInvariant();
        var address = ushort.Parse(path[(openBracket + 1)..^1], CultureInfo.InvariantCulture);
        switch (areaName)
        {
            case "coil" or "coils":
                simulator.SetCoil(ModbusArea.Coil, address, bool.Parse(rawValue));
                break;
            case "discrete" or "discreteinput" or "discreteinputs":
                simulator.SetCoil(ModbusArea.DiscreteInput, address, bool.Parse(rawValue));
                break;
            case "holding" or "holdingregister" or "holdingregisters":
                simulator.SetRegister(ModbusArea.HoldingRegister, address, ushort.Parse(rawValue, CultureInfo.InvariantCulture));
                break;
            case "input" or "inputregister" or "inputregisters":
                simulator.SetRegister(ModbusArea.InputRegister, address, ushort.Parse(rawValue, CultureInfo.InvariantCulture));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(path), areaName, "未知 Modbus 区域");
        }
    }

    /// <summary>标量文本解析：bool → long → double → string。</summary>
    private static object ParseScalarText(string raw) =>
        bool.TryParse(raw, out var flag) ? flag
        : long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer) ? integer
        : double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ? number
        : raw;

    // ---- inject/resume/restart 命令 ----------------------------------------

    private void ExecuteInject(string[] parts)
    {
        // 形式一：inject fault <device> <kind>[=param]；形式二：inject fault <devicePrefix>-<kind>。
        if (parts.Length is < 3 or > 4 || !parts[1].Equals("fault", StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("用法：inject fault <device> <kind>（示例：inject fault SCALE-01 noreply=3）");
            return;
        }

        string deviceSpec;
        string kindSpec;
        if (parts.Length == 4)
        {
            deviceSpec = parts[2];
            kindSpec = parts[3];
        }
        else
        {
            var merged = parts[2];
            var knownKind = KnownFaultKinds.FirstOrDefault(known => merged.EndsWith(known, StringComparison.OrdinalIgnoreCase));
            if (knownKind is null || knownKind.Length >= merged.Length)
            {
                Console.WriteLine($"无法解析故障说明：{merged}（应为 <devicePrefix>-<kind>，如 scale-timeout）");
                return;
            }

            deviceSpec = merged[..^knownKind.Length].TrimEnd('-', '_', '.');
            kindSpec = knownKind;
        }

        var separator = kindSpec.IndexOf('=');
        var kind = (separator < 0 ? kindSpec : kindSpec[..separator]).ToLowerInvariant();
        var parameter = separator < 0 ? null : kindSpec[(separator + 1)..];
        var (success, message) = InjectFaultAsync(deviceSpec, kind, parameter).GetAwaiter().GetResult();
        if (success)
        {
            Console.WriteLine(message);
        }
        else
        {
            Console.WriteLine($"注入失败：{message}");
        }
    }

    private static string NormalizeFaultKind(object simulator, string kind)
    {
        var lower = kind.ToLowerInvariant();
        return simulator switch
        {
            CustomTcpDeviceSimulator => lower switch
            {
                "bad" => "garbage",
                "timeout" => "noreply",
                "latency" => "delay",
                _ => lower,
            },
            ModbusSlaveSimulator => lower switch
            {
                "bad" => "exception",
                "timeout" => "silent",
                "latency" => "delay",
                _ => lower,
            },
            OpcUaDeviceSimulator => lower switch
            {
                "latency" => "delay",
                _ => lower,
            },
            _ => lower,
        };
    }

    public async Task<(bool Success, string Message)> InjectFaultAsync(string deviceSpec, string kind, string? parameter)
    {
        var devices = ResolveDevices(deviceSpec);
        if (devices.Count == 0)
        {
            return (false, $"未找到设备：{deviceSpec}");
        }

        var successCount = 0;
        var failureReasons = new List<string>();
        foreach (var device in devices)
        {
            var normalizedKind = NormalizeFaultKind(device.Simulator, kind);
            try
            {
                await InjectFaultAsync(device, normalizedKind, parameter).ConfigureAwait(false);
                var faultDesc = parameter is not null ? $"{normalizedKind}={parameter}" : normalizedKind;
                // 一次性 TCP 故障（垃圾帧/重复/分包/粘包/不应答）与瞬时断线注入后至多影响下一个请求，
                // 不代表持续工况，不得写入持久故障标签（查询时刻由模拟器合并"待触发"状态）。
                if (normalizedKind is not ("disconnect" or "garbage" or "duplicate" or "split" or "sticky" or "noreply"))
                {
                    _activeFaults.AddOrUpdate(
                        device.Id,
                        _ => [faultDesc],
                        (_, current) =>
                        {
                            lock (current)
                            {
                                var category = GetFaultCategory(normalizedKind);
                                current.RemoveWhere(item =>
                                {
                                    var itemKind = item.Split('=')[0].ToLowerInvariant();
                                    return GetFaultCategory(itemKind) == category;
                                });
                                current.Add(faultDesc);
                            }
                            return current;
                        });
                }
                successCount++;
            }
            catch (Exception exception) when (exception is FormatException or NotSupportedException or InvalidOperationException or ArgumentException or OverflowException)
            {
                SimulationLog.FaultInjectionFailed(_logger, device.Id, normalizedKind, exception.Message);
                failureReasons.Add($"{device.Id}: {exception.Message}");
            }
        }

        if (successCount == 0)
        {
            var reason = failureReasons.Count > 0 ? string.Join("; ", failureReasons) : $"设备不支持故障 {kind}";
            return (false, reason);
        }

        var message = failureReasons.Count > 0
            ? $"已向 {successCount} 台设备注入故障 {kind}，部分失败：{string.Join("; ", failureReasons)}"
            : $"已成功向 {successCount} 台设备注入故障 {kind}";
        return (true, message);
    }

    private static string GetFaultCategory(string kind) =>
        kind switch
        {
            "delay" or "latency" => "delay",
            "bad" or "uncertain" or "exception" => "quality",
            "stop" => "stop",
            "timeout" or "silent" or "noreply" => "timeout",
            _ => kind,
        };

    private static async Task InjectFaultAsync(SimulatedDevice device, string kind, string? parameter)
    {
        switch (device.Simulator)
        {
            case ModbusSlaveSimulator modbus:
                switch (kind)
                {
                    case "exception":
                    case "bad":
                        if (!modbus.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入异常");
                        byte exceptionCode;
                        if (parameter is null)
                        {
                            exceptionCode = Mbap.SimulationModbusExceptionCode.IllegalDataAddress;
                        }
                        else
                        {
                            if (!byte.TryParse(parameter, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out exceptionCode) || exceptionCode == 0)
                            {
                                throw new ArgumentOutOfRangeException(nameof(parameter), $"Modbus 异常码参数 '{parameter}' 超出字节范围（有效范围为 01~FF 的十六进制）。");
                            }
                        }
                        modbus.InjectGlobalException(exceptionCode);
                        return;
                    case "latency":
                    case "delay":
                        if (!modbus.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入延迟");
                        modbus.SetConstantResponseDelay(TimeSpan.FromMilliseconds(ParseParameterMs(parameter, defaultValue: 500)));
                        return;
                    case "silent":
                    case "timeout":
                        if (!modbus.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入静默丢弃");
                        modbus.SetSilentDrop(true);
                        return;
                    case "disconnect":
                        modbus.DisconnectAllClients();
                        return;
                    case "stop":
                        modbus.Stop();
                        return;
                    default:
                        throw new NotSupportedException($"Modbus 模拟器不支持故障 kind={kind}");
                }

            case CustomTcpDeviceSimulator tcp:
                switch (kind)
                {
                    case "noreply":
                    case "timeout":
                        if (!tcp.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入故障");
                        tcp.InjectNoReply(parameter is null ? 1 : ParsePositiveInt(parameter));
                        return;
                    case "delay":
                    case "latency":
                        if (!tcp.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入延迟");
                        tcp.InjectReplyDelay(TimeSpan.FromMilliseconds(ParseParameterMs(parameter, defaultValue: 500)));
                        return;
                    case "bad":
                    case "garbage":
                        if (!tcp.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入垃圾帧");
                        tcp.InjectGarbageFrame();
                        return;
                    case "duplicate":
                        if (!tcp.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入重复帧");
                        tcp.InjectDuplicateReply();
                        return;
                    case "split":
                        if (!tcp.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入分包延迟");
                        tcp.InjectSplitFrame(TimeSpan.FromMilliseconds(ParseParameterMs(parameter, defaultValue: 100)));
                        return;
                    case "sticky":
                        if (!tcp.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入粘包");
                        tcp.InjectStickyPush();
                        return;
                    case "disconnect":
                        tcp.DisconnectAll();
                        return;
                    case "stop":
                        tcp.Stop();
                        return;
                    default:
                        throw new NotSupportedException($"CustomTcp 模拟器不支持故障 kind={kind}");
                }

            case OpcUaDeviceSimulator opcua:
                switch (kind)
                {
                    case "uncertain":
                        if (!opcua.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入质量");
                        opcua.InjectQualityForAll(OpcUaQualityMode.Uncertain);
                        return;
                    case "bad":
                        if (!opcua.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入质量");
                        opcua.InjectQualityForAll(OpcUaQualityMode.Bad);
                        return;
                    case "disconnect":
                    case "stop":
                        await opcua.StopAsync().ConfigureAwait(false);
                        return;
                    case "delay":
                    case "latency":
                        if (!opcua.IsRunning) throw new InvalidOperationException($"设备 {device.Id} 当前处于停机状态，无法注入延迟");
                        opcua.InjectDelay(TimeSpan.FromMilliseconds(ParseParameterMs(parameter, defaultValue: 500)));
                        return;
                    default:
                        throw new NotSupportedException($"OpcUa 模拟器不支持故障 kind={kind}（可用：uncertain/bad/disconnect/stop）");
                }

            default:
                throw new NotSupportedException($"设备 {device.Id} 不支持故障注入");
        }
    }

    private static int ParseParameterMs(string? parameter, int defaultValue)
    {
        if (parameter is null)
        {
            return defaultValue;
        }

        if (!int.TryParse(parameter, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parameter), $"参数 '{parameter}' 必须为非负且在有效范围内的整数（毫秒）。");
        }

        return value;
    }

    private static int ParsePositiveInt(string? parameter)
    {
        if (parameter is null)
        {
            return 1;
        }

        if (!int.TryParse(parameter, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parameter), $"参数 '{parameter}' 必须为大于 0 的有效正整数。");
        }

        return value;
    }

    private void ExecuteResume(string[] parts)
    {
        if (parts.Length > 2)
        {
            Console.WriteLine("用法：resume [device]");
            return;
        }

        var deviceSpec = parts.Length == 2 ? parts[1] : null;
        var (success, message) = ResumeFaultAsync(deviceSpec).GetAwaiter().GetResult();
        if (success)
        {
            Console.WriteLine(message);
        }
        else
        {
            Console.WriteLine($"恢复失败：{message}");
        }
    }

    public async Task<(bool Success, string Message)> ResumeFaultAsync(string? deviceSpec)
    {
        var devices = string.IsNullOrWhiteSpace(deviceSpec) ? _devices : ResolveDevices(deviceSpec);
        if (devices.Count == 0)
        {
            return (false, $"未找到设备：{deviceSpec}");
        }

        var failedDevices = new List<(string DeviceId, string Error)>();
        var succeededCount = 0;

        foreach (var device in devices)
        {
            try
            {
                switch (device.Simulator)
                {
                    case ModbusSlaveSimulator modbus:
                        modbus.Resume();
                        break;

                    case CustomTcpDeviceSimulator tcp:
                        tcp.Resume();
                        break;

                    case OpcUaDeviceSimulator opcua:
                        await opcua.ResumeAsync().ConfigureAwait(false);
                        break;
                }

                _activeFaults.TryRemove(device.Id, out _);
                succeededCount++;
            }
            catch (Exception exception) when (exception is InvalidOperationException or FormatException or NotSupportedException)
            {
                // 单设备恢复失败不阻断其余设备恢复，但如实收集以准确反馈真实结果
                SimulationLog.FaultInjectionFailed(_logger, device.Id, "resume", exception.Message);
                failedDevices.Add((device.Id, exception.Message));
            }
        }

        if (failedDevices.Count > 0)
        {
            var detail = string.Join("; ", failedDevices.Select(f => $"{f.DeviceId}: {f.Error}"));
            var msg = succeededCount == 0
                ? $"恢复失败：{detail}"
                : $"部分设备恢复失败（成功 {succeededCount}，失败 {failedDevices.Count}）：{detail}";
            return (false, msg);
        }

        return (true, $"已恢复 {succeededCount} 台设备正常状态");
    }

    private void ExecuteRestart(string[] parts)
    {
        if (parts.Length != 2)
        {
            Console.WriteLine("用法：restart <device>");
            return;
        }

        var (success, message) = RestartDeviceAsync(parts[1]).GetAwaiter().GetResult();
        if (success)
        {
            Console.WriteLine(message);
        }
        else
        {
            Console.WriteLine($"重启失败：{message}");
        }
    }

    public async Task<(bool Success, string Message)> RestartDeviceAsync(string deviceId)
    {
        var device = ResolveDevice(deviceId);
        if (device is null)
        {
            return (false, $"未找到设备：{deviceId}");
        }

        if (device.Simulator is not OpcUaDeviceSimulator opcua)
        {
            return (false, $"restart 当前仅支持 OpcUa 设备：{device.Id}");
        }

        try
        {
            await opcua.RestartAsync().ConfigureAwait(false);
            _activeFaults.TryRemove(device.Id, out _);
            return (true, $"已重启 {opcua.DeviceId} endpoint={opcua.EndpointUrl}");
        }
        catch (Exception exception)
        {
            SimulationLog.OpcUaRestartFailed(_logger, exception, opcua.DeviceId);
            return (false, $"重启失败：{exception.Message}");
        }
    }

    // ---- 设备寻址 -----------------------------------------------------------

    /// <summary>精确 Id 匹配（忽略大小写）；找不到则前缀匹配（scale → SCALE-01）。</summary>
    private SimulatedDevice? ResolveDevice(string spec)
    {
        var exact = _devices.FirstOrDefault(device => device.Id.Equals(spec, StringComparison.OrdinalIgnoreCase));
        if (exact is not null)
        {
            return exact;
        }

        var matches = ResolveDevices(spec);
        return matches.Count == 1 ? matches[0] : null;
    }

    private List<SimulatedDevice> ResolveDevices(string spec)
    {
        var exact = _devices.Where(device => device.Id.Equals(spec, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact.Count > 0)
        {
            return exact;
        }

        return _devices.Where(device => device.Id.StartsWith(spec, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private static CustomTcpPreset ParsePreset(string? preset) => (preset ?? "Echo").ToLowerInvariant() switch
    {
        "codereader" => CustomTcpPreset.CodeReader,
        "scale" => CustomTcpPreset.Scale,
        "echo" => CustomTcpPreset.Echo,
        _ => throw new ArgumentOutOfRangeException(nameof(preset), preset, "未知 CustomTcp 预置剧本（可选：CodeReader/Scale/Echo）"),
    };

    private static Dictionary<ushort, bool> ParseAddressMap(IReadOnlyDictionary<string, bool>? map)
    {
        var result = new Dictionary<ushort, bool>();
        if (map is null)
        {
            return result;
        }

        foreach (var (address, value) in map)
        {
            result[ushort.Parse(address, CultureInfo.InvariantCulture)] = value;
        }

        return result;
    }

    private static Dictionary<ushort, ushort> ParseAddressMap(IReadOnlyDictionary<string, ushort>? map)
    {
        var result = new Dictionary<ushort, ushort>();
        if (map is null)
        {
            return result;
        }

        foreach (var (address, value) in map)
        {
            result[ushort.Parse(address, CultureInfo.InvariantCulture)] = value;
        }

        return result;
    }

    private static int ParseIntOverride(IReadOnlyDictionary<string, System.Text.Json.JsonElement>? values, string key, int fallback)
    {
        if (values is null || !values.TryGetValue(key, out var element))
        {
            return fallback;
        }

        return int.TryParse(element.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;
    }

    private static Dictionary<string, object?>? ConvertValueOverrides(
        IReadOnlyDictionary<string, System.Text.Json.JsonElement>? values)
    {
        if (values is null || values.Count == 0)
        {
            return null;
        }

        var result = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var (identifier, element) in values)
        {
            result[identifier] = element.ValueKind switch
            {
                System.Text.Json.JsonValueKind.True => true,
                System.Text.Json.JsonValueKind.False => false,
                System.Text.Json.JsonValueKind.Number => element.TryGetInt64(out var integer)
                    ? integer
                    : element.GetDouble(),
                System.Text.Json.JsonValueKind.String => element.GetString(),
                _ => null,
            };
        }

        return result;
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        foreach (var device in _devices)
        {
            switch (device.Simulator)
            {
                case ModbusSlaveSimulator modbus:
                    await modbus.DisposeAsync().ConfigureAwait(false);
                    break;
                case CustomTcpDeviceSimulator tcp:
                    await tcp.DisposeAsync().ConfigureAwait(false);
                    break;
                case OpcUaDeviceSimulator opcua:
                    await opcua.DisposeAsync().ConfigureAwait(false);
                    break;
            }
        }

        _devices.Clear();
        SimulationLog.HostStopped(_logger, _configuration.Devices.Count);
    }
}
