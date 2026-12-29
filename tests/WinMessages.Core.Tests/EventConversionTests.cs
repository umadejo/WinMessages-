using System.Diagnostics.Eventing.Reader;
using System.Security.Principal;

namespace WinMessages.Core.Tests;

public class EventConversionTests
{
    public static TheoryData<Exception> ReadErrors => [new UnauthorizedAccessException(), new EventLogException(), new IOException()];

    [Theory]
    [MemberData(nameof(ReadErrors))]
    public void Convert_KeepsEventsWhoseTextCannotBeRead(Exception error)
    {
        using var record = new FakeRecord(error);

        var entry = WindowsEventSource.Convert(record, "System");

        Assert.Equal((153, "Disk", Severity.Warn), (entry.EventId, entry.Provider, entry.Severity));
        Assert.Null(entry.Message);
        Assert.Empty(entry.Properties);
        Assert.Contains("(sin mensaje)", LineFormatter.Format(entry));
    }

    [Fact]
    public void Convert_DoesNotHideProgramErrors()
    {
        using var record = new FakeRecord(new InvalidOperationException());

        Assert.Throws<InvalidOperationException>(() => WindowsEventSource.Convert(record, "System"));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData((long)StandardEventKeywords.AuditSuccess, false)]
    [InlineData((long)StandardEventKeywords.AuditFailure, true)]
    [InlineData(unchecked((long)0x8010000000000000), true)] // Como llegan los de Security.
    public void Convert_ReadsAuditFailureMark(long? keywords, bool expected)
    {
        using var record = new FakeRecord(new EventLogException(), keywords);

        Assert.Equal(expected, WindowsEventSource.Convert(record, "Security").IsAuditFailure);
    }

    /// <summary>Evento inventado: su texto y sus valores fallan siempre.</summary>
    private sealed class FakeRecord(Exception error, long? keywords = null) : EventRecord
    {
        public override string FormatDescription() => throw error;

        public override string FormatDescription(IEnumerable<object> values) => throw error;

        public override IList<EventProperty> Properties => throw error;

        public override string ToXml() => "";

        public override int Id => 153;

        public override byte? Version => 0;

        public override byte? Level => 3;

        public override int? Task => null;

        public override short? Opcode => null;

        public override long? Keywords => keywords;

        public override long? RecordId => 1;

        public override string ProviderName => "Disk";

        public override Guid? ProviderId => null;

        public override string LogName => "System";

        public override int? ProcessId => null;

        public override int? ThreadId => null;

        public override string MachineName => "EQUIPO";

        public override SecurityIdentifier? UserId => null;

        public override DateTime? TimeCreated => new DateTime(2026, 12, 27);

        public override Guid? ActivityId => null;

        public override Guid? RelatedActivityId => null;

        public override int? Qualifiers => null;

        public override string LevelDisplayName => "";

        public override string TaskDisplayName => "";

        public override string OpcodeDisplayName => "";

        public override IEnumerable<string> KeywordsDisplayNames => [];

        public override EventBookmark Bookmark => throw error;
    }
}
