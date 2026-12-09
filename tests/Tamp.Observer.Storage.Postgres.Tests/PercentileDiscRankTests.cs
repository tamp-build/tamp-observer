using Tamp.Observer.Storage.Abstractions;
using Tamp.Observer.Storage.Postgres;
using Xunit;

namespace Tamp.Observer.Storage.Postgres.Tests;

/// <summary>
/// TOBS-176: the Postgres tier ranks raw percentiles with <c>percentile_disc</c>, which picks the value at 1-based rank
/// <c>max(1, ceil(fraction * n))</c> in double arithmetic (<c>setup_pct_info</c> in Postgres's orderedsetaggs.c). Every
/// tier promises the integer nearest rank instead (<see cref="NearestRank"/>, TOBS-143). These hold the two to the same
/// rank for the fractions the store passes, so the database's answer is the one NearestRank would give.
/// </summary>
public sealed class PercentileDiscRankTests
{
    // Postgres's discrete rank: the row count as a double times the fraction, rounded up, at least the first row.
    private static long DiscRank(long count, double fraction) => Math.Max(1, (long)Math.Ceiling(count * fraction));

    [Fact]
    public void The_store_reports_p50_p95_and_p99()
    {
        Assert.Equal([50, 95, 99], MartenObservabilityStore.RawPercentiles);
        // The fraction is the double nearest the decimal, the same value the literal would be.
        Assert.Equal(0.5, MartenObservabilityStore.DiscFraction(50));
        Assert.Equal(0.95, MartenObservabilityStore.DiscFraction(95));
        Assert.Equal(0.99, MartenObservabilityStore.DiscFraction(99));
    }

    [Fact]
    public void Percentile_disc_ranks_every_count_up_to_ten_million_as_nearest_rank_does()
    {
        foreach (var percent in MartenObservabilityStore.RawPercentiles)
        {
            var fraction = MartenObservabilityStore.DiscFraction(percent);
            for (long n = 1; n <= 10_000_000; n++)
            {
                if (DiscRank(n, fraction) != NearestRank.Rank(n, percent))
                    Assert.Fail($"p{percent} of {n}: percentile_disc rank {DiscRank(n, fraction)}, nearest rank {NearestRank.Rank(n, percent)}");
            }
        }
    }

    [Theory]
    [InlineData(1_000_000_000L)]
    [InlineData(1_234_567_891L)]
    [InlineData(4_000_000_000L)]
    [InlineData(99_999_999_999L)]
    public void Percentile_disc_ranks_counts_far_beyond_a_window_as_nearest_rank_does(long around)
    {
        foreach (var percent in MartenObservabilityStore.RawPercentiles)
        {
            var fraction = MartenObservabilityStore.DiscFraction(percent);
            for (var n = around - 1000; n <= around + 1000; n++)
                Assert.Equal(NearestRank.Rank(n, percent), DiscRank(n, fraction));
        }
    }

    [Fact]
    public void A_fraction_that_rounds_up_would_not_agree()
    {
        // The guard is not vacuous: 0.07 is stored just above 7/100, and ceil(0.07 * 100) is 8 where the nearest rank
        // is 7. The store's fractions are each at or just below their decimal, which is why they agree.
        Assert.Equal(7, NearestRank.Rank(100, 7));
        Assert.Equal(8, DiscRank(100, 0.07));
    }
}
