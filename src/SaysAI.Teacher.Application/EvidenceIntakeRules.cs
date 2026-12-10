namespace SaysAI.Teacher.Application;

public enum EvidenceSessionChange { Unchanged, Forward, Conflict }

/// <summary>Pure intake policy. Database ownership, references and score ceilings remain service checks.</summary>
public static class EvidenceIntakeRules
{
    public const int MaximumJsonBytes = 10_485_760;

    public static IReadOnlyList<EvidenceValidationError> Validate(EvidencePackage? package)
    {
        var errors = EvidencePackageValidator.Validate(package).ToList();
        if (errors.Count != 0) return errors;
        if (!EvidencePackageParser.FitsEncodedLimit(package!))
            errors.Add(new("$", "size", "Canonical typed-package JSON must not exceed 10,485,760 UTF-8 bytes."));
        for (int i = 0; i < package!.Students.Count; i++)
        {
            var s = package.Students[i].Session;
            if (s?.Status == AttemptStatus.Submitted && !s.HasSavedAnswers)
                errors.Add(new($"$.students[{i}].session.hasSavedAnswers", "completion", "Submitted intake requires saved Student answer evidence."));
        }
        return errors;
    }

    public static DateTimeOffset NormalizeTimestamp(DateTimeOffset value) => new(value.UtcTicks - value.UtcTicks % 10, TimeSpan.Zero);

    public static EvidenceSession Normalize(EvidenceSession value) => value with
    {
        StartedAt = NormalizeTimestamp(value.StartedAt),
        SubmittedAt = value.SubmittedAt is { } at ? NormalizeTimestamp(at) : null,
        Conversation = value.Conversation.OrderBy(t => t.Position).ToArray(),
        RubricScores = value.RubricScores.OrderBy(s => s.CriterionId).ToArray()
    };

    public static EvidencePackage Snapshot(EvidencePackage value) => value with
    {
        Students = value.Students.Select(s => s with { Session = s.Session is { } session ? Normalize(session) : null }).ToArray()
    };

    // Both snapshots must be structurally valid; sorting/precision normalization makes wire order irrelevant.
    public static EvidenceSessionChange Compare(EvidenceSession persisted, EvidenceSession incoming)
    {
        var old = Normalize(persisted);
        var next = Normalize(incoming);
        bool same = old.ExternalSessionId == next.ExternalSessionId && old.Status == next.Status &&
            old.HasSavedAnswers == next.HasSavedAnswers && old.StartedAt == next.StartedAt && old.SubmittedAt == next.SubmittedAt &&
            old.AiSummary == next.AiSummary && old.AiSuggestedPoints == next.AiSuggestedPoints &&
            old.Conversation.SequenceEqual(next.Conversation) && old.RubricScores.SequenceEqual(next.RubricScores);
        if (same) return EvidenceSessionChange.Unchanged;
        if (old.Status != AttemptStatus.InProgress || next.Status is not (AttemptStatus.InProgress or AttemptStatus.Submitted) ||
            old.ExternalSessionId != next.ExternalSessionId || old.StartedAt != next.StartedAt ||
            (old.HasSavedAnswers && !next.HasSavedAnswers) ||
            (old.AiSummary is not null && old.AiSummary != next.AiSummary) ||
            (old.AiSuggestedPoints is not null && old.AiSuggestedPoints != next.AiSuggestedPoints))
            return EvidenceSessionChange.Conflict;
        var turns = next.Conversation.ToDictionary(t => t.Position);
        if (old.Conversation.Any(t => !turns.TryGetValue(t.Position, out var found) || t != found)) return EvidenceSessionChange.Conflict;
        int lastPosition = old.Conversation.Count == 0 ? 0 : old.Conversation[^1].Position;
        var oldPositions = old.Conversation.Select(t => t.Position).ToHashSet();
        if (next.Conversation.Any(t => !oldPositions.Contains(t.Position) && t.Position <= lastPosition)) return EvidenceSessionChange.Conflict;
        var scores = next.RubricScores.ToDictionary(s => s.CriterionId);
        if (old.RubricScores.Any(s => !scores.TryGetValue(s.CriterionId, out var found) || s.SuggestedPoints != found.SuggestedPoints ||
            (s.Evidence is not null && s.Evidence != found.Evidence))) return EvidenceSessionChange.Conflict;
        return EvidenceSessionChange.Forward;
    }
}
