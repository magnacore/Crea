# Crea.Sdk

## Purpose
The contracts plugins are written against (liferea's `LifereaActivatable` and its extension interfaces): `IPlugin`, `IAuthPlugin`, `IDownloadPlugin`, `IShellPlugin`, `IConfigurablePlugin`, and the host facades `IPluginContext`, `IFeedListApi`, `IItemListApi`, `IActionRegistry`, `IPluginSettings`, `IShell` (with `ITrayIcon`), `IBookmarkSites`, `IDesktopNotifications`, `ISecretStore`, with `PluginInfo`, `PluginAction`, `PluginCredentials`, `SubscriptionUpdate`.

## Ownership
- `Plugins.cs` — every contract.

## Local Contracts
- References only `Crea.Core` (plugins get the domain model); never Avalonia, storage or network projects. UI objects cross as `object` (`IConfigurablePlugin.CreateConfigureView`).
- Plugins compile against this assembly and receive the host's copy at run time; a change to a contract breaks every built plugin, so add members to new interfaces rather than changing existing ones.
- Implemented by `Crea.Services.Plugins.PluginContext`; `IShell` by `Crea.App.WindowShell` (closing can be turned into hiding: close to tray; tray icons through `Crea.App.AppTrayIcon`).
- Desktop services are nullable (`Notifications`, `Secrets`, `CreateTrayIcon`): a plugin must work, or do nothing, where the desktop lacks them. Secret keys are scoped to the plugin by the host.

## Work Guidance
- Keep `docs/plugins.md` in step with any change here.

## Verification
- `dotnet test --project tests/Crea.Services.Tests` (plugin engine tests load `tests/Crea.TestPlugin` and the sample through these contracts); `tests/Crea.Plugins.Tests` and `tests/Crea.App.Tests` for the bundled plugins.

## Child DOX Index
None.
