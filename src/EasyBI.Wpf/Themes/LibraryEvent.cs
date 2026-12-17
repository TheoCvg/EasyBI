using System.Linq.Expressions;
using System.Reflection;

namespace EasyBI.Wpf;

/// <summary>
/// Listens to an event of a control library without referencing it, so that EasyBI.Wpf can follow its theme switches
/// with no package dependency: the library is looked up among the loaded assemblies, and its event receives a handler
/// of its own delegate type whatever its parameters.
/// </summary>
internal static class LibraryEvent
{
    /// <summary>The type of a loaded library; null when the library is not loaded (yet).</summary>
    public static Type? FindType(string assemblyName, string typeName) =>
        AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == assemblyName)?.GetType(typeName);

    /// <summary>
    /// Adds <paramref name="handler"/> to the event of <paramref name="target"/> (null for a static event of
    /// <paramref name="type"/>); false when there is no such event.
    /// </summary>
    public static bool TryAdd(Type type, object? target, string eventName, Action handler)
    {
        const BindingFlags Flags = BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance;
        // An event implemented explicitly is only found on its interface
        var info = type.GetEvent(eventName, Flags) ?? type.GetInterfaces().Select(i => i.GetEvent(eventName, Flags)).FirstOrDefault(e => e is not null);
        if (info?.EventHandlerType is not { } delegateType) return false;
        var parameters = delegateType.GetMethod("Invoke")!.GetParameters().Select(p => Expression.Parameter(p.ParameterType, p.Name)).ToArray();
        var call = Expression.Lambda(delegateType, Expression.Invoke(Expression.Constant(handler)), parameters).Compile();
        info.AddEventHandler(target, call);
        return true;
    }
}
