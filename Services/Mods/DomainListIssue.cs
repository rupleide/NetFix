namespace NetFix.Services.Mods;

public sealed record DomainListIssue(int Line, string Text, string Message, bool IsDuplicate);
