using NetFix.Models;

namespace NetFix.Services;

public sealed class RandomLaneRecorder
{
    public const double ChordWindowSeconds = 0.100;
    public const int LeftLane = 0;
    public const int RightLane = 3;
    private const int LaneCount = 4;
    private const double RepeatGuardSeconds = 0.045;
    private const double MinStepSeconds = 0.001;

    private int? _pendingInput;
    private double _pendingTime;

    public void Reset() => _pendingInput = null;

    public IReadOnlyList<int> Add(List<NoteEntry> notes, double position, int input)
    {
        ArgumentNullException.ThrowIfNull(notes);

        if (_pendingInput is { } pending && pending != input && notes.Count > 0
            && position >= _pendingTime && position - _pendingTime <= ChordWindowSeconds)
        {
            double chordTime = notes[^1].Time;
            notes[^1].Lane = LeftLane;
            notes.Add(new NoteEntry { Time = chordTime, Lane = RightLane });
            _pendingInput = null;
            return [LeftLane, RightLane];
        }

        double seconds = Math.Round(Math.Max(0, position), 3);
        if (notes.Count > 0) seconds = Math.Max(seconds, notes[^1].Time + MinStepSeconds);

        int previous = notes.Count == 0 ? -1 : notes[^1].Lane;
        Span<bool> recent = stackalloc bool[LaneCount];
        for (int i = notes.Count - 1; i >= 0 && seconds - notes[i].Time < RepeatGuardSeconds; i--)
            recent[notes[i].Lane] = true;

        Span<int> candidates = stackalloc int[LaneCount];
        int count = 0;
        for (int lane = 0; lane < LaneCount; lane++)
            if (lane != previous && !recent[lane]) candidates[count++] = lane;

        int chosen = count > 0
            ? candidates[Random.Shared.Next(count)]
            : (previous + Random.Shared.Next(1, LaneCount)) % LaneCount;

        notes.Add(new NoteEntry { Time = seconds, Lane = chosen });
        _pendingInput = input;
        _pendingTime = position;
        return [chosen];
    }
}
