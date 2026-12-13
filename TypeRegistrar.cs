namespace WebDev.Tool;

using System;
using System.Collections.Generic;
using Spectre.Console.Cli;

// Collects the registrations Spectre makes (commands, settings, interceptor, help provider).
// Spectre makes them after Program.cs has already built the service provider, so they are kept here
// and resolved by TypeResolver. Everything else still comes from the one shared provider.
public sealed class TypeRegistrar(IServiceProvider provider) : ITypeRegistrar
{
    private readonly List<TypeResolver.Registration> registrations = [];

    public ITypeResolver Build() => new TypeResolver(provider, registrations);

    public void Register(Type service, Type implementation) =>
        registrations.Add(new TypeResolver.Registration(service, implementation, null, null));

    public void RegisterInstance(Type service, object implementation) =>
        registrations.Add(new TypeResolver.Registration(service, null, implementation, null));

    public void RegisterLazy(Type service, Func<object> factory) =>
        registrations.Add(new TypeResolver.Registration(service, null, null, factory));
}
