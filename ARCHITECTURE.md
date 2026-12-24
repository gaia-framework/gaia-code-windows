# Windows architecture

Open [GaiaCode.sln](src/GaiaCode.sln) with the .NET 10 and WinUI 3 toolchain. The executable and unit tests share one platform-independent library. The Local Agent has its own installation and lifetime.

| Change | Where it belongs |
| --- | --- |
| Startup, window lifetime, keyboard or focus | [WinUI](src/GaiaCode.WinUI) |
| Live or offline window | [Views](src/GaiaCode.WinUI/Views) |
| Reusable UI, diff rendering or input | [Controls](src/GaiaCode.WinUI/Controls) |
| Observable state and projections | [Shared view models](src/GaiaCode.Shared/ViewModels) |
| Snapshot validation, retry or local grants | [Shared services](src/GaiaCode.Shared/Services) |
| Pure types and source pagination | [Shared models](src/GaiaCode.Shared/Models) |
| Contract, state and migration tests | [Unit tests](src/GaiaCode.Tests) |
| Native startup and view tests | [Smoke sources](Tests/GaiaCode.Smoke) |

## Following an operation

1. A window receives a user action. Its partial classes split one WinUI window by feature. Keep view events, file pickers and dispatch to the UI thread in the window.
2. Use the shared library for decisions that can run without a window. Bind view state to the workbench or offline review model. Avoid duplicating session state across controls.
3. Use the Code operations in Gaia.Sdk for authenticated server traffic. Keep the SDK independent of WinUI. Local grants require separate host approval. An offline review never acquires a writer.
4. Reconcile a server response against its task and revision before showing results. Read recovery may retry a fetch. Never silently repeat a terminal command, push or other write after a lost reply.

## Build and test

The local pilot depends on the companion `gaia-windows` feature branch. From that checkout, pack the feature SDK into a private directory with `dotnet pack src/Gaia.Sdk/Gaia.Sdk.csproj -c Release -p:PackageVersion=4.12.0-pilot.1 -o <feed>`. The stable 4.11.0 package predates the Code APIs. Use the [build commands](README.md) to restore with this feed and run both test layers. The smoke sources are conditional. A smoke build cannot be published.

Keep MSI and updater qualification separate from application tests. Test both removal orders with the Agent and check that approved folders and retained work survive.
