using System.Runtime.InteropServices;
using WinMessages.App;

namespace WinMessages.Core.Tests;

/// <summary>
/// Lo que cambia entre la versión de 64 bits del programa y la de 32. Las estructuras son las de evntrace.h y evntcons.h: .NET les da el
/// tamaño que tienen en Windows según los bits del proceso, así que vale para las dos si se pasan las pruebas en las dos.
/// </summary>
public class BitnessTests
{
    private static readonly RecordCallback Callback = _ => { };

    private delegate void RecordCallback(nint record);

    [Fact]
    public void LogFile_HasTheShapeOfWindows()
    {
        Assert.Equal(Marshal.SizeOf<LogFile>(), TraceLayout.LogFileSize);
        Assert.Equal(Marshal.OffsetOf<TraceProperties>(nameof(TraceProperties.LoggerNameOffset)), TraceLayout.NameOffset);
        Assert.Equal(120, Marshal.SizeOf<TraceProperties>());

        var data = Marshal.AllocHGlobal(TraceLayout.LogFileSize);
        try
        {
            var callback = Marshal.GetFunctionPointerForDelegate(Callback);
            TraceLayout.WriteLogFile(data, 1234, callback);
            var file = Marshal.PtrToStructure<LogFile>(data);
            Assert.Equal((0, 1234, 0x10000100u, callback, 0), (file.LogFileName, file.LoggerName, file.ProcessTraceMode, file.EventRecordCallback, file.BufferCallback));
        }
        finally
        {
            Marshal.FreeHGlobal(data);
        }
    }

    [Fact]
    public void Record_IsReadWhereWindowsWritesIt()
    {
        var provider = Guid.NewGuid();
        byte[] sent = [1, 2, 3, 4, 5];
        var content = GCHandle.Alloc(sent, GCHandleType.Pinned);
        var data = Marshal.AllocHGlobal(Marshal.SizeOf<EventRecord>());
        try
        {
            Marshal.StructureToPtr(new EventRecord { Flags = 0x20, ProcessId = 1234, Version = 3, ProviderId = provider, Id = 40_010, Opcode = 36, UserDataLength = 5, UserData = content.AddrOfPinnedObject() }, data, false);
            Assert.Equal((provider, 40_010, (byte)36), (TraceLayout.GetProvider(data), TraceLayout.GetId(data), TraceLayout.GetOpcode(data)));
            Assert.Equal((3, 1234, 4), (TraceLayout.GetVersion(data), TraceLayout.GetProcess(data), TraceLayout.GetPointerSize(data)));
            Assert.Equal(sent, TraceLayout.GetData(data));

            Marshal.StructureToPtr(new EventRecord { ProviderId = provider }, data, false);
            Assert.Empty(TraceLayout.GetData(data));
            Assert.Equal(8, TraceLayout.GetPointerSize(data));
        }
        finally
        {
            Marshal.FreeHGlobal(data);
            content.Free();
        }
    }

    [Fact]
    public void Trace_KnowsWhenItCouldNotOpen()
    {
        Assert.True(TraceLayout.IsInvalid(ulong.MaxValue));
        Assert.Equal(!Environment.Is64BitProcess, TraceLayout.IsInvalid(uint.MaxValue));
        Assert.False(TraceLayout.IsInvalid(5));
    }

    [Theory]
    [InlineData(true, true, 0)]
    [InlineData(false, false, 0)]
    [InlineData(false, true, 1)]
    public void Window_WarnsOnlyIfThereIsABetterVersion(bool isProgram64, bool isWindows64, int expected) =>
        Assert.Equal(expected, App.App.FindMismatch(isProgram64, isWindows64).Count);

    [StructLayout(LayoutKind.Sequential)]
    private struct TraceProperties
    {
        // WNODE_HEADER.
        public uint WnodeSize;
        public uint ProviderId;
        public ulong HistoricalContext;
        public long TimeStamp;
        public Guid Guid;
        public uint ClientContext;
        public uint WnodeFlags;

        public uint BufferSize;
        public uint MinimumBuffers;
        public uint MaximumBuffers;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint FlushTimer;
        public uint EnableFlags;
        public int AgeLimit;
        public uint NumberOfBuffers;
        public uint FreeBuffers;
        public uint EventsLost;
        public uint BuffersWritten;
        public uint LogBuffersLost;
        public uint RealTimeBuffersLost;
        public nint LoggerThreadId;
        public uint LogFileNameOffset;
        public uint LoggerNameOffset;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LogFile
    {
        public nint LogFileName;
        public nint LoggerName;
        public long CurrentTime;
        public uint BuffersRead;
        public uint ProcessTraceMode;
        public OldEvent CurrentEvent;
        public LogFileHeader LogfileHeader;
        public nint BufferCallback;
        public uint BufferSize;
        public uint Filled;
        public uint EventsLost;
        public nint EventRecordCallback;
        public uint IsKernelTrace;
        public nint Context;
    }

    /// <summary>EVENT_TRACE.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct OldEvent
    {
        public ushort Size;
        public ushort FieldTypeFlags;
        public uint Version;
        public uint ThreadId;
        public uint ProcessId;
        public long TimeStamp;
        public Guid Guid;
        public ulong ProcessorTime;
        public uint InstanceId;
        public uint ParentInstanceId;
        public Guid ParentGuid;
        public nint MofData;
        public uint MofLength;
        public uint ClientContext;
    }

    /// <summary>TRACE_LOGFILE_HEADER.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct LogFileHeader
    {
        public uint BufferSize;
        public uint Version;
        public uint ProviderVersion;
        public uint NumberOfProcessors;
        public long EndTime;
        public uint TimerResolution;
        public uint MaximumFileSize;
        public uint LogFileMode;
        public uint BuffersWritten;
        public Guid LogInstanceGuid;
        public nint LoggerName;
        public nint LogFileName;
        public TimeZone TimeZone;
        public long BootTime;
        public long PerfFreq;
        public long StartTime;
        public uint ReservedFlags;
        public uint BuffersLost;
    }

    /// <summary>TIME_ZONE_INFORMATION.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TimeZone
    {
        public int Bias;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string StandardName;
        public Guid StandardDate; // SYSTEMTIME: 8 números de 16 bits.
        public int StandardBias;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DaylightName;
        public Guid DaylightDate;
        public int DaylightBias;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EventRecord
    {
        public ushort Size;
        public ushort HeaderType;
        public ushort Flags;
        public ushort EventProperty;
        public uint ThreadId;
        public uint ProcessId;
        public long TimeStamp;
        public Guid ProviderId;
        public ushort Id;
        public byte Version;
        public byte Channel;
        public byte Level;
        public byte Opcode;
        public ushort Task;
        public ulong Keyword;
        public ulong ProcessorTime;
        public Guid ActivityId;
        public uint BufferContext;
        public ushort ExtendedDataCount;
        public ushort UserDataLength;
        public nint ExtendedData;
        public nint UserData;
        public nint UserContext;
    }
}
