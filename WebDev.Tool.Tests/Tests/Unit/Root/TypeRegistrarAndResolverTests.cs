using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;

namespace WebDev.Tool.Tests.Tests.Unit.Root;

[Trait("Category", "Unit")]
public class TypeRegistrarAndResolverTests
{
    private interface IDummyService { string Value { get; } }
    private sealed class DummyService : IDummyService { public string Value => "ok"; }

    [Fact]
    public void TypeResolver_Should_Resolve_From_Provider_Register_Instance_And_Lazy()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IDummyService, DummyService>();
        var provider = services.BuildServiceProvider();

        var registrar = new TypeRegistrar(provider);
        registrar.Register(typeof(DummyService), typeof(DummyService));
        registrar.RegisterInstance(typeof(string), "hello");
        registrar.RegisterLazy(typeof(int), () => 42);

        var resolver = registrar.Build();

        resolver.Resolve(null).Should().BeNull();
        resolver.Resolve(typeof(IDummyService)).Should().BeOfType<DummyService>();
        resolver.Resolve(typeof(DummyService)).Should().BeOfType<DummyService>();
        resolver.Resolve(typeof(string)).Should().Be("hello");
        resolver.Resolve(typeof(int)).Should().Be(42);
    }
}
