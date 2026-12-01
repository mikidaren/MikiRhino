using System.Diagnostics;
using MikiRhino.Agent.Localization;
using MikiRhino.Providers.Contracts;

namespace MikiRhino.Agent.Metering;

/// <summary>Per-run counters and monotonic timing. Provider usage is recorded once per call.</summary>
public sealed class ModelingRunMeter
{
    private readonly object _sync = new();
    private readonly TimeProvider _clock;
    private readonly long _startedAt;
    private long? _finishedAt;
    private long? _callStartedAt;
    private long _modelCalls, _modelResponses, _callsWithUsage, _callsWithCacheUsage;
    private long? _inputTokens, _outputTokens, _cachedInputTokens, _cacheWriteTokens, _firstTextMs;
    private long _messageJsonBytes, _toolSchemaJsonBytes, _modelTimeMs, _meteringTicks;
    private long _toolDispatches, _toolErrors, _userQuestions, _approvalChecks, _declinedApprovals;
    private long _continuationReminders, _repairReminders;
    private string _outcome = "running";

    public ModelingRunMeter(TimeProvider? clock = null)
    {
        _clock = clock ?? TimeProvider.System;
        _startedAt = _clock.GetTimestamp();
    }

    public void StartModelCall(long messageJsonBytes = 0, long toolSchemaJsonBytes = 0) => Update(() =>
    {
        ValidateCount(messageJsonBytes);
        ValidateCount(toolSchemaJsonBytes);
        if (_callStartedAt.HasValue) throw AgentI18n.Error("meter.callAlreadyActive");
        _callStartedAt = _clock.GetTimestamp();
        _modelCalls = Add(_modelCalls, 1);
        _messageJsonBytes = Add(_messageJsonBytes, messageJsonBytes);
        _toolSchemaJsonBytes = Add(_toolSchemaJsonBytes, toolSchemaJsonBytes);
    });

    public void RecordFirstText() => Update(() =>
    {
        if (!_callStartedAt.HasValue) throw AgentI18n.Error("meter.noActiveCall");
        _firstTextMs ??= ElapsedMilliseconds(_startedAt, _clock.GetTimestamp());
    });

    /// <summary>Usage is the final merged cumulative snapshot, including observed partial usage on failure.</summary>
    public void CompleteModelCall(ChatUsage? usage, bool responseReceived = true) => Update(() =>
    {
        if (!_callStartedAt.HasValue) throw AgentI18n.Error("meter.noActiveCall");
        ValidateCount(usage?.InputTokens);
        ValidateCount(usage?.OutputTokens);
        ValidateCount(usage?.CachedInputTokens);
        ValidateCount(usage?.CacheWriteTokens);
        EndCallTiming();
        if (responseReceived) _modelResponses = Add(_modelResponses, 1);
        if (usage is null) return;
        var observed = usage.InputTokens.HasValue || usage.OutputTokens.HasValue ||
            usage.CachedInputTokens.HasValue || usage.CacheWriteTokens.HasValue;
        if (observed) _callsWithUsage = Add(_callsWithUsage, 1);
        if (usage.CachedInputTokens.HasValue || usage.CacheWriteTokens.HasValue)
            _callsWithCacheUsage = Add(_callsWithCacheUsage, 1);
        _inputTokens = AddObserved(_inputTokens, usage.InputTokens);
        _outputTokens = AddObserved(_outputTokens, usage.OutputTokens);
        _cachedInputTokens = AddObserved(_cachedInputTokens, usage.CachedInputTokens);
        _cacheWriteTokens = AddObserved(_cacheWriteTokens, usage.CacheWriteTokens);
    });

    public void RecordToolDispatch() => Update(() => _toolDispatches = Add(_toolDispatches, 1));
    public void RecordToolError() => Update(() => _toolErrors = Add(_toolErrors, 1));
    public void RecordUserQuestion() => Update(() => _userQuestions = Add(_userQuestions, 1));
    public void RecordApproval(bool approved) => Update(() =>
    {
        _approvalChecks = Add(_approvalChecks, 1);
        if (!approved) _declinedApprovals = Add(_declinedApprovals, 1);
    });
    public void RecordContinuationReminder() => Update(() => _continuationReminders = Add(_continuationReminders, 1));
    public void RecordRepairReminder() => Update(() => _repairReminders = Add(_repairReminders, 1));

    public void Finish(string outcome)
    {
        if (outcome is not ("completed" or "cancelled" or "failed" or "declined" or "limitReached" or "awaitingApproval" or "idle"))
            throw AgentI18n.Error("meter.invalidOutcome");
        var meteringStarted = Stopwatch.GetTimestamp();
        lock (_sync)
        {
            try
            {
                if (_finishedAt.HasValue) return;
                EndCallTiming();
                _finishedAt = _clock.GetTimestamp();
                _outcome = outcome;
            }
            finally { RecordMeteringTime(meteringStarted); }
        }
    }

    public ModelingRunMetrics Snapshot()
    {
        lock (_sync)
        {
            var now = _finishedAt ?? _clock.GetTimestamp();
            var activeModelMs = _callStartedAt.HasValue ? ElapsedMilliseconds(_callStartedAt.Value, now) : 0;
            return new ModelingRunMetrics(
                _modelCalls, _modelResponses, _callsWithUsage, _modelCalls - _callsWithUsage, _callsWithCacheUsage,
                _inputTokens, _outputTokens, _cachedInputTokens, _cacheWriteTokens,
                _messageJsonBytes, _toolSchemaJsonBytes, ElapsedMilliseconds(_startedAt, now),
                Add(_modelTimeMs, activeModelMs), ToMilliseconds(_meteringTicks, Stopwatch.Frequency), _firstTextMs,
                _toolDispatches, _toolErrors, _userQuestions, _approvalChecks, _declinedApprovals,
                _continuationReminders, _repairReminders, _outcome);
        }
    }

    private void Update(Action action)
    {
        var meteringStarted = Stopwatch.GetTimestamp();
        lock (_sync)
        {
            try
            {
                if (_finishedAt.HasValue) throw AgentI18n.Error("meter.finished");
                action();
            }
            finally { RecordMeteringTime(meteringStarted); }
        }
    }

    private void EndCallTiming()
    {
        if (!_callStartedAt.HasValue) return;
        _modelTimeMs = Add(_modelTimeMs, ElapsedMilliseconds(_callStartedAt.Value, _clock.GetTimestamp()));
        _callStartedAt = null;
    }

    private void RecordMeteringTime(long started) =>
        _meteringTicks = Add(_meteringTicks, Math.Max(0, Stopwatch.GetTimestamp() - started));

    private long ElapsedMilliseconds(long started, long ended) =>
        ToMilliseconds(Math.Max(0m, (decimal)ended - started), _clock.TimestampFrequency);

    private static long ToMilliseconds(decimal ticks, long frequency)
    {
        var milliseconds = ticks * 1000m / frequency;
        return milliseconds >= long.MaxValue ? long.MaxValue : (long)milliseconds;
    }

    private static long Add(long current, long next) => long.MaxValue - current < next ? long.MaxValue : current + next;
    private static long? AddObserved(long? current, long? next) => next.HasValue ? Add(current ?? 0, next.Value) : current;
    private static void ValidateCount(long? value)
    {
        if (value < 0) throw AgentI18n.Error("meter.invalidCount");
    }
}
