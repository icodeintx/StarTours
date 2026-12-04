using System.Reflection;
using StarTours.Tests;
using Xunit;

// Run the same xUnit test methods directly when an isolated host disallows VSTest's loopback transport.
var passed = 0;
var failed = 0;
foreach (var method in typeof(NavigationTests).GetMethods().Where(m => m.IsDefined(typeof(FactAttribute)) || m.IsDefined(typeof(TheoryAttribute))))
{
    var rows = method.GetCustomAttributesData().Where(a => a.AttributeType == typeof(InlineDataAttribute))
        .Select(a => ((IEnumerable<CustomAttributeTypedArgument>)a.ConstructorArguments[0].Value!).Select(v => v.Value).ToArray()).ToArray();
    if (rows.Length == 0) rows = [[]];
    foreach (var row in rows)
    {
        var name = $"{method.Name}({string.Join(",", row)})";
        try
        {
            using var fixture = new NavigationTests();
            if (method.Invoke(fixture, row) is Task task) await task;
            Console.WriteLine($"PASS {name}"); passed++;
        }
        catch (Exception error)
        {
            Console.WriteLine($"FAIL {name}: {(error is TargetInvocationException invocation ? invocation.InnerException : error)}"); failed++;
        }
    }
}
Console.WriteLine($"{passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;
