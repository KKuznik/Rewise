using Microsoft.Extensions.Options;
using rewise.Sessions;
using Xunit;

namespace rewise.Tests;

// FR-011 selection: places split by WeakQuestionShare, shortages topped up from the other group, weighted draws,
// shuffled order. A fixed clock and a seeded Random keep every case, including the distribution ones, deterministic.
[Trait("Category", "NoDocker")]
public sealed class WeightedSessionQuestionSelectorTests
{
    private const int Seed = 20260930;
    private const int Draws = 2000;
    private static readonly DateTimeOffset Now = new(2026, 9, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Ten_weak_and_ten_mastered_give_seven_weak_and_three_mastered()
    {
        var weak = NewWeak(10);
        var mastered = NewMastered(10);

        var selected = NewSelector().Select([.. weak, .. mastered], 10);

        Assert.Equal(7, CountIn(selected, weak));
        Assert.Equal(3, CountIn(selected, mastered));
    }

    [Fact]
    public void Too_few_weak_questions_are_topped_up_with_mastered_ones()
    {
        var weak = NewWeak(3);
        var mastered = NewMastered(20);

        var selected = NewSelector().Select([.. weak, .. mastered], 10);

        Assert.Equal(3, CountIn(selected, weak));
        Assert.Equal(7, CountIn(selected, mastered));
    }

    [Fact]
    public void Too_few_mastered_questions_are_topped_up_with_weak_ones()
    {
        var weak = NewWeak(20);
        var mastered = NewMastered(1);

        var selected = NewSelector().Select([.. weak, .. mastered], 10);

        Assert.Equal(9, CountIn(selected, weak));
        Assert.Equal(1, CountIn(selected, mastered));
    }

    [Fact]
    public void A_weak_share_of_zero_takes_only_mastered_questions()
    {
        var mastered = NewMastered(10);

        var selected = NewSelector(weakShare: 0).Select([.. NewWeak(10), .. mastered], 10);

        Assert.Equal(10, CountIn(selected, mastered));
    }

    [Fact]
    public void A_weak_share_of_one_takes_only_weak_questions()
    {
        var weak = NewWeak(10);

        var selected = NewSelector(weakShare: 1).Select([.. weak, .. NewMastered(10)], 10);

        Assert.Equal(10, CountIn(selected, weak));
    }

    [Fact]
    public void Half_a_place_rounds_to_the_weak_group()
    {
        // 5 * 0.7 = 3.5, rounded away from zero: 4 weak, 1 mastered.
        var weak = NewWeak(10);

        var selected = NewSelector().Select([.. weak, .. NewMastered(10)], 5);

        Assert.Equal(4, CountIn(selected, weak));
    }

    [Fact]
    public void Returns_count_distinct_ids_from_the_candidates()
    {
        List<SessionCandidate> candidates = [.. NewWeak(8), .. NewMastered(7)];

        var selected = NewSelector().Select(candidates, 10);

        Assert.Equal(10, selected.Count);
        Assert.Equal(10, selected.Distinct().Count());
        Assert.Equal(10, CountIn(selected, candidates));
    }

    [Fact]
    public void Count_equal_to_the_candidates_returns_all_of_them()
    {
        List<SessionCandidate> candidates = [.. NewWeak(4), .. NewMastered(6)];

        var selected = NewSelector().Select(candidates, 10);

        Assert.Equal(candidates.Select(c => c.QuestionId).OrderBy(id => id), selected.OrderBy(id => id));
    }

    [Fact]
    public void Count_above_the_candidates_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NewSelector().Select(NewWeak(4), 5));
    }

    [Fact]
    public void A_negative_count_throws()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => NewSelector().Select(NewWeak(4), -1));
    }

    [Fact]
    public void The_candidates_passed_in_are_not_modified()
    {
        List<SessionCandidate> candidates = [.. NewWeak(10), .. NewMastered(10)];
        var before = candidates.ToList();

        NewSelector().Select(candidates, 10);

        Assert.Equal(before, candidates);
    }

    [Fact]
    public void A_heavier_weak_question_is_drawn_more_often()
    {
        // One weak place (1 * 0.7 rounds to 1), two weak candidates: 1.1 * (1 + 30/7) = 5.8 against 0.6.
        var heavy = new SessionCandidate(Guid.NewGuid(), 2, 2, Now.AddDays(-30), true);
        var light = new SessionCandidate(Guid.NewGuid(), 0, 0, null, false);
        var selector = NewSelector();

        var heavyWins = Enumerable.Range(0, Draws).Count(_ => selector.Select([heavy, light], 1)[0] == heavy.QuestionId);

        Assert.True(heavyWins > (Draws - heavyWins) * 3, $"heavy drawn {heavyWins} of {Draws} times");
    }

    [Fact]
    public void A_mastered_question_answered_long_ago_is_drawn_more_often()
    {
        // Share 0: one mastered place, two mastered candidates: 1 + 30/7 = 5.3 against 1.
        var old = new SessionCandidate(Guid.NewGuid(), 3, 0, Now.AddDays(-30), false);
        var fresh = new SessionCandidate(Guid.NewGuid(), 3, 0, Now, false);
        var selector = NewSelector(weakShare: 0);

        var oldWins = Enumerable.Range(0, Draws).Count(_ => selector.Select([old, fresh], 1)[0] == old.QuestionId);

        Assert.True(oldWins > (Draws - oldWins) * 2, $"old drawn {oldWins} of {Draws} times");
    }

    [Fact]
    public void Mastered_questions_do_not_always_come_last()
    {
        var mastered = NewMastered(10);
        List<SessionCandidate> candidates = [.. NewWeak(10), .. mastered];
        var selector = NewSelector();

        var masteredFirst = Enumerable.Range(0, 200)
            .Count(_ => CountIn([selector.Select(candidates, 10)[0]], mastered) == 1);

        Assert.True(masteredFirst > 0);
    }

    [Fact]
    public void Candidates_without_history_are_drawn_uniformly()
    {
        // Candidates with no counted history (e.g. a library right after its first tests): all weak, all weighing 0.6. 10 of 20 per draw, so each is expected Draws / 2 times.
        var candidates = NewWeak(20);
        var selector = NewSelector();
        var hits = candidates.ToDictionary(c => c.QuestionId, _ => 0);

        for (var i = 0; i < Draws; i++)
        {
            foreach (var id in selector.Select(candidates, 10))
            {
                hits[id]++;
            }
        }

        Assert.All(hits.Values, count => Assert.InRange(count, Draws / 2 - 150, Draws / 2 + 150));
    }

    private static WeightedSessionQuestionSelector NewSelector(double weakShare = 0.7) =>
        new(
            Options.Create(new CrossLibrarySessionOptions { QuestionCount = 10, WeakQuestionShare = weakShare }),
            new FixedTimeProvider(Now),
            new Random(Seed));

    private static int CountIn(IEnumerable<Guid> selected, IEnumerable<SessionCandidate> group)
    {
        var ids = group.Select(c => c.QuestionId).ToHashSet();
        return selected.Count(ids.Contains);
    }

    // No counted answers: weak.
    private static List<SessionCandidate> NewWeak(int size) =>
        Enumerable.Range(0, size).Select(_ => new SessionCandidate(Guid.NewGuid(), 0, 0, null, false)).ToList();

    // Only correct answers, a day ago: mastered.
    private static List<SessionCandidate> NewMastered(int size) =>
        Enumerable.Range(0, size)
            .Select(_ => new SessionCandidate(Guid.NewGuid(), 3, 0, Now.AddDays(-1), false))
            .ToList();

    private sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
