using Crea.Core.Model;
using Crea.Parsing;

namespace Crea.Net;

/// <summary>
/// How a subscription is fetched and processed when it is not a plain feed (liferea's
/// subscriptionType): node source roots fetch their subscription list, and the feeds of online
/// accounts fetch their items through the account's API.
/// </summary>
public interface ISubscriptionType
{
    /// <summary>
    /// Adapts the request (liferea's prepare_update_request): another address, method, body or
    /// header. Model thread.
    /// </summary>
    /// <param name="subscription">The subscription being updated.</param>
    /// <param name="request">The request built for a plain feed.</param>
    /// <returns>The request to send, or null to skip this update.</returns>
    UpdateRequest? Prepare(Subscription subscription, UpdateRequest request);

    /// <summary>
    /// Processes a successful download instead of parsing it as a feed (liferea's
    /// process_update_result). Called after the generic result handling (redirects, 304, errors),
    /// only for downloads with data. Model thread.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <param name="result">The download.</param>
    /// <param name="flags">The update flags.</param>
    /// <returns>Items to merge into the subscription's node (raised with <see cref="SubscriptionUpdater.Updated"/>), or null.</returns>
    FeedParseResult? Process(Subscription subscription, UpdateResult result, UpdateFlags flags);

    /// <summary>
    /// The server answered 401. Return true when the type deals with it (an account whose token
    /// expired logs in again); false asks the user for credentials, as for a plain feed. Model thread.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>Whether the credentials dialog is to be skipped.</returns>
    bool Unauthorized(Subscription subscription) => false;
}

/// <summary>What the node sources decide about each subscription's updates.</summary>
public interface ISubscriptionPolicy
{
    /// <summary>
    /// Whether the subscription may update now (liferea's subscription_can_be_updated for node
    /// sources): never while its account is not logged in.
    /// </summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>False to skip the update silently.</returns>
    bool MayUpdate(Subscription subscription);

    /// <summary>Whether the subscription's address came from the user (commands and local files allowed) rather than from a server.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>True for the user's own subscriptions.</returns>
    bool IsTrusted(Subscription subscription);

    /// <summary>The subscription's type, or null for a plain feed.</summary>
    /// <param name="subscription">The subscription.</param>
    /// <returns>The type.</returns>
    ISubscriptionType? TypeOf(Subscription subscription);
}
