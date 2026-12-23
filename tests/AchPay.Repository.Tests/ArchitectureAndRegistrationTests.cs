using System.Reflection;
using AchPay.Abstractions.Cryptography;
using AchPay.Logic.DependencyInjection;
using AchPay.Repository.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;

namespace AchPay.Repository.Tests;

public sealed class ArchitectureAndRegistrationTests
{
    [Fact]
    public void AddAchPayRepository_RegistersWithoutThrowing()
    {
        ServiceCollection services = new();
        IServiceCollection returned = services.AddAchPayRepository();

        Assert.Same(services, returned);
    }

    [Fact]
    public void AbstractionsAssembly_HasNoAspNetCoreOrEfCoreDependencies()
    {
        Assembly abstractions = typeof(IAeadEncryptionService).Assembly;
        string[] referencedNames = abstractions.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty).ToArray();

        Assert.DoesNotContain(referencedNames, static n => n.StartsWith("Microsoft.AspNetCore", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => n.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => n.StartsWith("AchPay.", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void LogicAssembly_DoesNotReferenceRepositoryOrApi()
    {
        Assembly logic = typeof(LogicServiceCollectionExtensions).Assembly;
        string[] referencedNames = logic.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty).ToArray();

        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "AchPay.Repository", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "AchPay.Api", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RepositoryAssembly_DoesNotReferenceLogicOrApi()
    {
        Assembly repository = typeof(RepositoryServiceCollectionExtensions).Assembly;
        string[] referencedNames = repository.GetReferencedAssemblies().Select(static a => a.Name ?? string.Empty).ToArray();

        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "AchPay.Logic", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(referencedNames, static n => string.Equals(n, "AchPay.Api", StringComparison.OrdinalIgnoreCase));
    }
}
