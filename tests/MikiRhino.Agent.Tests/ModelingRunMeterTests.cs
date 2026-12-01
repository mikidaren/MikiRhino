using System.Reflection;
using MikiRhino.Agent.Metering;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Agent.Tests;

public sealed class ModelingRunMeterTests
{
    [Fact]
    public void AggregatesObservedFieldsAndCountsUnknownCallsWithoutFabricatingTokens()
    {
        var meter = new ModelingRunMeter();
        meter.StartModelCall(12, 30);
        meter.CompleteModelCall(null);
        meter.StartModelCall(18, 40);
        meter.CompleteModelCall(new ChatUsage());
        var unknown = meter.Snapshot();
        Assert.Equal(2, unknown.ModelCalls);
        Assert.Equal(2, unknown.ModelResponses);
        Assert.Equal(2, unknown.CallsWithoutUsage);
        Assert.Null(unknown.InputTokens);
        Assert.Null(unknown.OutputTokens);
        Assert.Null(unknown.CachedInputTokens);
        Assert.Null(unknown.CacheWriteTokens);
        meter.StartModelCall(20, 50);
        meter.CompleteModelCall(new ChatUsage(InputTokens: 100, CachedInputTokens: 60, CacheWriteTokens: 10));
        meter.StartModelCall();
        meter.CompleteModelCall(new ChatUsage(InputTokens: 25, OutputTokens: 5));
        var metrics = meter.Snapshot();
        Assert.Equal(4, metrics.ModelCalls);
        Assert.Equal(4, metrics.ModelResponses);
        Assert.Equal(2, metrics.CallsWithUsage);
        Assert.Equal(2, metrics.CallsWithoutUsage);
        Assert.Equal(1, metrics.CallsWithCacheUsage);
        Assert.Equal(125, metrics.InputTokens);
        Assert.Equal(5, metrics.OutputTokens);
        Assert.Equal(60, metrics.CachedInputTokens);
        Assert.Equal(10, metrics.CacheWriteTokens);
        Assert.Equal(50, metrics.MessageJsonBytes);
        Assert.Equal(120, metrics.ToolSchemaJsonBytes);
    }

    [Fact]
    public void ZeroIsObservedAndPartialUsageDoesNotInventOtherFields()
    {
        var meter = new ModelingRunMeter();
        meter.StartModelCall();
        meter.CompleteModelCall(new ChatUsage(CachedInputTokens: 0));
        var metrics = meter.Snapshot();
        Assert.Equal(1, metrics.CallsWithUsage);
        Assert.Equal(1, metrics.CallsWithCacheUsage);
        Assert.Equal(0, metrics.CachedInputTokens);
        Assert.Null(metrics.InputTokens);
        Assert.Null(metrics.OutputTokens);
        Assert.Null(metrics.CacheWriteTokens);
    }

    [Fact]
    public void InterruptedCallsPreserveObservedUsageWithoutCountingAResponse()
    {
        var clock = new ManualClock();
        var meter = new ModelingRunMeter(clock);
        meter.StartModelCall();
        clock.Advance(25);
        meter.CompleteModelCall(new ChatUsage(InputTokens: 9), responseReceived: false);
        meter.StartModelCall();
        clock.Advance(5);
        meter.CompleteModelCall(null, responseReceived: false);
        meter.Finish("cancelled");
        var metrics = meter.Snapshot();
        Assert.Equal(2, metrics.ModelCalls);
        Assert.Equal(0, metrics.ModelResponses);
        Assert.Equal(1, metrics.CallsWithUsage);
        Assert.Equal(1, metrics.CallsWithoutUsage);
        Assert.Equal(9, metrics.InputTokens);
        Assert.Equal(30, metrics.ModelTimeMs);
        Assert.Equal("cancelled", metrics.Outcome);
    }

    [Fact]
    public void SaturatesNumericAggregatesAtLongMaxValue()
    {
        var meter = new ModelingRunMeter();
        meter.StartModelCall(long.MaxValue, long.MaxValue);
        meter.CompleteModelCall(new ChatUsage(long.MaxValue, long.MaxValue, long.MaxValue, long.MaxValue));
        meter.StartModelCall(20, 30);
        meter.CompleteModelCall(new ChatUsage(1, 2, 3, 4));
        var metrics = meter.Snapshot();
        Assert.Equal(long.MaxValue, metrics.InputTokens);
        Assert.Equal(long.MaxValue, metrics.OutputTokens);
        Assert.Equal(long.MaxValue, metrics.CachedInputTokens);
        Assert.Equal(long.MaxValue, metrics.CacheWriteTokens);
        Assert.Equal(long.MaxValue, metrics.MessageJsonBytes);
        Assert.Equal(long.MaxValue, metrics.ToolSchemaJsonBytes);
    }

    [Theory]
    [InlineData(-1, 0, 0, 0)]
    [InlineData(0, -1, 0, 0)]
    [InlineData(0, 0, -1, 0)]
    [InlineData(0, 0, 0, -1)]
    public void RejectsNegativeUsageAtomically(long input, long output, long cache, long cacheWrite)
    {
        var meter = new ModelingRunMeter();
        meter.StartModelCall();
        var error = Assert.Throws<InvalidOperationException>(() => meter.CompleteModelCall(new ChatUsage(input, output, cache, cacheWrite)));
        Assert.Equal("meter.invalidCount", error.Data["i18nKey"]);
        Assert.Equal(0, meter.Snapshot().ModelResponses);
        Assert.Null(meter.Snapshot().InputTokens);
        meter.CompleteModelCall(new ChatUsage(InputTokens: 2));
        Assert.Equal(2, meter.Snapshot().InputTokens);
    }

    [Fact]
    public void RejectsInvalidCallLifecycleWithoutDoubleCounting()
    {
        var meter = new ModelingRunMeter();
        Assert.Equal("meter.invalidCount", Assert.Throws<InvalidOperationException>(() => meter.StartModelCall(-1)).Data["i18nKey"]);
        Assert.Equal(0, meter.Snapshot().ModelCalls);
        meter.StartModelCall();
        Assert.Equal("meter.callAlreadyActive", Assert.Throws<InvalidOperationException>(() => meter.StartModelCall()).Data["i18nKey"]);
        meter.CompleteModelCall(new ChatUsage(InputTokens: 4));
        Assert.Equal("meter.noActiveCall", Assert.Throws<InvalidOperationException>(() => meter.CompleteModelCall(new ChatUsage(InputTokens: 4))).Data["i18nKey"]);
        Assert.Equal(4, meter.Snapshot().InputTokens);
        meter.Finish("completed");
        Assert.Equal("meter.finished", Assert.Throws<InvalidOperationException>(() => meter.StartModelCall()).Data["i18nKey"]);
    }

    [Fact]
    public void TracksMonotonicWallModelAndFirstTextTimeAndFreezesAtFinish()
    {
        var clock = new ManualClock();
        var meter = new ModelingRunMeter(clock);
        Assert.Null(meter.Snapshot().FirstTextMs);
        clock.Advance(10);
        meter.StartModelCall();
        clock.Advance(20);
        meter.RecordFirstText();
        clock.Advance(15);
        meter.RecordFirstText();
        Assert.Equal(35, meter.Snapshot().ModelTimeMs);
        meter.CompleteModelCall(null);
        clock.Advance(5);
        meter.Finish("completed");
        clock.Advance(500);
        var metrics = meter.Snapshot();
        Assert.Equal(50, metrics.WallTimeMs);
        Assert.Equal(35, metrics.ModelTimeMs);
        Assert.Equal(30, metrics.FirstTextMs);
        Assert.True(metrics.MeteringTimeMs >= 0);
    }

    [Fact]
    public void CountsToolUserApprovalAndReminderEvents()
    {
        var meter = new ModelingRunMeter();
        meter.RecordToolDispatch(); meter.RecordToolDispatch(); meter.RecordToolError();
        meter.RecordUserQuestion(); meter.RecordApproval(true); meter.RecordApproval(false);
        meter.RecordContinuationReminder(); meter.RecordRepairReminder();
        var metrics = meter.Snapshot();
        Assert.Equal(2, metrics.ToolDispatches);
        Assert.Equal(1, metrics.ToolErrors);
        Assert.Equal(1, metrics.UserQuestions);
        Assert.Equal(2, metrics.ApprovalChecks);
        Assert.Equal(1, metrics.DeclinedApprovals);
        Assert.Equal(1, metrics.ContinuationReminders);
        Assert.Equal(1, metrics.RepairReminders);
    }

    [Fact]
    public void FinishClosesInterruptedActiveCallWithoutFabricatingAResponse()
    {
        var clock = new ManualClock();
        var meter = new ModelingRunMeter(clock);
        meter.StartModelCall(); clock.Advance(7); meter.Finish("cancelled");
        meter.Finish("cancelled");
        var metrics = meter.Snapshot();
        Assert.Equal(7, metrics.ModelTimeMs);
        Assert.Equal(0, metrics.ModelResponses);
        Assert.Equal(1, metrics.CallsWithoutUsage);
        Assert.Null(metrics.InputTokens);
    }

    [Fact]
    public void StoresOnlyCountersTimingInfrastructureAndAllowlistedOutcome()
    {
        var meter = new ModelingRunMeter();
        const string secret = "private-prompt-key-sentinel";
        var error = Assert.Throws<InvalidOperationException>(() => meter.Finish(secret));
        Assert.Equal("meter.invalidOutcome", error.Data["i18nKey"]);
        Assert.DoesNotContain(secret, error.ToString());
        foreach (var field in typeof(ModelingRunMeter).GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
        {
            var type = Nullable.GetUnderlyingType(field.FieldType) ?? field.FieldType;
            Assert.True(type.IsPrimitive || type == typeof(string) || type == typeof(TimeProvider) || type == typeof(object), field.Name);
            if (type == typeof(string)) Assert.Equal("running", field.GetValue(meter));
        }
        Assert.DoesNotContain(secret, System.Text.Json.JsonSerializer.Serialize(meter.Snapshot()));
    }

    private sealed class ManualClock : TimeProvider
    {
        private long milliseconds;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => milliseconds;
        public void Advance(long value) => milliseconds += value;
    }
}
