# Crea.Net

## Purpose
The update pipeline: fetching subscriptions and favicons, the parallel update queue, the rules for when a subscription updates, and applying a download to the model. Port of liferea's `update*.c`, `net.c`, `net_monitor.c`, `subscription.c` (update half), `favicon.c` and `subscription_icon.c`.

## Ownership
- `UpdateModel.cs` — `UpdateRequest`, `UpdateResult`, `UpdateFlags`, `IUpdateFetcher`, `NetworkPreferences`, `UpdatePreferences`, `ProxyMode`.
- `Fetching/` — `SourceFetcher` (dispatch by source kind, then post-filter), `HttpFetcher` (+ `HttpSupport`: `HostCooldowns`, `CookieFile`, `UserAgent`; `HttpStatusText`), `LocalFetchers` (`FileFetcher`, `CommandFetcher`, `GopherFetcher`), `FilterRunner` (XSLT or command).
- `UpdateQueue` — two priority lanes, `max-update-threads` workers each, cancel by owner, `UpdateProgress`.
- `UpdatePolicy` — `CheckCanBeUpdated`, `EffectiveInterval`, `CanUpdateNow`, `IsAutoUpdateDue`.
- `SubscriptionUpdater` — `UpdateAsync` / `AutoUpdateAsync` / `Cancel`; events `Updated`, `Notification`, `AuthRequired`; `Policy` (`ISubscriptionPolicy`, set by the node sources).
- `SubscriptionTypes.cs` — `ISubscriptionType` (liferea's subscriptionType: `Prepare` the request, `Process` the download instead of parsing it as a feed, returning items to merge) and `ISubscriptionPolicy` (login gate, trust, type per subscription); a type may take over a 401 (`Unauthorized`: an account logs in again instead of asking for credentials).
- `Favicons/` — `FaviconCandidates`, `FaviconUpdater` (also the blogroll download), `FaviconStore` (SkiaSharp, PNG per node id).
- `NetworkMonitor` — `INetworkMonitor` over .NET network availability.
- `Resources/NetStrings.resx` + `NetText` — user-visible errors, status texts and notifications.

## Local Contracts
- Fetchers never throw for network, file or command failures: they return an `UpdateResult` with `UpdateError`, `FilterErrors` or a status.
- `|command` sources run only when `UpdateRequest.AllowCommands` is set, which only `SubscriptionUpdater` does for the user's own subscriptions. Subscriptions the policy does not trust (feeds a node source created from server data) get neither commands nor local files (`AllowLocalSources`); `SourceFetcher` refuses them with `NotAWebSource`. Favicon and blogroll requests carry no options except the proxy choice, and fetch only http(s) URLs.
- Credentials and per-feed cookies never follow a redirect to another host.
- Threading: `SubscriptionUpdater` and `FaviconUpdater` are called on the model thread; downloads and parsing run in the background; every change to a `Subscription` or `Node` after a download goes through `IModelDispatcher`, and their events are raised there. A result whose owner was cancelled is never applied.
- A parse starts from a copy of the subscription's metadata taken before the download; keys changed meanwhile keep their new values.
- No persistence here: `SubscriptionUpdater.Updated` and `FaviconUpdater.BlogrollUpdated` tell the feed list (phase 6) to merge and save.
- SkiaSharp stays at the version Avalonia uses (root `Directory.Packages.props`).

## Work Guidance
- New source kinds: implement `IUpdateFetcher` and dispatch to it from `SourceFetcher`.
- Port liferea's `tests/net.c`, `update.c`, `subscription.c` and `favicon.c` cases first; record every fixed liferea bug in `docs/divergences.md`.

## Verification
- `dotnet test --project tests/Crea.Net.Tests`, plus a `tools/mutate.sh tests/Crea.Net.Tests ...` control per rule changed.

## Child DOX Index
None.
