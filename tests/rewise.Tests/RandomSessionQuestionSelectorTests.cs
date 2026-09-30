using rewise.Sessions;
using Xunit;

namespace rewise.Tests;

// S-05 selection: `count` distinct questions from the pool, in random order; the threshold is the caller's job.
public sealed class RandomSessionQuestionSelectorTests
{
    private readonly RandomSessionQuestionSelector _selector = new();

    [Fact]
    public async Task Returns_count_distinct_ids_from_the_pool()
    {
        var pool = NewPool(15);

        var selected = await _selector.SelectAsync(pool, 10, CancellationToken.None);

        Assert.Equal(10, selected.Count);
        Assert.Equal(10, selected.Distinct().Count());
        Assert.All(selected, id => Assert.Contains(id, pool));
    }

    [Fact]
    public async Task Count_equal_to_the_pool_returns_a_permutation_of_the_pool()
    {
        var pool = NewPool(10);

        var selected = await _selector.SelectAsync(pool, 10, CancellationToken.None);

        Assert.Equal(pool.OrderBy(id => id), selected.OrderBy(id => id));
    }

    [Fact]
    public async Task Count_above_the_pool_throws()
    {
        var pool = NewPool(4);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => _selector.SelectAsync(pool, 5, CancellationToken.None));
    }

    [Fact]
    public async Task The_pool_passed_in_is_not_reordered()
    {
        var pool = NewPool(10);
        var before = pool.ToList();

        await _selector.SelectAsync(pool, 10, CancellationToken.None);

        Assert.Equal(before, pool);
    }

    private static List<Guid> NewPool(int size) => Enumerable.Range(0, size).Select(_ => Guid.NewGuid()).ToList();
}
