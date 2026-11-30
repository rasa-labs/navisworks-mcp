# Changelog

All notable changes to Navisworks MCP. Newest first.

## [Unreleased]

### Added
- **`NavisworksMcp-Setup.exe`**: self-contained single-file installer with the plugin bundle embedded; double-click to install, `/uninstall` to remove. `Install.cmd` / `Uninstall.cmd` stay as the fallback for managed PCs where Defender ASR blocks new unsigned `.exe` files.

### Changed
- The setup DLL run by `Install.cmd` now also has the bundle embedded; the release no longer contains `NavisworksMcp.bundle.zip`.
- Folder layout: working files in `src/` (the bundle template moved from `bundle/` to `src/Bundle/`); `build.ps1` writes everything to `release/` (`installer/`, `server/`, the zip) instead of `artifacts/`.

### Removed
- The test project and the GitHub Actions workflow that ran it.

### Still to verify
- Ribbon in Navisworks 2026 and 2027: labels, panel titles, Help opens the manual in the browser.
- `Install.cmd` and `Uninstall.cmd` on a PC with Navisworks closed.
- Block Local / Allow Local with a local client (e.g. VS Code) connected.
- Remote route (Start + Dev Tunnel + API key) end to end with a cloud agent.

## 0.1.0 - first public release

### Added
- **Navisworks plugin** for Navisworks Manage / Simulate 2026 and 2027 (.NET Framework 4.8) with the *AI / MCP* ribbon tab:
  - *Local Clients*: **Allow Local**, **Block Local**. Block Local refuses every request from AI clients on this PC for the current Navisworks session; remote clients are not affected.
  - *Remote Clients*: **Start**, **Stop** (HTTP server + Dev Tunnel), **Copy URL**, **Copy API Key**.
  - *MCP*: **Status**, **Activity** (dockable log of every request), **Settings**, **Help** (opens the manual).
- **MCP server** (.NET 8, `dotnet NavisworksMcp.Server.dll`): stdio for local clients; Streamable HTTP with API key (`X-API-Key` or Bearer) for remote clients, published through a Dev Tunnel.
- Named pipe between server and plugin, restricted to the current Windows user; discovery files for several running Navisworks instances.
- Permission levels Read / Interact / Modify plus a separate Code switch, set separately for local and remote clients.
- Tools: session, model, visual, clash, document and code (see README.md). The tools are general; project rules are given to the AI by the user.
- **Installer** (`src/Setup`): `Install.cmd` / `Uninstall.cmd` run `dotnet NavisworksMcp.Setup.dll`. It checks that Navisworks is closed and the ASP.NET Core Runtime 8 is present, stops running server processes that lock the files, copies the bundle to `%APPDATA%\Autodesk\ApplicationPlugins`, and registers the server with VS Code, Visual Studio, Copilot CLI and Claude Code (backs up each config as `*.bak`). Options: `/uninstall`, `/clients:...`, `/clients:none`, `/quiet`.
- **Manual** (`src/Setup/Manual.html`): install, connecting local and remote clients, every ribbon button, settings, permissions, working with the AI, privacy, troubleshooting, file locations. Shipped next to `Install.cmd` and inside the bundle.
- Tests that run the real server against a fake plugin; GitHub Actions workflow that runs them.

### Decisions
- **No `.exe` files.** Managed PCs often block newly built unsigned executables (Defender ASR rule *"Block executable files unless they meet a prevalence, age, or trusted list criterion"*, AppLocker). DLLs started by the Microsoft-signed `dotnet.exe` are not blocked, so the setup and the server both run that way.
- **Stop can't disconnect local clients.** A local client starts its own `dotnet ...Server.dll --stdio` process; Navisworks only owns the HTTP server and Dev Tunnel. Local clients can only be refused (Block Local), not stopped, from Navisworks.
- **No project standards in the tools.** Clash prioritization, grouping, naming and classification differ per company and project, so they are left to the user and the AI instead of being built in.
