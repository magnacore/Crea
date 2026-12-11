using Crea.Core.Model;

namespace Crea.Net.Tests;

/// <summary>liferea's tests/subscription.c: intervals, cache ages, minimum interval, can-be-updated, startup updates.</summary>
public sealed class UpdatePolicyTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    private static Subscription Feed(string source = "http://example.com/feed") => new(source);

    /// <summary>tc_intervals: feed interval (set as cache max-age), properties interval, global interval, result.</summary>
    [Theory]
    [InlineData(30, 60, 120, 60)] // limit-to-feed-interval
    [InlineData(65, 60, 120, 65)] // props-interval-wins1
    [InlineData(65, 60, 20, 65)] // props-interval-wins2
    [InlineData(0, 60, 120, 60)] // props-interval-wins3
    [InlineData(30, 60, -2, 60)] // never-update-by-prefs
    [InlineData(30, -2, 120, 0)] // never-update-by-props
    [InlineData(30, -2, -2, 0)] // never-update-by-both
    [InlineData(0, 240, 120, 240)] // pref-interval-wins
    [InlineData(30, -1, 120, 120)] // default interval, larger than the feed's
    [InlineData(180, -1, 120, 180)] // default interval, smaller than the feed's
    [InlineData(30, -1, 0, 0)] // default interval, global updates off
    [InlineData(30, 0, 120, 0)] // properties interval 0
    public void EffectiveInterval(int feedInterval, int propsInterval, int globalInterval, int expected)
    {
        Subscription subscription = Feed();
        subscription.UpdateInterval = propsInterval;
        subscription.UpdateState.MaxAgeMinutes = feedInterval;
        Assert.Equal(expected, UpdatePolicy.EffectiveInterval(subscription, globalInterval));
    }

    /// <summary>tc_cache_ages: cache max-age, seconds since the last poll, error, result.</summary>
    [Theory]
    [InlineData(-1, 1234567890, FetchError.None, true)] // cache-age-none-uninitialized
    [InlineData(-1, 1000, FetchError.None, true)] // cache-age-none
    [InlineData(1440, 60 * 60 * 2, FetchError.None, false)] // cache-age-blocks-update
    [InlineData(45, 60 * 60 * 24, FetchError.None, true)] // cache-age-allows-update
    [InlineData(45, 5, FetchError.Net, true)] // fetch-error-net-allows-update
    [InlineData(45, 5, FetchError.Auth, true)] // fetch-error-auth-allows-update
    [InlineData(45, 5, FetchError.Parse, false)] // fetch-error-xml-disallows-update
    [InlineData(45, 5, FetchError.Discover, false)] // fetch-error-discovery-disallows-update
    [InlineData(45, 45 * 60, FetchError.None, false)] // exactly the cache age: not yet
    [InlineData(45, 45 * 60 + 1, FetchError.None, true)]
    public void CanUpdateNow(int maxAge, int secondsSinceLastPoll, FetchError error, bool expected)
    {
        Subscription subscription = Feed();
        subscription.Error = error;
        subscription.UpdateState.LastPoll = Now - TimeSpan.FromSeconds(secondsSinceLastPoll);
        subscription.UpdateState.MaxAgeMinutes = maxAge;
        Assert.Equal(expected, UpdatePolicy.CanUpdateNow(subscription, Now));
    }

    [Fact]
    public void ANeverPolledSubscriptionCanUpdateNow()
    {
        Subscription subscription = Feed();
        subscription.UpdateState.MaxAgeMinutes = 1440;
        Assert.True(UpdatePolicy.CanUpdateNow(subscription, Now));
    }

    /// <summary>
    /// tc_min_intervals: max-age, ttl, syn frequency, syn period, result. The syndication interval
    /// is period / frequency (liferea multiplied them), so liferea's two syndication rows are adapted.
    /// </summary>
    [Theory]
    [InlineData(0, 0, 0, 0, -1)] // none-set
    [InlineData(45, 0, 0, 0, 45)] // max-age-only
    [InlineData(30, 90, 0, 0, 90)] // ttl-wins
    [InlineData(20, 0, 2, 60, 30)] // syndication-wins: twice an hour
    [InlineData(120, 90, 3, 60, 120)] // largest-of-all-wins
    [InlineData(30, 0, 2, 1440, 720)] // twice a day
    [InlineData(0, 0, 1, 60, 60)] // hourly
    [InlineData(0, 0, 0, 60, -1)] // a period without a frequency
    [InlineData(0, 0, 120, 60, -1)] // more often than every minute
    [InlineData(-1, -5, 0, 0, -1)] // negative values are no hint
    public void MinInterval(int maxAge, int ttl, int synFrequency, int synPeriod, int expected)
    {
        UpdateState state = new() { MaxAgeMinutes = maxAge, Ttl = ttl, SynFrequency = synFrequency, SynPeriod = synPeriod };
        Assert.Equal(expected, state.MinIntervalMinutes);
    }

    /// <summary>tc_can_be_updated: discontinued, already running, source, result.</summary>
    [Theory]
    [InlineData(false, false, "http://example.com/feed", UpdateRefusal.None)] // can-be-updated-yes
    [InlineData(true, false, "http://example.com/feed", UpdateRefusal.Discontinued)] // no-discontinued
    [InlineData(false, true, "http://example.com/feed", UpdateRefusal.AlreadyRunning)] // no-already-running
    [InlineData(false, false, "| curl http://example.com/feed", UpdateRefusal.None)] // command
    [InlineData(false, false, "/home/jane/myrss.xml", UpdateRefusal.None)] // file
    [InlineData(false, false, "://exa|mple.com/feed", UpdateRefusal.InvalidSource)] // no-invalid-uri
    [InlineData(false, false, "abc", UpdateRefusal.InvalidSource)] // no-invalid-uri2
    [InlineData(false, false, "", UpdateRefusal.InvalidSource)] // no-empty-uri
    [InlineData(false, false, "abc.com", UpdateRefusal.InvalidSource)] // short-domain (liferea's FIXME: no default scheme)
    [InlineData(false, false, "file:///home/jane/myrss.xml", UpdateRefusal.None)]
    [InlineData(false, false, "gopher://example.com/1/feed", UpdateRefusal.None)]
    public void CanBeUpdated(bool discontinued, bool alreadyRunning, string source, UpdateRefusal expected)
    {
        Subscription subscription = Feed(source);
        subscription.IsDiscontinued = discontinued;
        Assert.Equal(expected, UpdatePolicy.CheckCanBeUpdated(subscription, UpdateFlags.None, alreadyRunning));
    }

    [Fact]
    public void ANewsBinWithoutSourceCannotBeUpdated()
    {
        Assert.Equal(UpdateRefusal.NoSource, UpdatePolicy.CheckCanBeUpdated(new Subscription(null), UpdateFlags.PriorityHigh, alreadyRunning: false));
    }

    /// <summary>tc_startup_updates: properties interval, flags, whether the update may happen.</summary>
    [Theory]
    [InlineData(-1, UpdateFlags.None, true)] // startup-update-default-interval
    [InlineData(60, UpdateFlags.None, true)] // startup-update-custom-interval
    [InlineData(-2, UpdateFlags.None, false)] // startup-update-skips-never-update
    [InlineData(-2, UpdateFlags.PriorityHigh, true)] // manual-update-ignores-never-update
    public void StartupUpdate(int propsInterval, UpdateFlags flags, bool expected)
    {
        Subscription subscription = Feed();
        subscription.UpdateInterval = propsInterval;
        Assert.Equal(expected, UpdatePolicy.CheckCanBeUpdated(subscription, flags, alreadyRunning: false) == UpdateRefusal.None);
    }

    [Theory]
    [InlineData(-1, 60, 61, true)] // global interval passed
    [InlineData(-1, 60, 59, false)]
    [InlineData(-1, 0, 100000, false)] // automatic updates off
    [InlineData(30, 60, 31, true)] // the subscription's own interval
    [InlineData(-2, 60, 100000, false)] // never
    public void AutoUpdateIsDue(int propsInterval, int globalInterval, int minutesSinceLastPoll, bool expected)
    {
        Subscription subscription = Feed();
        subscription.UpdateInterval = propsInterval;
        subscription.UpdateState.LastPoll = Now - TimeSpan.FromMinutes(minutesSinceLastPoll);
        Assert.Equal(expected, UpdatePolicy.IsAutoUpdateDue(subscription, globalInterval, Now));
    }

    [Fact]
    public void AutoUpdateWaitsForTheFeedsOwnMinimumInterval()
    {
        Subscription subscription = Feed();
        subscription.UpdateState.Ttl = 180;
        subscription.UpdateState.LastPoll = Now - TimeSpan.FromMinutes(120);
        Assert.False(UpdatePolicy.IsAutoUpdateDue(subscription, 60, Now));
        subscription.UpdateState.LastPoll = Now - TimeSpan.FromMinutes(181);
        Assert.True(UpdatePolicy.IsAutoUpdateDue(subscription, 60, Now));
    }
}
