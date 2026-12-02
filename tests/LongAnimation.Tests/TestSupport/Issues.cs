using LongAnimation.Core.Validation;

namespace LongAnimation.Tests.TestSupport;

/// <summary>Assertion helpers that look at issue codes/severity only (never at the Vietnamese wording).</summary>
public static class Issues
{
    public static IReadOnlyList<string> ErrorCodes(this ValidationReport report) =>
        report.Issues.Where(i => i.Severity == Severity.Error).Select(i => i.Code).ToList();

    public static IReadOnlyList<string> WarningCodes(this ValidationReport report) =>
        report.Issues.Where(i => i.Severity == Severity.Warning).Select(i => i.Code).ToList();

    public static string Describe(this ValidationReport report) =>
        report.Issues.Count == 0 ? "(no issues)" : string.Join(Environment.NewLine, report.Issues.Select(i => i.ToString()));

    public static void AssertNoIssues(ValidationReport report) =>
        Assert.True(report.Issues.Count == 0, "Expected no issues but got:" + Environment.NewLine + report.Describe());

    public static void AssertNoErrors(ValidationReport report) =>
        Assert.True(!report.HasErrors, "Expected no errors but got:" + Environment.NewLine + report.Describe());

    /// <summary>Asserts that exactly one issue has <paramref name="code"/> and that it has the given severity.</summary>
    public static ValidationIssue AssertSingle(ValidationReport report, string code, Severity severity)
    {
        var matches = report.Issues.Where(i => i.Code == code).ToList();
        Assert.True(matches.Count == 1, $"Expected exactly one {code} but got {matches.Count}:" + Environment.NewLine + report.Describe());
        Assert.Equal(severity, matches[0].Severity);
        return matches[0];
    }

    /// <summary>Asserts that at least one issue has <paramref name="code"/> and every such issue has the given severity.</summary>
    public static void AssertHas(ValidationReport report, string code, Severity severity)
    {
        var matches = report.Issues.Where(i => i.Code == code).ToList();
        Assert.True(matches.Count > 0, $"Expected {code} but got:" + Environment.NewLine + report.Describe());
        Assert.All(matches, i => Assert.Equal(severity, i.Severity));
    }

    public static void AssertLacks(ValidationReport report, string code) =>
        Assert.True(report.Issues.All(i => i.Code != code), $"Did not expect {code}:" + Environment.NewLine + report.Describe());
}
