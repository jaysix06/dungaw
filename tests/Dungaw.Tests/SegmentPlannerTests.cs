using Dungaw.Transfers;

namespace Dungaw.Tests;

public class SegmentPlannerTests
{
    const long KiB = 1024, MiB = 1024 * 1024;
    static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact]
    public void Splitting_halves_the_largest_piece_on_a_4_KiB_boundary()
    {
        long size = 10 * MiB + 123;
        var planner = new SegmentPlanner(size, firstOwner: 0);
        var first = planner.Segments[0];
        var upper = planner.Next(1, null, S(0))!;
        long expected = size / 2 / 4096 * 4096;
        Assert.Equal(expected, upper.Start);
        Assert.Equal(size, upper.End);
        Assert.Equal(expected, first.End);
        Assert.Equal(1, upper.Owner);

        // The next split goes to the larger of the two halves.
        var third = planner.Next(2, null, S(0))!;
        Assert.Equal(0, third.Start % 4096);
        Assert.True(third.Start > upper.Start);
        Assert.Equal(size, third.End);
    }

    [Fact]
    public void A_split_never_cuts_into_claimed_bytes()
    {
        var planner = new SegmentPlanner(4 * MiB, firstOwner: 0);
        var first = planner.Next(0, null, S(0))!;
        var claim = planner.Claim(first, 0, (int)(3 * MiB), S(0));
        Assert.Equal(0, claim.At);
        Assert.Equal(3 * MiB, claim.Count);
        // Only 1 MiB is left unclaimed: halves of 512 KiB each.
        var upper = planner.Next(1, null, S(0))!;
        Assert.True(upper.Start >= first.Claimed);
        Assert.Equal(first.End, upper.Start);
        planner.Commit(first, claim.Count);
        Assert.Equal(3 * MiB, first.Written);
    }

    [Fact]
    public void Claiming_past_a_moved_end_gives_fewer_bytes()
    {
        var planner = new SegmentPlanner(4 * MiB, firstOwner: 0);
        var first = planner.Next(0, null, S(0))!;
        var upper = planner.Next(1, null, S(0))!;
        planner.Claim(first, 0, (int)(upper.Start - 100), S(0));
        var claim = planner.Claim(first, 0, 256 * (int)KiB, S(0));
        Assert.Equal(upper.Start - 100, claim.At);
        Assert.Equal(100, claim.Count);
        Assert.False(claim.Lost);
        Assert.Equal(0, planner.Claim(first, 0, 10, S(0)).Count);
    }

    [Fact]
    public void No_split_below_64_KiB()
    {
        var small = new SegmentPlanner(128 * KiB - 1, firstOwner: 0);
        Assert.Null(small.Next(1, null, S(0)));

        var justEnough = new SegmentPlanner(128 * KiB, firstOwner: 0);
        var upper = justEnough.Next(1, null, S(0))!;
        Assert.Equal(64 * KiB, upper.Start);
        Assert.Null(justEnough.Next(2, null, S(0)));
    }

    [Fact]
    public void A_connection_gets_its_own_piece_back_then_an_unowned_one()
    {
        var planner = new SegmentPlanner(4 * MiB, firstOwner: 0);
        var mine = planner.Next(1, null, S(0))!;
        planner.Claim(mine, 1, 1000, S(0));
        planner.Commit(mine, 1000);
        planner.Abandon(1);
        var again = planner.Next(1, null, S(0))!;
        Assert.Same(mine, again);
        Assert.Equal(mine.Written, mine.Claimed);

        planner.Release(1);
        Assert.Null(mine.Owner);
        Assert.Same(mine, planner.Next(2, null, S(0)));
    }

    [Fact]
    public void Spreading_gives_equal_parts_and_the_probe_keeps_the_first()
    {
        long size = 10 * MiB;
        var planner = new SegmentPlanner(size, firstOwner: 0);
        planner.Spread(4);
        Assert.Equal(4, planner.Segments.Count);
        Assert.Equal(0, planner.Segments[0].Owner);
        Assert.All(planner.Segments.Skip(1), s => Assert.Null(s.Owner));
        Assert.All(planner.Segments.Skip(1), s => Assert.Equal(0, s.Start % 4096));
        Assert.All(planner.Segments, s => Assert.InRange(s.End - s.Start, size / 4 - 4096, size / 4 + 4096));
        Assert.Equal(size, planner.Segments[^1].End);

        // The others take the open parts, the one after what they finished first.
        var second = planner.Next(1, null, S(0))!;
        Assert.Same(planner.Segments[1], second);
        Assert.Same(planner.Segments[3], planner.Next(2, planner.Segments[3].Start, S(0)));
    }

    [Fact]
    public void Spreading_on_resume_shares_by_what_is_left_and_never_below_64_KiB()
    {
        // 6 MiB left in the first piece, 2 MiB in the second: three parts and one.
        var planner = SegmentPlanner.Resume([new(0, 2 * MiB, 8 * MiB), new(8 * MiB, 8 * MiB, 10 * MiB)], 10 * MiB);
        planner.Spread(4);
        Assert.Equal(4, planner.Segments.Count);
        Assert.Equal(2 * MiB, planner.Segments[0].Written);
        Assert.All(planner.Segments, s => Assert.InRange(s.End - s.Written, 2 * MiB - 4096, 2 * MiB + 4096));

        var tiny = new SegmentPlanner(100 * KiB, firstOwner: 0);
        tiny.Spread(8);
        Assert.Single(tiny.Segments);
    }

    [Fact]
    public void A_piece_its_connection_finishes_soon_is_not_split()
    {
        SegmentPlanner Planner(TimeSpan grace)
        {
            var p = new SegmentPlanner(4 * MiB, firstOwner: 0) { Grace = grace };
            var s = p.Next(0, null, S(0))!;
            // 1 MiB a second, with 3 MiB left: three seconds to go.
            p.Claim(s, 0, (int)(512 * KiB), S(0));
            p.Claim(s, 0, (int)(512 * KiB), S(1));
            return p;
        }
        Assert.NotNull(Planner(S(1)).Next(1, null, S(1)));
        Assert.Null(Planner(S(2)).Next(1, null, S(1)));
    }

    [Fact]
    public void A_silent_connection_is_stalled_only_while_others_receive()
    {
        var planner = new SegmentPlanner(8 * MiB, firstOwner: 0) { StallAfter = S(2) };
        planner.Spread(2);
        var mine = planner.Next(0, null, S(0))!;
        var theirs = planner.Next(1, null, S(0))!;
        planner.Claim(mine, 0, 1000, S(0.1));
        Assert.False(planner.Stalled(0, S(3)));   // nobody else received: the line may be down
        for (double t = 0.2; t <= 3; t += 0.2) planner.Claim(theirs, 1, 1000, S(t));
        Assert.False(planner.Stalled(0, S(1)));   // not silent long enough
        Assert.True(planner.Stalled(0, S(3)));
        Assert.False(planner.Stalled(0, S(3.1))); // one reconnect each half stall time
    }

    [Fact]
    public void A_steady_but_slow_connection_is_not_stalled()
    {
        var planner = new SegmentPlanner(8 * MiB, firstOwner: 0) { StallAfter = S(2) };
        planner.Spread(2);
        var slow = planner.Next(0, null, S(0))!;
        var fast = planner.Next(1, null, S(0))!;
        // A byte every 1.5 s; quiet for 2.5 s is under four of its pauses.
        for (double t = 0; t <= 6; t += 1.5) planner.Claim(slow, 0, 1000, S(t));
        for (double t = 0; t <= 8.5; t += 0.1) planner.Claim(fast, 1, 1000, S(t));
        Assert.False(planner.Stalled(0, S(8.5)));
    }

    [Fact]
    public void A_free_connection_takes_over_what_a_stalled_one_has_not_received()
    {
        var planner = new SegmentPlanner(8 * MiB, firstOwner: 0) { StallAfter = S(2) };
        planner.Spread(2);
        var stuck = planner.Next(0, null, S(0))!;
        var other = planner.Next(1, null, S(0))!;
        planner.Claim(stuck, 0, 100_000, S(0.1));
        planner.Commit(stuck, 100_000);
        Assert.Null(planner.TakeStalled(2, S(1)));
        planner.Claim(other, 1, 1000, S(2.9));

        var rest = planner.TakeStalled(2, S(3))!;
        Assert.Equal(100_000, rest.Start);
        Assert.Equal(4 * MiB, rest.End);
        Assert.Equal(2, rest.Owner);
        Assert.Equal(100_000, stuck.End);
        Assert.True(stuck.IsDone);
        Assert.Null(stuck.Owner);
        // The stalled one, waking up, gets nothing more.
        Assert.Equal(0, planner.Claim(stuck, 0, 1000, S(3)).Count);
        Assert.NotSame(other, rest);
    }

    [Fact]
    public void A_piece_with_nothing_received_is_taken_whole_and_its_old_claims_are_lost()
    {
        var planner = new SegmentPlanner(8 * MiB, firstOwner: 0) { StallAfter = S(2) };
        planner.Spread(2);
        var waiting = planner.Next(0, null, S(0))!;
        var other = planner.Next(1, null, S(0))!;
        planner.Claim(other, 1, 1000, S(2.9));
        var taken = planner.TakeStalled(2, S(3))!;
        Assert.Same(waiting, taken);
        Assert.Equal(2, taken.Owner);
        Assert.True(planner.Claim(waiting, 0, 1000, S(3.1)).Lost);
    }

    [Fact]
    public void Nothing_is_stalled_unless_asked()
    {
        var planner = new SegmentPlanner(8 * MiB, firstOwner: 0);
        planner.Spread(2);
        planner.Next(0, null, S(0));
        var other = planner.Next(1, null, S(0))!;
        planner.Claim(other, 1, 1000, S(99));
        Assert.False(planner.Stalled(0, S(100)));
        Assert.Null(planner.TakeStalled(2, S(100)));
    }

    [Fact]
    public void Resume_rejects_gaps_overlaps_and_the_wrong_size()
    {
        Assert.Throws<ArgumentException>(() => SegmentPlanner.Resume([new(0, 10, 100), new(110, 110, 200)], 200));
        Assert.Throws<ArgumentException>(() => SegmentPlanner.Resume([new(0, 10, 100), new(90, 90, 200)], 200));
        Assert.Throws<ArgumentException>(() => SegmentPlanner.Resume([new(0, 10, 100)], 200));
        Assert.Throws<ArgumentException>(() => SegmentPlanner.Resume([new(0, 150, 100), new(100, 100, 200)], 200));
        Assert.Throws<ArgumentException>(() => SegmentPlanner.Resume([new(10, 10, 200)], 200));

        var ok = SegmentPlanner.Resume([new(0, 100, 100), new(100, 150, 200)], 200);
        Assert.Equal(150, ok.Written);
        Assert.False(ok.IsDone);
    }

    [Fact]
    public void A_snapshot_folds_finished_pieces_into_the_next()
    {
        var planner = SegmentPlanner.Resume([new(0, 100, 100), new(100, 200, 200), new(200, 250, 300), new(300, 300, 400)], 400);
        Assert.Equal([new SegmentState(0, 250, 300), new SegmentState(300, 300, 400)], planner.Snapshot());

        var done = SegmentPlanner.Resume([new(0, 100, 100), new(100, 200, 200)], 200);
        Assert.Equal([new SegmentState(0, 200, 200)], done.Snapshot());
    }

    /// Connections that come and go, fail, sleep and get taken over: every byte
    /// still gets written once, and only once.
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    public void A_random_simulation_writes_every_byte_exactly_once(int seed)
    {
        var random = new Random(seed);
        long size = random.NextInt64(1, 40 * MiB);
        var planner = new SegmentPlanner(size, firstOwner: 0) { StallAfter = TimeSpan.FromMilliseconds(50) };
        const int workers = 8;
        planner.Spread(workers);
        var times = new byte[size];
        var current = new Segment?[workers];
        var after = new long?[workers];
        var asleepUntil = new TimeSpan[workers];
        var now = TimeSpan.Zero;
        int steps = 0;
        while (!planner.IsDone)
        {
            Assert.True(++steps < 2_000_000, "the simulation should finish");
            now += TimeSpan.FromMilliseconds(1);
            int w = random.Next(workers);
            if (now < asleepUntil[w]) continue;
            if (current[w] is null)
            {
                current[w] = planner.Next(w, after[w], now) ?? planner.TakeStalled(w, now);
                after[w] = null;
                if (current[w] is null) continue;
            }
            var segment = current[w]!;
            switch (random.Next(40))
            {
                case 0: planner.Abandon(w); current[w] = null; break;
                case 1: planner.Release(w); current[w] = null; break;
                case 2: asleepUntil[w] = now + TimeSpan.FromMilliseconds(random.Next(1, 400)); break;
                case 3 when planner.Stalled(w, now): planner.Abandon(w); current[w] = null; break;
                default:
                    var claim = planner.Claim(segment, w, random.Next(1, 300 * (int)KiB), now);
                    if (claim.Lost) { current[w] = null; break; }
                    for (long i = claim.At; i < claim.At + claim.Count; i++) times[i]++;
                    planner.Commit(segment, claim.Count);
                    if (segment.Claimed >= segment.End) { after[w] = segment.End; current[w] = null; }
                    break;
            }
        }
        Assert.All(times, t => Assert.Equal(1, t));
        Assert.Equal(size, planner.Written);
    }
}
