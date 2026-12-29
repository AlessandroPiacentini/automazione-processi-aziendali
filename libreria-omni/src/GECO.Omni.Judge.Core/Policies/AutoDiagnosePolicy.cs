using System.Collections.Concurrent;
using GECO.Omni.Judge;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Judge.Core.Policies;

/// <summary>
/// Decide <see cref="PolicyAction.Diagnose"/> quando il verdetto è <see cref="VerdictOutcome.Fail"/>
/// e la severità massima tra i finding è almeno <see cref="AutoDiagnosePolicyOptions.MinSeverity"/>.
/// Rate-limited per tenant (<see cref="AutoDiagnosePolicyOptions.MaxDiagnosesPerHour"/>, finestra
/// scorrevole di un'ora, stato in-memory non persistito — le diagnosi costano, stesso principio
/// del soft-quota di Judge.Governance): oltre il limite, la policy non decide nulla (nessun
/// <see cref="PolicyDecision"/>), non un'azione diversa.
/// </summary>
public sealed class AutoDiagnosePolicy(IOptions<JudgeCoreOptions> options, TimeProvider? time = null) : IJudgePolicy
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;

    private readonly ConcurrentDictionary<string, ConcurrentQueue<DateTimeOffset>> _recentDiagnoses = new();

    /// <inheritdoc/>
    public int Order => 150;

    /// <inheritdoc/>
    public Task<PolicyDecision?> EvaluateAsync(Verdict verdict, CancellationToken ct = default)
    {
        if (verdict.Outcome != VerdictOutcome.Fail)
            return Task.FromResult<PolicyDecision?>(null);

        var opts = options.Value.Policies.AutoDiagnose;
        var maxSeverity = verdict.Findings.Count == 0
            ? EvidenceSeverity.Info
            : verdict.Findings.Max(f => f.Severity);

        if (maxSeverity < opts.MinSeverity)
            return Task.FromResult<PolicyDecision?>(null);

        if (!TryReserveSlot(verdict.TenantId, opts.MaxDiagnosesPerHour))
            return Task.FromResult<PolicyDecision?>(null);

        return Task.FromResult<PolicyDecision?>(new PolicyDecision(
            PolicyAction.Diagnose,
            $"Verdetto Fail con severità massima {maxSeverity} (soglia: {opts.MinSeverity})."));
    }

    private bool TryReserveSlot(string tenantId, int maxPerHour)
    {
        var now = _time.GetUtcNow();
        var window = _recentDiagnoses.GetOrAdd(tenantId, static _ => new ConcurrentQueue<DateTimeOffset>());

        while (window.TryPeek(out var oldest) && now - oldest > TimeSpan.FromHours(1))
            window.TryDequeue(out _);

        if (window.Count >= maxPerHour)
            return false;

        window.Enqueue(now);
        return true;
    }
}
