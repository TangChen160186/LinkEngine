using System.Collections;

namespace Xunit;

// Minimal in-assembly stand-in for the handful of xunit attributes/assertions the logic tests use. The project ships a
// single executable, so the tests are compiled into it and executed by SelfTestRunner (--selftest) instead of an
// external test host.

[AttributeUsage(AttributeTargets.Method)]
public sealed class FactAttribute : Attribute { public string Skip { get; set; } }

[AttributeUsage(AttributeTargets.Method)]
public sealed class TheoryAttribute : Attribute { public string Skip { get; set; } }

[AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
public sealed class InlineDataAttribute : Attribute
{
    public InlineDataAttribute(params object[] data) { Data = data ?? Array.Empty<object>(); }
    public object[] Data { get; }
}

public sealed class AssertException : Exception
{
    public AssertException(string message) : base(message) { }
}

public static class Assert
{
    private static string Fmt(object o) => o switch
    {
        null => "null",
        string s => "\"" + s + "\"",
        float f => f.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        double d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        IEnumerable e when o is not string => "[" + string.Join(", ", e.Cast<object>().Select(Fmt)) + "]",
        _ => o.ToString()
    };

    private static void Fail(string message) => throw new AssertException(message);

    public static void True(bool condition, string userMessage = null)
    {
        if (!condition) Fail(userMessage ?? "Assert.True() Failure");
    }

    public static void False(bool condition, string userMessage = null)
    {
        if (condition) Fail(userMessage ?? "Assert.False() Failure");
    }

    public static void Equal<T>(T expected, T actual)
    {
        if (expected is IEnumerable ee && actual is IEnumerable ae && expected is not string && actual is not string)
        {
            SequenceEqual(ee.Cast<object>().ToList(), ae.Cast<object>().ToList());
            return;
        }
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            Fail($"Assert.Equal() Failure\n  Expected: {Fmt(expected)}\n  Actual:   {Fmt(actual)}");
    }

    public static void Equal<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        SequenceEqual(expected.Cast<object>().ToList(), actual.Cast<object>().ToList());
    }

    private static void SequenceEqual(List<object> e, List<object> a)
    {
        if (e.Count != a.Count) Fail($"Assert.Equal() Failure: sequence length {e.Count} != {a.Count}\n  Expected: {Fmt(e)}\n  Actual:   {Fmt(a)}");
        for (int i = 0; i < e.Count; i++)
            if (!Equals(e[i], a[i])) Fail($"Assert.Equal() Failure at index {i}\n  Expected: {Fmt(e)}\n  Actual:   {Fmt(a)}");
    }

    public static void Equal(double expected, double actual, int precision)
    {
        double tol = Math.Pow(10, -precision) / 2 + 1e-12;
        if (Math.Abs(expected - actual) > tol) Fail($"Assert.Equal() Failure (precision {precision})\n  Expected: {Fmt(expected)}\n  Actual:   {Fmt(actual)}");
    }

    public static void NotNull(object obj) { if (obj == null) Fail("Assert.NotNull() Failure"); }
    public static void Null(object obj) { if (obj != null) Fail($"Assert.Null() Failure (got {Fmt(obj)})"); }
    public static void Same(object expected, object actual) { if (!ReferenceEquals(expected, actual)) Fail("Assert.Same() Failure: not the same reference"); }
    public static void NotSame(object expected, object actual) { if (ReferenceEquals(expected, actual)) Fail("Assert.NotSame() Failure: same reference"); }

    public static void InRange<T>(T actual, T low, T high) where T : IComparable<T>
    {
        if (actual.CompareTo(low) < 0 || actual.CompareTo(high) > 0)
            Fail($"Assert.InRange() Failure: {Fmt(actual)} is outside [{Fmt(low)}, {Fmt(high)}]");
    }

    public static void Contains(string expectedSubstring, string actualString)
    {
        if (actualString == null || !actualString.Contains(expectedSubstring, StringComparison.Ordinal))
            Fail($"Assert.Contains() Failure: \"{expectedSubstring}\" not found in \"{actualString}\"");
    }

    public static void DoesNotContain(string expectedSubstring, string actualString)
    {
        if (actualString != null && actualString.Contains(expectedSubstring, StringComparison.Ordinal))
            Fail($"Assert.DoesNotContain() Failure: \"{expectedSubstring}\" found in \"{actualString}\"");
    }

    public static void Contains<T>(T expected, IEnumerable<T> collection)
    {
        if (!collection.Contains(expected)) Fail($"Assert.Contains() Failure: {Fmt(expected)} not found in {Fmt(collection)}");
    }

    public static void Contains<T>(IEnumerable<T> collection, Predicate<T> filter)
    {
        if (!collection.Any(x => filter(x))) Fail("Assert.Contains() Failure: no element matched the predicate");
    }

    public static void DoesNotContain<T>(T expected, IEnumerable<T> collection)
    {
        if (collection.Contains(expected)) Fail($"Assert.DoesNotContain() Failure: {Fmt(expected)} was found");
    }

    public static void Empty(IEnumerable collection)
    {
        int n = 0; foreach (var _ in collection) n++;
        if (n != 0) Fail($"Assert.Empty() Failure: {n} items present");
    }

    public static void Single(IEnumerable collection)
    {
        int n = 0; foreach (var _ in collection) n++;
        if (n != 1) Fail($"Assert.Single() Failure: {n} items present");
    }

    public static T Single<T>(IEnumerable<T> collection)
    {
        var list = collection.ToList();
        if (list.Count != 1) Fail($"Assert.Single() Failure: {list.Count} items present");
        return list[0];
    }

    public static T IsType<T>(object obj)
    {
        if (obj is not T t) Fail($"Assert.IsType() Failure: expected {typeof(T).Name}, got {obj?.GetType().Name ?? "null"}");
        return (T)obj;
    }

    public static void All<T>(IEnumerable<T> collection, Action<T> action)
    {
        foreach (var item in collection) action(item);
    }

    public static void StartsWith(string expectedStart, string actualString)
    {
        if (actualString == null || !actualString.StartsWith(expectedStart, StringComparison.Ordinal))
            Fail($"Assert.StartsWith() Failure: \"{actualString}\" does not start with \"{expectedStart}\"");
    }

    public static void EndsWith(string expectedEnd, string actualString)
    {
        if (actualString == null || !actualString.EndsWith(expectedEnd, StringComparison.Ordinal))
            Fail($"Assert.EndsWith() Failure: \"{actualString}\" does not end with \"{expectedEnd}\"");
    }
}
