using System.Reflection;
using Xunit;

namespace LinkEngine.Editor.SelfTests;

/// <summary>
/// Headless logic self-test runner (--selftest). Discovers [Fact]/[Theory] methods in the test classes compiled into
/// this executable and runs them sequentially; no window or GL context is created.
/// </summary>
public static class SelfTestRunner
{
    private sealed record Case(string Name, Type Type, MethodInfo Method, object[] Args);

    public static int Run(bool verbose)
    {
        var asm = typeof(SelfTestRunner).Assembly;
        var cases = new List<Case>();
        foreach (var type in asm.GetTypes().Where(t => t.IsClass && !t.IsAbstract && t.Namespace == "LinkEngine.Tests").OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static).OrderBy(x => x.MetadataToken))
            {
                if (m.GetCustomAttribute<FactAttribute>() != null)
                    cases.Add(new Case($"{type.Name}.{m.Name}", type, m, Array.Empty<object>()));
                else if (m.GetCustomAttribute<TheoryAttribute>() != null)
                {
                    foreach (var d in m.GetCustomAttributes<InlineDataAttribute>())
                        cases.Add(new Case($"{type.Name}.{m.Name}({string.Join(", ", d.Data.Select(x => x?.ToString() ?? "null"))})", type, m, d.Data));
                }
            }
        }

        Console.WriteLine($"SELFTEST: {cases.Count} logic tests");
        int passed = 0; var failures = new List<string>();
        foreach (var c in cases)
        {
            object instance = null;
            try
            {
                if (!c.Method.IsStatic) instance = Activator.CreateInstance(c.Type);
                c.Method.Invoke(instance, c.Args);
                passed++;
                if (verbose) Console.WriteLine($"SELFTEST PASS: {c.Name}");
            }
            catch (TargetInvocationException tie)
            {
                var ex = tie.InnerException ?? tie;
                string detail = ex is AssertException ? ex.Message : ex.GetType().Name + ": " + ex.Message;
                failures.Add($"{c.Name} — {detail}");
                Console.WriteLine($"SELFTEST FAIL: {c.Name}\n    {detail.Replace("\n", "\n    ")}");
            }
            catch (Exception ex)
            {
                failures.Add($"{c.Name} — {ex.GetType().Name}: {ex.Message}");
                Console.WriteLine($"SELFTEST FAIL: {c.Name}\n    {ex.GetType().Name}: {ex.Message}");
            }
            finally
            {
                if (instance is IDisposable d) { try { d.Dispose(); } catch { } }
            }
        }
        Console.WriteLine($"SELFTEST SUMMARY: {passed} passed, {failures.Count} failed");
        Console.WriteLine(failures.Count == 0 ? "RESULT: PASS" : "RESULT: FAIL");
        return failures.Count == 0 ? 0 : 1;
    }
}
