# Crea.Sdk

## Purpose
The contracts plugins are written against (liferea's `LifereaActivatable` and its extension interfaces): `IPlugin`, `IAuthPlugin`, `IDownloadPlugin`, `IShellPlugin`, `IConfigurablePlugin`, and the host facades `IPluginContext`, `IFeedListApi`, `IItemListApi`, `IActionRegistry`, `IPluginSettings`, `IShell`, with `PluginInfo`, `PluginAction`, `PluginCredentials`.

## Ownership
- `Plugins.cs` — every contract.

## Local Contracts
- References only `Crea.Core` (plugins get the domain model); never Avalonia, storage or network projects. UI objects cross as `object` (`IConfigurablePlugin.CreateConfigureView`).
- Plugins compile against this assembly and receive the host's copy at run time; a change to a contract breaks every built plugin, so add members to new interfaces rather than changing existing ones.
- Implemented by `Crea.Services.Plugins.PluginContext`; `IShell` by `Crea.App.WindowShell` (closing can be turned into hiding: close to tray).

## Work Guidance
- Keep `docs/plugins.md` in step with any change here.

## Verification
- `dotnet test --project tests/Crea.Services.Tests` (plugin engine tests load `tests/Crea.TestPlugin` and the sample through these contracts).

## Child DOX Index
None.
