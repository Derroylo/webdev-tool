namespace WebDev.Tool;

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Spectre.Console.Cli;

public sealed class TypeResolver(IServiceProvider provider, IReadOnlyList<TypeResolver.Registration> registrations) : ITypeResolver
{
    // One Spectre registration. Singletons are created on first use and then reused.
    public sealed class Registration(Type service, Type implementation, object instance, Func<object> factory)
    {
        public Type Service { get; } = service;
        public Type Implementation { get; } = implementation;
        public Func<object> Factory { get; } = factory;
        public object Instance { get; private set; } = instance;

        public object Create(IServiceProvider provider)
        {
            if (Instance == null)
            {
                Instance = Factory != null
                    ? Factory()
                    : ActivatorUtilities.CreateInstance(provider, Implementation);
            }

            return Instance;
        }
    }

    public object Resolve(Type type)
    {
        if (type == null)
        {
            return null;
        }

        // Spectre asks for all interceptors / help providers as IEnumerable<T>
        if (TryGetEnumerableElement(type, out var element))
        {
            var items = registrations.Where(r => r.Service == element).Select(r => r.Create(provider)).ToList();
            var array = Array.CreateInstance(element, items.Count);
            for (var i = 0; i < items.Count; i++)
            {
                array.SetValue(items[i], i);
            }

            return array;
        }

        var registration = registrations.LastOrDefault(r => r.Service == type);
        if (registration != null)
        {
            return registration.Create(provider);
        }

        var registered = provider.GetService(type);
        if (registered != null)
        {
            return registered;
        }

        // Commands are not registered, so create concrete types with their injected dependencies
        return type.IsClass && !type.IsAbstract ? ActivatorUtilities.CreateInstance(provider, type) : null;
    }

    private static bool TryGetEnumerableElement(Type type, out Type element)
    {
        element = null;
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IEnumerable<>))
        {
            element = type.GetGenericArguments()[0];
        }

        return element != null;
    }
}
