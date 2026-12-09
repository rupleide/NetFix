using System.Globalization;
using NetFix.Models;

namespace NetFix.Services;

public static class GameStatsQueries
{
    private const string RankOrder = "SABCDF";

    public static IReadOnlyList<GameTrackStats> Recent(IEnumerable<GameTrackStats> history, int count) =>
        [.. history.OrderByDescending(track => track.LastPlayed).Take(count)];

    public static string? BestRankFor(IEnumerable<GameTrackStats> history, string trackTitle)
    {
        if (string.IsNullOrWhiteSpace(trackTitle))
            return null;

        string title = NormalizeTitle(trackTitle);
        int best = RankOrder.Length;

        foreach (GameTrackStats track in history)
        {
            if (track.TrackTitle is null ||
                !string.Equals(NormalizeTitle(track.TrackTitle), title, StringComparison.OrdinalIgnoreCase) ||
                track.BestRank?.Trim() is not { Length: 1 } rank)
                continue;

            int position = RankOrder.IndexOf(char.ToUpperInvariant(rank[0]));
            if (position == 0)
                return "S";
            if (position >= 0 && position < best)
                best = position;
        }

        return best < RankOrder.Length ? RankOrder[best].ToString() : null;
    }

    public static IReadOnlyList<GameTrackStats> Sort(IEnumerable<GameTrackStats> history, string mode)
    {
        IOrderedEnumerable<GameTrackStats> sorted = mode switch
        {
            "TitleAsc" => history.OrderBy(track => track.TrackTitle),
            "LastPlayedAsc" => history.OrderBy(track => track.LastPlayed),
            "TimesPlayedDesc" => history.OrderByDescending(track => track.TimesPlayed),
            "TimesPlayedAsc" => history.OrderBy(track => track.TimesPlayed),
            "BestScoreDesc" => history.OrderByDescending(track => track.BestScore),
            "BestAccuracyDesc" => history.OrderByDescending(track => track.BestAccuracy),
            _ => history.OrderByDescending(track => track.LastPlayed)
        };

        return [.. sorted];
    }

    public static IReadOnlyList<GameTrackStats> Search(IEnumerable<GameTrackStats> history, string query)
    {
        if (string.IsNullOrWhiteSpace(query))
            return [.. history];

        return [.. history.Where(track => track.TrackTitle?.Contains(query, StringComparison.OrdinalIgnoreCase) is true)];
    }

    public static string GamesWord(int count)
    {
        int lastTwo = Math.Abs(count % 100);
        string word = lastTwo switch
        {
            >= 11 and <= 14 => "игр",
            _ => (lastTwo % 10) switch
            {
                1 => "игра",
                >= 2 and <= 4 => "игры",
                _ => "игр"
            }
        };

        return string.Create(CultureInfo.InvariantCulture, $"{count} {word}");
    }

    public static string FormatScore(int score) =>
        score.ToString("N0", CultureInfo.InvariantCulture).Replace(',', '\u00A0');

    private static string NormalizeTitle(string title) =>
        title.Trim().Replace(" — ", " - ", StringComparison.Ordinal).Replace(" – ", " - ", StringComparison.Ordinal);
}
