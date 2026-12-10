using System.Text;

namespace SaysAI.Teacher.Application;

/// <summary>Pure structural checks only; does not prove ownership or database referential integrity.</summary>
public static class EvidencePackageValidator
{
    public static IReadOnlyList<EvidenceValidationError> Validate(EvidencePackage? package)
    {
        var errors = new List<EvidenceValidationError>();
        long textBytes = 0;
        bool sizeReported = false;
        void Error(string path, string message) => errors.Add(new(path, "structure", message));
        void StoredText(string? text, string path)
        {
            if (text is null) return;
            if (text.Contains('\0')) Error(path, "Text must not contain NUL characters.");
            try { textBytes += new UTF8Encoding(false, true).GetByteCount(text); }
            catch (EncoderFallbackException) { Error(path, "Text must contain valid Unicode."); }
            if (!sizeReported && textBytes > EvidenceIntakeRules.MaximumJsonBytes)
            {
                sizeReported = true;
                Error("$", "Evidence text exceeds the 10 MiB input limit.");
            }
        }
        void Id(Guid id, string path) { if (id == Guid.Empty) Error(path, "Supply a nonempty UUID."); }
        void Text(string? text, string path, int limit = int.MaxValue)
        {
            StoredText(text, path);
            if (string.IsNullOrWhiteSpace(text) || text.Length > limit)
                Error(path, $"Supply nonblank text of at most {limit} UTF-16 code units.");
        }
        void Points(decimal value, string path)
        {
            if (!AssessmentLimits.IsStoredPoints(value))
                Error(path, "Supply nonnegative points up to 99,999,999.99 with at most two decimal places.");
        }
        if (package is null) { Error("$", "Supply an evidence object."); return errors; }
        if (package.SchemaVersion != 1) Error("$.schemaVersion", "Only schema version 1 is supported.");
        Id(package.ClassSectionId, "$.classSectionId");
        Id(package.AssessmentId, "$.assessmentId");
        if (package.Students is null) { Error("$.students", "Supply an array."); return errors; }
        var students = new HashSet<string>(StringComparer.Ordinal);
        var sessions = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < package.Students.Count; i++)
        {
            string p = $"$.students[{i}]";
            var student = package.Students[i];
            if (student is null) { Error(p, "Supply a student object."); continue; }
            Text(student.ExternalStudentId, p + ".externalStudentId", AssessmentLimits.ExternalIdentifierLength);
            if (student.ExternalStudentId is not null && !students.Add(student.ExternalStudentId))
                Error(p + ".externalStudentId", "Duplicate external student ID.");
            Text(student.DisplayName, p + ".displayName", AssessmentLimits.StudentDisplayNameLength);
            if (student.Session is not { } s) continue;
            p += ".session";
            Text(s.ExternalSessionId, p + ".externalSessionId", AssessmentLimits.ExternalIdentifierLength);
            if (s.ExternalSessionId is not null && !sessions.Add(s.ExternalSessionId))
                Error(p + ".externalSessionId", "Duplicate external session ID.");
            if (s.Status is not (AttemptStatus.InProgress or AttemptStatus.Submitted))
                Error(p + ".status", "A session must be InProgress or Submitted.");
            if (s.StartedAt == default) Error(p + ".startedAt", "Supply a session start timestamp.");
            if (s.Status == AttemptStatus.InProgress && s.SubmittedAt is not null)
                Error(p + ".submittedAt", "InProgress cannot have a submission timestamp.");
            if (s.Status == AttemptStatus.Submitted && (s.SubmittedAt is null || s.SubmittedAt < s.StartedAt))
                Error(p + ".submittedAt", "Submitted requires a timestamp at or after startedAt.");
            if (s.AiSuggestedPoints is { } total) Points(total, p + ".aiSuggestedPoints");
            StoredText(s.AiSummary, p + ".aiSummary");
            if (s.Conversation is null) Error(p + ".conversation", "Supply an array, which may be empty.");
            else
            {
                var positions = new HashSet<int>();
                bool answers = false;
                for (int j = 0; j < s.Conversation.Count; j++)
                {
                    string t = $"{p}.conversation[{j}]";
                    var turn = s.Conversation[j];
                    if (turn is null) { Error(t, "Supply a turn object."); continue; }
                    if (turn.Position <= 0 || !positions.Add(turn.Position)) Error(t + ".position", "Positions must be positive and unique.");
                    if (!Enum.IsDefined(turn.Speaker)) Error(t + ".speaker", "Use Prompt or Student.");
                    Text(turn.Text, t + ".text");
                    answers |= turn.Speaker == TranscriptSpeaker.Student && !string.IsNullOrWhiteSpace(turn.Text);
                }
                if (s.HasSavedAnswers != answers) Error(p + ".hasSavedAnswers", "Must match the presence of nonblank Student turns.");
            }
            if (s.RubricScores is null) Error(p + ".rubricScores", "Supply an array, which may be empty.");
            else
            {
                var criteria = new HashSet<Guid>();
                for (int j = 0; j < s.RubricScores.Count; j++)
                {
                    string r = $"{p}.rubricScores[{j}]";
                    var score = s.RubricScores[j];
                    if (score is null) { Error(r, "Supply a score object."); continue; }
                    Id(score.CriterionId, r + ".criterionId");
                    if (!criteria.Add(score.CriterionId)) Error(r + ".criterionId", "Duplicate criterion reference.");
                    Points(score.SuggestedPoints, r + ".suggestedPoints");
                    StoredText(score.Evidence, r + ".evidence");
                }
            }
        }
        return errors;
    }
}
