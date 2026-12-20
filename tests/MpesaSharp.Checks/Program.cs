using MpesaSharp.Checks;

// Runs every check and exits with 1 if any of them fails, which is what CI looks at.
(string Name, Func<Task> Run)[] checks = [.. RequestChecks.All, .. FailureChecks.All, .. UtilityChecks.All, .. CallbackChecks.All];

var failures = 0;
foreach (var (name, run) in checks)
{
    try
    {
        await run();
        Console.WriteLine($"ok    {name}");
    }
    catch (Exception e)
    {
        failures++;
        Console.WriteLine($"FAIL  {name}\n      {e}");
    }
}

Console.WriteLine($"\n{checks.Length - failures} of {checks.Length} checks passed");
return failures is 0 ? 0 : 1;
