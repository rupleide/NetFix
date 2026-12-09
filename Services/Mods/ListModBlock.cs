namespace NetFix.Services.Mods;

public static class ListModBlock
{
    public const string Begin = "# NetFix mods: begin";
    public const string End = "# NetFix mods: end";

    public static List<string> Compose(IEnumerable<string> current,
        IReadOnlyList<IReadOnlyList<string>> knownModLists,
        IReadOnlyList<IReadOnlyList<string>> activeModLists,
        string placeholder)
    {
        var lines = current.Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
        if (!RemoveBlocks(lines)) RemoveUnmarkedTail(lines, knownModLists);

        var present = new HashSet<string>(lines, StringComparer.OrdinalIgnoreCase);
        var added = activeModLists.SelectMany(list => list).Where(present.Add).ToList();

        if (lines.Concat(added).All(line => line.StartsWith('#')))
            lines.Add(placeholder);

        return [.. lines, Begin, .. added, End];
    }

    private static bool RemoveBlocks(List<string> lines)
    {
        bool found = false;
        for (int begin = lines.IndexOf(Begin); begin >= 0; begin = lines.IndexOf(Begin))
        {
            found = true;
            int end = lines.IndexOf(End, begin);
            lines.RemoveRange(begin, end < 0 ? 1 : end - begin + 1);
        }
        return found;
    }

    private static void RemoveUnmarkedTail(List<string> lines, IReadOnlyList<IReadOnlyList<string>> knownModLists)
    {
        while (knownModLists.FirstOrDefault(list => EndsWith(lines, list)) is { } tail)
            lines.RemoveRange(lines.Count - tail.Count, tail.Count);
    }

    private static bool EndsWith(List<string> lines, IReadOnlyList<string> tail) =>
        tail.Count > 0 && tail.Count <= lines.Count &&
        lines.Skip(lines.Count - tail.Count).SequenceEqual(tail, StringComparer.OrdinalIgnoreCase);
}
