using LiveRecorder.Application.Services;
using LiveRecorder.Domain.Enums;
using Xunit;

namespace LiveRecorder.Tests;

public sealed class RecordSessionStateFilterTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("all")]
    [InlineData("ALL")]
    public void ResolveStatusFilter_AllOrEmpty_ReturnsNull(string? state)
    {
        Assert.Null(RecordSessionService.ResolveStatusFilter(state));
    }

    [Fact]
    public void ResolveStatusFilter_Active_ReturnsActiveStatuses()
    {
        var result = RecordSessionService.ResolveStatusFilter("active");
        Assert.NotNull(result);
        Assert.Equal(3, result!.Count);
        Assert.Contains(RecordSessionStatus.Starting, result);
        Assert.Contains(RecordSessionStatus.Running, result);
        Assert.Contains(RecordSessionStatus.Stopping, result);
    }

    [Theory]
    [InlineData("Pending", RecordSessionStatus.Pending)]
    [InlineData("0", RecordSessionStatus.Pending)]
    [InlineData("Starting", RecordSessionStatus.Starting)]
    [InlineData("1", RecordSessionStatus.Starting)]
    [InlineData("Running", RecordSessionStatus.Running)]
    [InlineData("running", RecordSessionStatus.Running)]
    [InlineData("2", RecordSessionStatus.Running)]
    [InlineData("Stopping", RecordSessionStatus.Stopping)]
    [InlineData("3", RecordSessionStatus.Stopping)]
    [InlineData("Completed", RecordSessionStatus.Completed)]
    [InlineData("4", RecordSessionStatus.Completed)]
    [InlineData("Failed", RecordSessionStatus.Failed)]
    [InlineData("5", RecordSessionStatus.Failed)]
    [InlineData("Stopped", RecordSessionStatus.Stopped)]
    [InlineData("6", RecordSessionStatus.Stopped)]
    public void ResolveStatusFilter_EnumNameOrNumericValue_ReturnsMatchingStatus(string input, RecordSessionStatus expected)
    {
        var result = RecordSessionService.ResolveStatusFilter(input);
        Assert.NotNull(result);
        Assert.Equal([expected], result);
    }

    [Fact]
    public void ResolveStatusFilter_CommaSeparatedValues_ReturnsUnion()
    {
        var result = RecordSessionService.ResolveStatusFilter("Starting, 2, failed");
        Assert.NotNull(result);
        Assert.Equal(3, result!.Count);
        Assert.Contains(RecordSessionStatus.Starting, result);
        Assert.Contains(RecordSessionStatus.Running, result);
        Assert.Contains(RecordSessionStatus.Failed, result);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("99")]
    [InlineData("-1")]
    [InlineData("Running,invalid")]
    public void ResolveStatusFilter_UnsupportedValue_ThrowsArgumentException(string input)
    {
        var ex = Assert.Throws<ArgumentException>(() => RecordSessionService.ResolveStatusFilter(input));
        Assert.Contains("Unsupported recording session state filter", ex.Message, StringComparison.Ordinal);
    }
}
