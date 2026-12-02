namespace LongAnimation.Core.Validation;

public enum Severity { Error, Warning }

/// <param name="Path">JSON Pointer inside the document (e.g. <c>/scenes/2/dialogue/0</c>).</param>
public sealed record ValidationIssue(Severity Severity, string Code, string Message, string? Path = null, string? File = null)
{
    public override string ToString()
    {
        var level = Severity == Severity.Error ? "error" : "warning";
        var location = (File, Path) switch
        {
            (not null, { Length: > 0 }) => $"{File}#{Path}",
            (not null, _) => File,
            (null, { Length: > 0 }) => $"#{Path}",
            _ => "",
        };
        return location.Length == 0 ? $"{level} {Code}: {Message}" : $"{level} {Code} {location}: {Message}";
    }
}

/// <summary>Collects issues from every stage (schema, semantic rules, build, render).</summary>
public sealed class ValidationReport
{
    private readonly List<ValidationIssue> _issues = [];
    private readonly Lock _gate = new();

    public IReadOnlyList<ValidationIssue> Issues
    {
        get
        {
            lock (_gate)
            {
                return _issues.ToArray();
            }
        }
    }

    public int ErrorCount => Issues.Count(i => i.Severity == Severity.Error);

    public int WarningCount => Issues.Count(i => i.Severity == Severity.Warning);

    public bool HasErrors => ErrorCount > 0;

    public void Add(ValidationIssue issue)
    {
        lock (_gate)
        {
            _issues.Add(issue);
        }
    }

    public IssueSink For(string? file) => new(this, file);
}

/// <summary>Writes issues for a single file into a <see cref="ValidationReport"/>.</summary>
public sealed class IssueSink(ValidationReport report, string? file)
{
    public ValidationReport Report => report;

    public string? File => file;

    public int ErrorCount => report.Issues.Count(i => i.Severity == Severity.Error && i.File == file);

    public void Error(string code, string path, string message) =>
        report.Add(new ValidationIssue(Severity.Error, code, message, path, file));

    public void Warning(string code, string path, string message) =>
        report.Add(new ValidationIssue(Severity.Warning, code, message, path, file));
}
