namespace NetFix.Services.Mods;

public sealed record DomainListReport(int ValidCount, IReadOnlyList<DomainListIssue> Issues, string NormalizedText);
