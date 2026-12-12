using System.Reflection;

namespace NaeTime.Tuning.Tests;

/// <summary>
/// A stand-in for an interface: calls to methods given a handler run it, other methods returning a Task do nothing, and anything else
/// throws. Every call is recorded.
/// </summary>
public class Fake<T> : DispatchProxy where T : class
{
    private readonly Dictionary<string, Func<object?[], object?>> _handlers = [];

    public List<(string Method, object?[] Arguments)> Calls { get; } = [];

    public static (T Instance, Fake<T> Fake) Create()
    {
        T instance = DispatchProxy.Create<T, Fake<T>>();
        return (instance, (Fake<T>)(object)instance);
    }

    public Fake<T> Returns<TResult>(string method, TResult result)
    {
        _handlers[method] = _ => Task.FromResult(result);
        return this;
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        args ??= [];
        Calls.Add((targetMethod.Name, args));

        if (_handlers.TryGetValue(targetMethod.Name, out Func<object?[], object?>? handler))
        {
            return handler(args);
        }
        if (targetMethod.ReturnType == typeof(Task))
        {
            return Task.CompletedTask;
        }
        throw new NotImplementedException($"{typeof(T).Name}.{targetMethod.Name} isn't faked");
    }
}
