# Hkm.Plugin.HttpActions

Dispatches an HTTP request to a kernel action and renders the ActionResult.

A plugin for the [AlfacodeTeam Service Platform](https://github.com/AlfaCode-Team/AlfacodeTeam.ServicePlatform) — the Gated Demand Architecture kernel for .NET. Pure C#, Base Class Library only, no third-party dependencies.

```
dotnet add package Hkm.Plugin.HttpActions
```

## What it declares

`module.json` is the single source of truth the kernel reads at boot. This section is generated from it.

| | |
|---|---|
| **Solves** | `http.actions` |
| **Requires** | `http.protocol`, `http.routing`, `json.codec` |
| **Exposes** | *nothing* |

## Package dependencies

Pinned to an **exact** version, deliberately:

- [`Hkm.Plugin.Http`](https://github.com/AlfaCode-Team/Hkm.Plugin.Http)
- [`Hkm.Plugin.HttpRouting`](https://github.com/AlfaCode-Team/Hkm.Plugin.HttpRouting)
- [`Hkm.Plugin.Json`](https://github.com/AlfaCode-Team/Hkm.Plugin.Json)
- [`AlfacodeTeam.ServicePlatform.Kernel`](https://github.com/AlfaCode-Team/AlfacodeTeam.ServicePlatform)

The whole platform ships on one version number. A plugin references the kernel and sometimes a sibling, and .NET resolves those references at **build** time but binds them at **load** time: a signature that changed between two independently-versioned packages is not a compile error in the consuming application, it is a `MissingMethodException` the first time that code path runs. So every first-party reference here is written `[0.1.0]` — in brackets, meaning that version and no other — and the combination you restore is the combination that was built and tested together.

## Composing it

How the twelve plugins order themselves, what each security decision costs, and how to run them as a service are documented once for the whole set, in [the kernel repository](https://github.com/AlfaCode-Team/AlfacodeTeam.ServicePlatform/blob/main/plugins/README.md).

## Licence

MIT. See [LICENSE](LICENSE).
