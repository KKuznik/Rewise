using rewise.Sessions;
using Xunit;

namespace rewise.Tests;

// FR-011 classification and weights: every decision of the rule as a named case, no drawing involved.
[Trait("Category", "NoDocker")]
public sealed class SessionQuestionWeightsTests
{
    private const int Precision = 10;
    private static readonly DateTimeOffset Now = new(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void No_counted_answers_is_weak_with_weight_0_6_regardless_of_time()
    {
        var candidate = new SessionCandidate(Guid.NewGuid(), 0, 0, null, false);

        Assert.True(SessionQuestionWeights.IsWeak(candidate));
        Assert.Equal(0.6, SessionQuestionWeights.Weight(candidate, Now), Precision);
        Assert.Equal(0.6, SessionQuestionWeights.Weight(candidate, Now.AddDays(100)), Precision);
    }

    [Fact]
    public void A_wrong_last_counted_answer_is_weak()
    {
        // 1 error in 5 (20%) would be mastered by the rate alone; the wrong last answer decides.
        var candidate = Answered(answers: 5, incorrect: 1, daysAgo: 1, lastIncorrect: true);

        Assert.True(SessionQuestionWeights.IsWeak(candidate));
    }

    [Fact]
    public void An_error_rate_of_exactly_half_with_a_correct_last_answer_is_weak()
    {
        var candidate = Answered(answers: 4, incorrect: 2, daysAgo: 1, lastIncorrect: false);

        Assert.True(SessionQuestionWeights.IsWeak(candidate));
    }

    [Fact]
    public void One_error_then_three_correct_answers_is_mastered()
    {
        var candidate = Answered(answers: 4, incorrect: 1, daysAgo: 1, lastIncorrect: false);

        Assert.False(SessionQuestionWeights.IsWeak(candidate));
    }

    [Fact]
    public void Only_correct_answers_is_mastered()
    {
        var candidate = Answered(answers: 3, incorrect: 0, daysAgo: 1, lastIncorrect: false);

        Assert.False(SessionQuestionWeights.IsWeak(candidate));
    }

    [Fact]
    public void Weights_follow_the_formula()
    {
        // Weak: (0.5 + 0.1) * (1 + 14/7) = 1.8. Mastered: 1 + 7/7 = 2.
        Assert.Equal(1.8, SessionQuestionWeights.Weight(Answered(2, 1, 14, lastIncorrect: true), Now), Precision);
        Assert.Equal(2.0, SessionQuestionWeights.Weight(Answered(3, 0, 7, lastIncorrect: false), Now), Precision);
    }

    [Fact]
    public void A_higher_error_rate_at_the_same_age_weighs_more()
    {
        var lower = Answered(answers: 4, incorrect: 1, daysAgo: 5, lastIncorrect: true);
        var higher = Answered(answers: 4, incorrect: 3, daysAgo: 5, lastIncorrect: true);

        Assert.True(SessionQuestionWeights.Weight(higher, Now) > SessionQuestionWeights.Weight(lower, Now));
    }

    [Fact]
    public void An_older_last_answer_weighs_more_for_weak_questions()
    {
        var fresh = Answered(answers: 4, incorrect: 2, daysAgo: 1, lastIncorrect: true);
        var old = Answered(answers: 4, incorrect: 2, daysAgo: 10, lastIncorrect: true);

        Assert.True(SessionQuestionWeights.Weight(old, Now) > SessionQuestionWeights.Weight(fresh, Now));
    }

    [Fact]
    public void An_older_last_answer_weighs_more_for_mastered_questions()
    {
        var fresh = Answered(answers: 3, incorrect: 0, daysAgo: 1, lastIncorrect: false);
        var old = Answered(answers: 3, incorrect: 0, daysAgo: 10, lastIncorrect: false);

        Assert.True(SessionQuestionWeights.Weight(old, Now) > SessionQuestionWeights.Weight(fresh, Now));
    }

    [Fact]
    public void Age_stops_counting_after_30_days()
    {
        Assert.Equal(
            SessionQuestionWeights.Weight(Answered(4, 2, 30, lastIncorrect: true), Now),
            SessionQuestionWeights.Weight(Answered(4, 2, 90, lastIncorrect: true), Now),
            Precision);
        Assert.Equal(
            SessionQuestionWeights.Weight(Answered(3, 0, 30, lastIncorrect: false), Now),
            SessionQuestionWeights.Weight(Answered(3, 0, 90, lastIncorrect: false), Now),
            Precision);
    }

    [Fact]
    public void An_answer_from_the_future_weighs_like_one_given_now()
    {
        Assert.Equal(
            SessionQuestionWeights.Weight(Answered(4, 2, 0, lastIncorrect: true), Now),
            SessionQuestionWeights.Weight(Answered(4, 2, -5, lastIncorrect: true), Now),
            Precision);
        Assert.Equal(
            SessionQuestionWeights.Weight(Answered(3, 0, 0, lastIncorrect: false), Now),
            SessionQuestionWeights.Weight(Answered(3, 0, -5, lastIncorrect: false), Now),
            Precision);
    }

    private static SessionCandidate Answered(int answers, int incorrect, double daysAgo, bool lastIncorrect) =>
        new(Guid.NewGuid(), answers, incorrect, Now.AddDays(-daysAgo), lastIncorrect);
}
