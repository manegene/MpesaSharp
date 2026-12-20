using Xunit;

namespace MpesaSharp.Tests;

/// <summary>Shows every check in Test Explorer and in dotnet test, one entry each.</summary>
public class AllTests
{
    private static readonly Dictionary<string, Func<Task>> Checks =
        new[] { RequestChecks.All, FailureChecks.All, UtilityChecks.All, CallbackChecks.All }
            .SelectMany(group => group)
            .ToDictionary(check => check.Item1, check => check.Item2);

    public static TheoryData<string> Names
    {
        get
        {
            var names = new TheoryData<string>();
            foreach (var name in Checks.Keys)
                names.Add(name);
            return names;
        }
    }

    [Theory]
    [MemberData(nameof(Names))]
    public Task Check(string name) => Checks[name]();
}
