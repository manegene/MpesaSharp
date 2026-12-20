using System.Runtime.CompilerServices;

namespace MpesaSharp.Checks;

/// <summary>Throws when something is not as expected, which fails the check.</summary>
internal static class Expect
{
    public static void Same<T>(T expected, T actual, [CallerArgumentExpression(nameof(actual))] string what = "")
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new InvalidOperationException($"{what}: expected '{expected}' but got '{actual}'");
    }

    public static void SameList<T>(IEnumerable<T> expected, IEnumerable<T> actual, [CallerArgumentExpression(nameof(actual))] string what = "")
    {
        if (!expected.SequenceEqual(actual))
            throw new InvalidOperationException($"{what}: expected [{string.Join(", ", expected)}] but got [{string.Join(", ", actual)}]");
    }

    public static void True(bool condition, [CallerArgumentExpression(nameof(condition))] string what = "")
    {
        if (!condition)
            throw new InvalidOperationException($"not true: {what}");
    }

    public static async Task<T> Throws<T>(Func<Task> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T expected)
        {
            return expected;
        }
        catch (Exception other)
        {
            throw new InvalidOperationException($"expected {typeof(T).Name} but got {other.GetType().Name}", other);
        }

        throw new InvalidOperationException($"expected {typeof(T).Name} but nothing was thrown");
    }

    public static Task<T> Throws<T>(Action action) where T : Exception => Throws<T>(() =>
    {
        action();
        return Task.CompletedTask;
    });
}
