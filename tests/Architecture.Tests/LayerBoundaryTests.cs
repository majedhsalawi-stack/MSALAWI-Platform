using System.Reflection;
using System.Xml.Linq;
using MSALAWI.Application;
using MSALAWI.Domain.IdentityPerson;
using MSALAWI.Infrastructure.Persistence;
using MSALAWI.Shared.Tenancy;
using Xunit;

namespace MSALAWI.Architecture.Tests;

public sealed class LayerBoundaryTests
{
    private sealed record Layer(Assembly Assembly, string Project, string[] DirectDependencies, string[] AllowedAssemblies);

    private static readonly Layer[] Layers =
    [
        new(typeof(TenantId).Assembly, "source/Shared/MSALAWI.Shared.csproj",
            [], []),
        new(typeof(Person).Assembly, "source/Domains/IdentityPerson/MSALAWI.Domain.IdentityPerson.csproj",
            ["MSALAWI.Shared"], ["MSALAWI.Shared"]),
        new(typeof(CreatePersonHandler).Assembly, "source/Applications/MSALAWI.Application.csproj",
            ["MSALAWI.Domain.IdentityPerson"], ["MSALAWI.Domain.IdentityPerson", "MSALAWI.Shared"]),
        new(typeof(MsalawiDbContext).Assembly, "source/Infrastructure/MSALAWI.Infrastructure.csproj",
            ["MSALAWI.Application"], ["MSALAWI.Application", "MSALAWI.Domain.IdentityPerson", "MSALAWI.Shared"]),
        new(typeof(global::Program).Assembly, "source/Presentation/Api/MSALAWI.Presentation.Api.csproj",
            ["MSALAWI.Application", "MSALAWI.Infrastructure"],
            ["MSALAWI.Application", "MSALAWI.Infrastructure", "MSALAWI.Domain.IdentityPerson", "MSALAWI.Shared"])
    ];

    [Fact]
    public void Compiled_layers_depend_only_on_permitted_internal_layers()
    {
        foreach (var layer in Layers)
        {
            var actual = layer.Assembly.GetReferencedAssemblies()
                .Select(reference => reference.Name ?? "")
                .Where(name => name.StartsWith("MSALAWI.", StringComparison.Ordinal));
            foreach (var dependency in actual)
                Assert.Contains(dependency, layer.AllowedAssemblies);
        }
    }

    [Fact]
    public void Declared_project_references_follow_the_dependency_graph()
    {
        // Checks even unused project references, which may be omitted from compiled metadata.
        var root = FindRepositoryRoot();
        foreach (var layer in Layers)
        {
            var document = XDocument.Load(Path.Combine(root, layer.Project));
            var actual = document.Descendants("ProjectReference")
                .Select(element => Path.GetFileNameWithoutExtension(
                    ((string?)element.Attribute("Include") ?? "").Replace('\\', '/')))
                .OrderBy(name => name, StringComparer.Ordinal).ToArray();
            Assert.Equal(layer.DirectDependencies.OrderBy(name => name, StringComparer.Ordinal).ToArray(), actual);
        }
    }

    [Fact]
    public void Shared_domain_and_application_declare_no_database_or_web_packages()
    {
        var root = FindRepositoryRoot();
        foreach (var layer in Layers.Take(3))
        {
            var document = XDocument.Load(Path.Combine(root, layer.Project));
            Assert.Empty(document.Descendants("PackageReference"));
            Assert.Empty(document.Descendants("FrameworkReference"));
            Assert.DoesNotContain(layer.Assembly.GetReferencedAssemblies(), reference =>
                (reference.Name ?? "").StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
                (reference.Name ?? "").StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                (reference.Name ?? "").StartsWith("Npgsql", StringComparison.Ordinal));
        }
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MSALAWI.Platform.slnx")))
                return directory.FullName;
        }
        throw new InvalidOperationException("Architecture tests must run from a checkout of MSALAWI.Platform.");
    }
}
