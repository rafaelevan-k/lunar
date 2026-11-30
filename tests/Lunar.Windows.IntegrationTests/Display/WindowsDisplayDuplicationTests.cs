using Lunar.Application.Abstractions.Diagnostics;
using Lunar.Domain.Shared;
using Lunar.Windows.Display;
using Xunit;

namespace Lunar.Windows.IntegrationTests.Display;

/// <summary>The duplication rule on recorded layouts, and the result mapping with the user32 calls replaced (ADR-0029, BE-51).</summary>
public sealed class WindowsDisplayDuplicationTests
{
    private const long Igpu = 0x0000_0001_0000_A1B2;
    private const long Dgpu = 0x0000_0001_0000_C3D4;

    private sealed class RecordingLog : IDiagnosticLog
    {
        public List<DiagnosticEvent> Events { get; } = [];

        public void Write(DiagnosticEvent diagnosticEvent) => Events.Add(diagnosticEvent);
    }

    private sealed class FakeNative(params int[] errors) : IDisplayConfigNative
    {
        private readonly Queue<int> _errors = new(errors);

        public IReadOnlyList<DisplayPath> Paths { get; init; } = [];

        public int Calls { get; private set; }

        public int QueryActivePaths(out IReadOnlyList<DisplayPath> paths)
        {
            Calls++;
            var error = _errors.Count > 0 ? _errors.Dequeue() : 0;
            paths = error == 0 ? Paths : [];
            return error;
        }
    }

    private static DisplayPath Path(uint source, uint target, long sourceAdapter = Igpu, long targetAdapter = Igpu) =>
        new(sourceAdapter, source, targetAdapter, target);

    private static readonly Dictionary<string, DisplayPath[]> RecordedLayouts = new()
    {
        ["nothing active"] = [],
        ["laptop alone"] = [Path(0, 0x1000)],
        ["second screen only"] = [Path(0, 0x2000)],
        ["extend, two displays"] = [Path(0, 0x1000), Path(1, 0x2000)],
        ["extend, three displays"] = [Path(0, 0x1000), Path(1, 0x2000), Path(2, 0x3000)],
        ["duplicate, laptop and projector"] = [Path(0, 0x1000), Path(0, 0x2000)],
        ["duplicate of two, third extended"] = [Path(0, 0x1000), Path(0, 0x2000), Path(1, 0x3000)],
        ["same source id on two adapters"] = [Path(0, 0x1000), Path(0, 0x2000, Dgpu, Dgpu)],
        ["same target reported twice"] = [Path(0, 0x1000), Path(0, 0x1000)],
        ["duplicate across adapters"] = [Path(0, 0x1000), Path(0, 0x2000, Igpu, Dgpu)],
    };

    [Theory]
    [InlineData("nothing active", false)]
    [InlineData("laptop alone", false)]
    [InlineData("second screen only", false)]
    [InlineData("extend, two displays", false)]
    [InlineData("extend, three displays", false)]
    [InlineData("duplicate, laptop and projector", true)]
    [InlineData("duplicate of two, third extended", true)]
    [InlineData("same source id on two adapters", false)]
    [InlineData("same target reported twice", false)]
    [InlineData("duplicate across adapters", true)]
    public void TheRuleFindsADuplicatedSource(string layout, bool duplicating) =>
        Assert.Equal(duplicating, DisplayDuplicationRule.IsDuplicating(RecordedLayouts[layout]));

    [Fact]
    public void ADuplicatedLayoutIsReported()
    {
        var native = new FakeNative { Paths = [Path(0, 0x1000), Path(0, 0x2000)] };

        var result = new WindowsDisplayDuplication(native).IsDuplicating();

        Assert.True(result.IsSuccess);
        Assert.True(result.Value);
    }

    [Fact]
    public void ALayoutThatChangesWhileReadingIsReadAgain()
    {
        var native = new FakeNative(WindowsDisplayDuplication.ErrorInsufficientBuffer, WindowsDisplayDuplication.ErrorInsufficientBuffer)
        {
            Paths = [Path(0, 0x1000), Path(1, 0x2000)]
        };

        var result = new WindowsDisplayDuplication(native).IsDuplicating();

        Assert.True(result.IsSuccess);
        Assert.False(result.Value);
        Assert.Equal(3, native.Calls);
    }

    [Fact]
    public void TheRetryStopsAtItsLimit()
    {
        var log = new RecordingLog();
        var native = new FakeNative(Enumerable.Repeat(WindowsDisplayDuplication.ErrorInsufficientBuffer, 10).ToArray());

        var result = new WindowsDisplayDuplication(native, log).IsDuplicating();

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorCode.DeviceUnavailable, result.Error!.Code);
        Assert.Equal(WindowsDisplayDuplication.MaxAttempts, native.Calls);
        Assert.Single(log.Events);
    }

    [Theory]
    [InlineData(WindowsDisplayDuplication.ErrorAccessDenied, ErrorCode.AccessDenied)]
    [InlineData(50, ErrorCode.DeviceUnavailable)] // ERROR_NOT_SUPPORTED
    [InlineData(87, ErrorCode.DeviceUnavailable)] // ERROR_INVALID_PARAMETER
    [InlineData(31, ErrorCode.DeviceUnavailable)] // ERROR_GEN_FAILURE
    public void AWin32FailureIsATypedResultAndIsNotRetried(int win32Error, ErrorCode expected)
    {
        var native = new FakeNative(win32Error);

        var result = new WindowsDisplayDuplication(native).IsDuplicating();

        Assert.True(result.IsFailure);
        Assert.Equal(expected, result.Error!.Code);
        Assert.Equal(1, native.Calls);
    }

    [Fact]
    public void AFailureLogsAFixedEventAndItsCodeOnly()
    {
        var log = new RecordingLog();

        new WindowsDisplayDuplication(new FakeNative(WindowsDisplayDuplication.ErrorAccessDenied), log).IsDuplicating();

        Assert.Equal(
            [new DiagnosticEvent(DiagnosticLevel.Warning, "display.duplicate.failed", "Display", "IsDuplicating", ErrorCode.AccessDenied)],
            log.Events);
    }

    [Fact]
    public void ASuccessLogsNothing()
    {
        var log = new RecordingLog();

        new WindowsDisplayDuplication(new FakeNative { Paths = [Path(0, 0x1000), Path(0, 0x2000)] }, log).IsDuplicating();

        Assert.Empty(log.Events);
    }

    // The real user32 calls on this PC: the structures marshal, and what the adapter says matches the paths Windows reports.
    [Fact]
    public void TheRealLayoutOfThisPcIsRead()
    {
        var error = new User32DisplayConfig().QueryActivePaths(out var paths);
        var result = new WindowsDisplayDuplication().IsDuplicating();

        Assert.Equal(0, error);
        Assert.True(result.IsSuccess, result.Error?.SafeMessage);
        Assert.NotEmpty(paths);
        Assert.Equal(paths.Count, paths.Select(p => (p.TargetAdapter, p.TargetId)).Distinct().Count());
        Assert.Equal(DisplayDuplicationRule.IsDuplicating(paths), result.Value);
        if (paths.Count == 1)
            Assert.False(result.Value);
    }
}
