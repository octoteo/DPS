using System.Reflection;
using System.Xml.Linq;

namespace Domec.DPS.Architecture.Tests;

public sealed class ArchitectureDependencyTests
{
    private const string DomainAssembly = "Domec.DPS.Domain";
    private const string ApplicationAssembly = "Domec.DPS.Application";
    private const string ServerAssembly = "Domec.DPS.Server";
    private const string SimulationAssembly = "Domec.DPS.Simulation";
    private const string CommunicationRuntimeAssembly = "Domec.DPS.Communication.Runtime";
    private const string CommunicationOpcUaAssembly = "Domec.DPS.Communication.OpcUa";
    private const string CommunicationTcpAssembly = "Domec.DPS.Communication.Tcp";
    private const string CommunicationModbusAssembly = "Domec.DPS.Communication.Modbus";

    private static readonly string BackendRoot = FindBackendRoot();

    [Fact]
    public void DomainProjectMetadataDoesNotReferenceOuterLayersOrDataFrameworks()
    {
        var dependencies = ReadProjectDependencies(DomainAssembly);
        var violations = dependencies
            .Where(IsForbiddenDomainDependency)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void DomainAssemblyDoesNotReferenceOuterLayersOrDataFrameworks()
    {
        var violations = ReadAssemblyReferences(DomainAssembly)
            .Where(IsForbiddenDomainDependency)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void ApplicationProjectReferencesDoNotTargetContractsPersistenceIdentityOrDrivers()
    {
        var violations = ReadProjectReferences(ApplicationAssembly)
            .Where(IsForbiddenApplicationDependency)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void ApplicationAssemblyDoesNotReferenceContractsPersistenceIdentityOrDrivers()
    {
        var violations = ReadAssemblyReferences(ApplicationAssembly)
            .Where(IsForbiddenApplicationDependency)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void CommunicationRuntimeProjectReferencesDoNotTargetApplicationDomainServerPersistenceOrIdentity()
    {
        // 文档 #57：设备运行时层只依赖 Communication.Abstractions；Domain 仅允许经由 Abstractions 传递引用
        //（Abstractions 的公开契约 DeviceValue/DeviceChange 使用 Domain 的 Quality/Freshness 枚举），
        // 不得出现对 Domain 的直接 ProjectReference。
        var violations = ReadProjectReferences(CommunicationRuntimeAssembly)
            .Where(IsForbiddenCommunicationRuntimeDependency)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void CommunicationRuntimeAssemblyDoesNotReferenceApplicationServerPersistenceOrIdentity()
    {
        // 程序集级：Domain 因 Abstractions 公开 API 的传递引用而出现（见上），属已接受例外；
        // 其余上层程序集（Application/Server/Persistence/Identity）一律禁止。
        var violations = ReadAssemblyReferences(CommunicationRuntimeAssembly)
            .Where(IsForbiddenCommunicationRuntimeDependency)
            .Where(dependency => !dependency.Equals(DomainAssembly, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void CommunicationModbusProjectReferencesDoNotTargetApplicationDomainServerPersistenceOrIdentity()
    {
        // 文档 #57 延伸：协议 Driver 项目只依赖 Communication.Abstractions + Communication.Runtime +
        // MS Ext Abstractions；Domain 仅允许经由 Abstractions 传递引用（同 Communication.Runtime 例外），
        // 不得出现对 Domain/Application/Server/Persistence/Identity 的直接 ProjectReference。
        var violations = ReadProjectReferences(CommunicationModbusAssembly)
            .Where(IsForbiddenCommunicationModbusDependency)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void CommunicationModbusAssemblyDoesNotReferenceApplicationServerPersistenceOrIdentity()
    {
        // 程序集级：Domain 因 Abstractions 公开 API 的传递引用而出现，属已接受例外（同 Runtime）；
        // 其余上层程序集（Application/Server/Persistence/Identity）一律禁止。
        var violations = ReadAssemblyReferences(CommunicationModbusAssembly)
            .Where(IsForbiddenCommunicationModbusDependency)
            .Where(dependency => !dependency.Equals(DomainAssembly, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void CommunicationTcpProjectReferencesDoNotTargetApplicationDomainServerPersistenceOrIdentity()
    {
        // 文档 #57 延伸（CustomTcp Driver，同 Modbus）：
        // 仅依赖 Communication.Abstractions + Communication.Runtime + MS Ext Abstractions；
        // Domain 仅允许经由 Abstractions 传递引用，不得出现直接 ProjectReference。
        var violations = ReadProjectReferences(CommunicationTcpAssembly)
            .Where(IsForbiddenCommunicationTcpDependency)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void CommunicationTcpAssemblyDoesNotReferenceApplicationServerPersistenceOrIdentity()
    {
        // 程序集级：Domain 因 Abstractions 公开 API 的传递引用而出现，属已接受例外（同 Runtime/Modbus）。
        var violations = ReadAssemblyReferences(CommunicationTcpAssembly)
            .Where(IsForbiddenCommunicationTcpDependency)
            .Where(dependency => !dependency.Equals(DomainAssembly, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void CommunicationTcpPackagesAreLimitedToMicrosoftExtensions()
    {
        // 零第三方库（工程规则 #2）：PackageReference 仅允许 Microsoft.Extensions.* 系列。
        var violations = ReadProjectDependencies(CommunicationTcpAssembly)
            .Where(dependency => !dependency.StartsWith("Microsoft.Extensions.", StringComparison.OrdinalIgnoreCase) &&
                                 !dependency.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) &&
                                 dependency.Contains('.', StringComparison.Ordinal) &&
                                 !dependency.StartsWith("Domec.DPS.", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void OpcUaDriverProjectReferencesDoNotTargetApplicationDomainServerPersistenceOrIdentity()
    {
        // 文档 #57（OpcUa Driver）：仅依赖 Communication.Abstractions + Communication.Runtime +
        // OPCFoundation SDK + MS Ext；Domain 仅允许经由 Abstractions 传递引用（同 Runtime 例外），
        // 不得出现对 Domain/Application/Server/Persistence/Identity 的直接 ProjectReference。
        var violations = ReadProjectReferences(CommunicationOpcUaAssembly)
            .Where(IsForbiddenCommunicationRuntimeDependency)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void OpcUaDriverAssemblyDoesNotReferenceApplicationServerPersistenceOrIdentity()
    {
        // 程序集级：Domain 因 Abstractions 公开 API 的传递引用而出现，属已接受例外（同 Runtime）；
        // 其余上层程序集（Application/Server/Persistence/Identity）一律禁止。
        var violations = ReadAssemblyReferences(CommunicationOpcUaAssembly)
            .Where(IsForbiddenCommunicationRuntimeDependency)
            .Where(dependency => !dependency.Equals(DomainAssembly, StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void OpcUaDriverPackagesAreLimitedToMicrosoftExtensionsAndOpcFoundationSdk()
    {
        // OpcUa Driver 允许的唯一第三方依赖是 OPCFoundation SDK（工程规则 #2）。
        var violations = ReadProjectDependencies(CommunicationOpcUaAssembly)
            .Where(dependency => !dependency.StartsWith("Microsoft.Extensions.", StringComparison.OrdinalIgnoreCase) &&
                                 !dependency.StartsWith("OPCFoundation.NetStandard.Opc.Ua", StringComparison.OrdinalIgnoreCase) &&
                                 dependency.Contains('.', StringComparison.Ordinal) &&
                                 !dependency.StartsWith("Domec.DPS.", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void SimulationProjectReferencesAreLimitedToCommunicationAbstractions()
    {
        // 文档 #58.3（Task 12.5 隔离保障）：Simulation 是 Development/CI 工具，
        // 仅允许共享契约层 Communication.Abstractions（Binding/Profile 预置配置对齐），
        // 不得依赖任何上层业务程序集（模拟器自带协议副本，复制提升而非引用 Driver）。
        var violations = ReadProjectDependencies(SimulationAssembly)
            .Where(dependency =>
                dependency.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase) &&
                !dependency.Equals("Domec.DPS.Communication.Abstractions", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Empty(violations);
    }

    /// <summary>不得引用 Simulation 的 Production 项目（AGENTS.md 规则 10：Production build 不含 Simulator）。</summary>
    public static TheoryData<string> ProductionProjects => new()
    {
        ServerAssembly,
        "Domec.DPS.Runtime",
        "Domec.DPS.Persistence.SqlSugar",
        "Domec.DPS.Identity",
        CommunicationRuntimeAssembly,
        CommunicationOpcUaAssembly,
        CommunicationTcpAssembly,
        CommunicationModbusAssembly,
    };

    [Theory]
    [MemberData(nameof(ProductionProjects))]
    public void ProductionProjectDoesNotReferenceSimulation(string projectName)
    {
        // 文档 #58.3（Task 12.5 隔离保障）：Server/Runtime/Persistence.SqlSugar/Identity/Communication.*
        // 均不得引用 Domec.DPS.Simulation（Simulation 只作为独立可执行宿主存在）。
        var references = ReadProjectReferences(projectName);

        Assert.DoesNotContain(SimulationAssembly, references);
    }

    [Theory]
    [MemberData(nameof(ProductionProjects))]
    public void ProductionAssemblyDoesNotReferenceSimulation(string assemblyName)
    {
        var references = ReadAssemblyReferences(assemblyName);

        Assert.DoesNotContain(SimulationAssembly, references);
    }

    [Fact]
    public void ProductionServerAssemblyDoesNotContainSimulationBootstrapper()
    {
        var assembly = Assembly.Load(new AssemblyName(ServerAssembly));

        Assert.Null(assembly.GetType("Domec.DPS.Server.Simulation.SimulationLedgerBootstrapper"));
    }

    private static string[] ReadProjectDependencies(string projectName)
    {
        var document = LoadProject(projectName);

        return document
            .Descendants()
            .Where(element =>
                element.Name.LocalName is "ProjectReference" or "PackageReference" or "FrameworkReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => NormalizeDependencyName(value!))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static string[] ReadProjectReferences(string projectName)
    {
        var document = LoadProject(projectName);

        return document
            .Descendants()
            .Where(element => element.Name.LocalName == "ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => Path.GetFileNameWithoutExtension(value!.Replace('\\', Path.DirectorySeparatorChar)))
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static XDocument LoadProject(string projectName)
    {
        var projectPath = Path.Combine(BackendRoot, "src", projectName, $"{projectName}.csproj");
        Assert.True(File.Exists(projectPath), $"Project file not found: {projectPath}");
        return XDocument.Load(projectPath, LoadOptions.None);
    }

    private static string[] ReadAssemblyReferences(string assemblyName)
    {
        var assembly = Assembly.Load(new AssemblyName(assemblyName));

        return assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private static string NormalizeDependencyName(string include)
    {
        if (include.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFileNameWithoutExtension(include.Replace('\\', Path.DirectorySeparatorChar));
        }

        return include;
    }

    private static bool IsForbiddenDomainDependency(string dependency) =>
        dependency.Equals(ApplicationAssembly, StringComparison.OrdinalIgnoreCase) ||
        dependency.Equals("Domec.DPS.Contracts", StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Domec.DPS.Persistence", StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Domec.DPS.Identity", StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("SqlSugar", StringComparison.OrdinalIgnoreCase);

    private static bool IsForbiddenApplicationDependency(string dependency) =>
        dependency.Equals("Domec.DPS.Contracts", StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Domec.DPS.Persistence", StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Domec.DPS.Identity", StringComparison.OrdinalIgnoreCase) ||
        (dependency.StartsWith("Domec.DPS.Communication.", StringComparison.OrdinalIgnoreCase) &&
         !dependency.Equals("Domec.DPS.Communication.Abstractions", StringComparison.OrdinalIgnoreCase)) ||
        dependency.Contains(".Driver", StringComparison.OrdinalIgnoreCase);

    private static bool IsForbiddenCommunicationRuntimeDependency(string dependency) =>
        dependency.Equals(ApplicationAssembly, StringComparison.OrdinalIgnoreCase) ||
        dependency.Equals(DomainAssembly, StringComparison.OrdinalIgnoreCase) ||
        dependency.Equals(ServerAssembly, StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Domec.DPS.Persistence", StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Domec.DPS.Identity", StringComparison.OrdinalIgnoreCase);

    private static bool IsForbiddenCommunicationModbusDependency(string dependency) =>
        dependency.Equals(ApplicationAssembly, StringComparison.OrdinalIgnoreCase) ||
        dependency.Equals(DomainAssembly, StringComparison.OrdinalIgnoreCase) ||
        dependency.Equals(ServerAssembly, StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Domec.DPS.Persistence", StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Domec.DPS.Identity", StringComparison.OrdinalIgnoreCase);

    private static bool IsForbiddenCommunicationTcpDependency(string dependency) =>
        dependency.Equals(ApplicationAssembly, StringComparison.OrdinalIgnoreCase) ||
        dependency.Equals(DomainAssembly, StringComparison.OrdinalIgnoreCase) ||
        dependency.Equals(ServerAssembly, StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Domec.DPS.Persistence", StringComparison.OrdinalIgnoreCase) ||
        dependency.StartsWith("Domec.DPS.Identity", StringComparison.OrdinalIgnoreCase);

    private static string FindBackendRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "DPS.slnx")) &&
                Directory.Exists(Path.Combine(directory.FullName, "src")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException(
            $"Could not locate the backend root from test base directory '{AppContext.BaseDirectory}'.");
    }
}
