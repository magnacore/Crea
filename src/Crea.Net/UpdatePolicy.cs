using Crea.Core.Model;

namespace Crea.Net;

/// <summary>Why a subscription may not be updated (liferea's subscription_can_be_updated).</summary>
public enum UpdateRefusal
{
    /// <summary>The update may go ahead.</summary>
    None,

    /// <summary>An update of this subscription is already running.</summary>
    AlreadyRunning,

    /// <summary>The server said the feed is gone (HTTP 410).</summary>
    Discontinued,

    /// <summary>The subscription is set never to update automatically, and the update is not the user's.</summary>
    NeverUpdate,

    /// <summary>The subscription has no source (news bins).</summary>
    NoSource,

    /// <summary>The source is neither a command, a file path nor an absolute URI.</summary>
    InvalidSource,
}

/// <summary>
/// When a subscription is updated (liferea's subscription.c): whether it can be updated at all, its
/// effective automatic update interval, and whether the feed's own minimum interval allows an
/// update now. Pure functions of the subscription, the settings and the clock.
/// </summary>
public static class UpdatePolicy
{
    /// <summary>Checks whether updating the subscription makes sense.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="flags">The update flags; <see cref="UpdateFlags.PriorityHigh"/> marks the user's own update.</param>
    /// <param name="alreadyRunning">Whether an update of this subscription is in progress.</param>
    /// <returns><see cref="UpdateRefusal.None"/>, or why not.</returns>
    public static UpdateRefusal CheckCanBeUpdated(Subscription subscription, UpdateFlags flags, bool alreadyRunning)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        bool interactive = flags.HasFlag(UpdateFlags.PriorityHigh);
        if (alreadyRunning)
        {
            return UpdateRefusal.AlreadyRunning;
        }

        if (subscription.IsDiscontinued)
        {
            return UpdateRefusal.Discontinued;
        }

        // "Don't update this feed automatically" is overridden only by the user's own update.
        if (!interactive && subscription.UpdateInterval == UpdateInterval.Never)
        {
            return UpdateRefusal.NeverUpdate;
        }

        string? source = subscription.Source;
        if (source is null)
        {
            return UpdateRefusal.NoSource;
        }

        return IsUpdatableSource(source) ? UpdateRefusal.None : UpdateRefusal.InvalidSource;
    }

    /// <summary>
    /// The interval between automatic updates, in minutes; 0 means no automatic updates
    /// (liferea's subscription_get_effective_update_interval):
    /// <list type="table">
    /// <listheader><term>subscription</term><description>result</description></listheader>
    /// <item><term>never (-2) or 0</term><description>0</description></item>
    /// <item><term>an interval</term><description>the larger of it and the feed's minimum interval</description></item>
    /// <item><term>use default (-1)</term><description>the larger of the global interval and the feed's minimum, or 0 when the global interval is not positive</description></item>
    /// </list>
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="globalInterval">The <c>default-update-interval</c> setting, in minutes.</param>
    /// <returns>The interval in minutes, or 0.</returns>
    public static int EffectiveInterval(Subscription subscription, int globalInterval)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        int feedInterval = Math.Max(0, subscription.UpdateState.MinIntervalMinutes);
        int userInterval = subscription.UpdateInterval;
        if (userInterval is UpdateInterval.Never or 0)
        {
            return 0;
        }

        if (userInterval > 0)
        {
            return Math.Max(feedInterval, userInterval);
        }

        return globalInterval > 0 ? Math.Max(feedInterval, globalInterval) : 0;
    }

    /// <summary>
    /// Whether the feed's minimum interval (cache age, ttl, syndication) has passed since the last
    /// download (liferea's subscription_can_update_now). A subscription whose last update failed
    /// on the network or for credentials may always be updated again.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="now">The current time.</param>
    /// <returns>Whether an update is allowed now.</returns>
    public static bool CanUpdateNow(Subscription subscription, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(subscription);
        if ((subscription.Error & (FetchError.Net | FetchError.Auth)) != 0)
        {
            return true;
        }

        DateTimeOffset lastPoll = subscription.UpdateState.LastPoll ?? DateTimeOffset.UnixEpoch;
        long elapsedSeconds = (long)Math.Floor((now - lastPoll).TotalSeconds);
        return elapsedSeconds > subscription.UpdateState.MinIntervalMinutes * 60L;
    }

    /// <summary>
    /// Whether an automatic update is due (liferea's subscription_auto_update, without its online
    /// check): the feed allows it, automatic updates are on, and the interval has passed.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="globalInterval">The <c>default-update-interval</c> setting, in minutes.</param>
    /// <param name="now">The current time.</param>
    /// <returns>Whether to update now.</returns>
    public static bool IsAutoUpdateDue(Subscription subscription, int globalInterval, DateTimeOffset now)
    {
        if (!CanUpdateNow(subscription, now))
        {
            return false;
        }

        int interval = EffectiveInterval(subscription, globalInterval);
        if (interval == 0)
        {
            return false;
        }

        DateTimeOffset lastPoll = subscription.UpdateState.LastPoll ?? DateTimeOffset.UnixEpoch;
        return lastPoll + TimeSpan.FromMinutes(interval) <= now;
    }

    /// <summary>
    /// Whether a source can be fetched: a '|' command, a file path (Unix '/' or fully qualified for
    /// this OS), or an absolute URI with a scheme. "abc.com" is not: liferea has the same rule.
    /// </summary>
    /// <param name="source">The source.</param>
    /// <returns>Whether the source is usable.</returns>
    public static bool IsUpdatableSource(string source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.StartsWith('|') || source.StartsWith('/') || Path.IsPathFullyQualified(source))
        {
            return true;
        }

        return Uri.TryCreate(source, UriKind.Absolute, out _);
    }
}
