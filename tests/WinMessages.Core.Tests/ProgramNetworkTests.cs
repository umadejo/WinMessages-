using WinMessages.App;

namespace WinMessages.Core.Tests;

public class ProgramNetworkTests
{
    private static readonly DateTime Start = new(2026, 5, 4, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void Recorder_GivesEachMinuteOnce()
    {
        var windows = new FakeWindows();
        var recorder = new ProgramNetworkRecorder(windows, windows);
        Assert.Null(recorder.Read());
        var total = 0.0;
        for (var second = 20; second <= 5 * 3600; second += 20)
        {
            windows.Seconds = second;
            if (recorder.Read() is { } slice)
            {
                Assert.Equal(TimeSpan.FromMinutes(1), slice.End - slice.Start);
                total += slice.Programs.Single(item => item.Name == "juego").Received;
            }
        }

        // Cada hora cambia el principio de la cuenta, y no se pierde ni se repite nada.
        Assert.Equal(5 * 60 * 1000, total);
        Assert.InRange(windows.Starts.Distinct().Count(), 4, 6);
    }

    [Fact]
    public void Recorder_DropsWhatItCannotPlaceInTime()
    {
        var windows = new FakeWindows();
        var recorder = new ProgramNetworkRecorder(windows, windows);
        recorder.Read();

        // Suspendido media hora: no se sabe en qué minuto fue.
        windows.Seconds = 1800;
        Assert.Null(recorder.Read());
        windows.Seconds = 1860;
        Assert.NotNull(recorder.Read());
    }

    // Windows suma 1000 bytes por minuto, y lo cuenta al acabar cada uno.
    private sealed class FakeWindows : IUsageReader, ITrafficReader
    {
        public int Seconds { get; set; }

        public List<DateTime> Starts { get; } = [];

        public TrafficCounters ReadTraffic() => new(Start.AddSeconds(Seconds), Seconds * 100L, 0);

        public IReadOnlyList<TrafficSlice> Read(IReadOnlyList<(DateTime Start, DateTime End)> parts, CancellationToken cancellation)
        {
            Starts.Add(parts[0].Start);
            return [TrafficSlice.Create(parts[0].Start, parts[0].End, [new("juego", Seconds / 60 * 1000, 0)])];
        }
    }
}
