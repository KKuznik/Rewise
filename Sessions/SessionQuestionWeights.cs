namespace rewise.Sessions;

// FR-011 classification and weights of one candidate. Public and static, so every decision of the rule is testable
// without drawing anything. Only the weak share is configurable (CrossLibrarySessionOptions); these constants are not.
public static class SessionQuestionWeights
{
    // An error rate at or above this makes a question weak (inclusive: 2 errors in 4 answers is weak).
    public const double WeakErrorRateThreshold = 0.5;

    // The error rate assumed for a question without counted answers.
    public const double NoHistoryErrorRate = 0.5;

    // Added to the error rate, so a weak question with a low rate still has a positive weight.
    public const double ErrorRateOffset = 0.1;

    // Time since the last counted answer stops growing the weight after this many days.
    public const double MaxAgeDays = 30;

    // Each this many days since the last counted answer add 1 to the time factor.
    public const double AgeScaleDays = 7;

    // Weak: no counted answers, or the last counted answer was wrong, or the error rate is at or above the threshold.
    public static bool IsWeak(SessionCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        return candidate.CountedAnswers == 0
            || candidate.LastAnswerIncorrect
            || ErrorRate(candidate) >= WeakErrorRateThreshold;
    }

    // Weak: (error rate + offset) × time factor; without history the rate is NoHistoryErrorRate and the factor 1.
    // Mastered: the time factor alone. Every weight is > 0, so no question ever drops out of rotation.
    public static double Weight(SessionCandidate candidate, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(candidate);

        if (candidate.CountedAnswers == 0 || candidate.LastAnsweredAt is not { } lastAnsweredAt)
        {
            return NoHistoryErrorRate + ErrorRateOffset;
        }

        var timeFactor = TimeFactor(lastAnsweredAt, now);
        return IsWeak(candidate)
            ? (ErrorRate(candidate) + ErrorRateOffset) * timeFactor
            : timeFactor;
    }

    private static double ErrorRate(SessionCandidate candidate) =>
        candidate.CountedAnswers == 0
            ? NoHistoryErrorRate
            : (double)candidate.CountedIncorrect / candidate.CountedAnswers;

    // 1 + min(d, MaxAgeDays) / AgeScaleDays, with d in fractional days clamped at 0: an answer "from the future"
    // (clock skew) counts as just answered instead of lowering the weight.
    private static double TimeFactor(DateTimeOffset lastAnsweredAt, DateTimeOffset now)
    {
        var days = Math.Clamp((now - lastAnsweredAt).TotalDays, 0, MaxAgeDays);
        return 1 + days / AgeScaleDays;
    }
}
