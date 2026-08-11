using System.Reflection;
using System.Xml.Linq;

namespace Domec.DPS.Architecture.Tests;

public sealed class ArchitectureDependencyTests
{
    private const string DomainAssembly = "Domec.DPS.Domain";
    private const string ApplicationAssembly = "Domec.DPS.Application";
    private const string ServerAssembly = "Domec.DPS.Server";
    private const string SimulationAssembly = "Domec.DPS.Simulation";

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
    public void ServerProjectDoesNotReferenceSimulation()
    {
        var references = ReadProjectReferences(ServerAssembly);

        Assert.DoesNotContain(SimulationAssembly, references);
    }

    [Fact]
    public void ServerAssemblyDoesNotReferenceSimulation()
    {
        var references = ReadAssemblyReferences(ServerAssembly);

        Assert.DoesNotContain(SimulationAssembly, references);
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
