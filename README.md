# Navisworks MCP

Connects a running **Autodesk Navisworks Manage / Simulate 2026 or 2027** session to AI assistants through the
[Model Context Protocol](https://modelcontextprotocol.io). The assistant can query the model, find and select items,
run and manage clash tests, take screenshots, create sets and viewpoints, and more.

- **Local clients** on the same PC (stdio): GitHub Copilot in VS Code, Visual Studio and the Copilot CLI, Claude Code, or any MCP client that can start a local server.
- **Remote clients** (Streamable HTTP + API key, through a Dev Tunnel): cloud agents such as Microsoft Copilot Studio.

**End users:** download the release zip, run `NavisworksMcp-Setup.exe` (or `Install.cmd` if Windows blocks the `.exe`), and read the [manual](src/Setup/Manual.html). The manual covers installation, connecting clients, every ribbon button, settings, permissions and troubleshooting. It also opens from **AI / MCP > Help** in Navisworks.

```
Local AI client ── stdio ─────────┐
                                  ▼
Remote AI client ── HTTPS ── Dev Tunnel ── http://127.0.0.1:5310/mcp
                                  │
               NavisworksMcp.Server.dll  (.NET 8, run with dotnet.exe)
                                  │  named pipe (current Windows user only)
                                  ▼
               NavisworksMcp.Plugin.dll  (.NET Framework 4.8, inside Navisworks, "AI / MCP" ribbon tab)
```

The tools are deliberately general and contain no company or project standards. Project-specific rules (how to prioritize or group clashes, naming of sets, classification properties) are given to the AI by the user. The AI then applies them with these tools, or with `execute_navisworks_code` when the user allows it.

## Repository layout

The folders follow the path of one request, from the AI client to Navisworks and back:

```
AI client ─► Server/Tools ─► Server/NavisworksConnection ═ pipe ═► Plugin/Pipe ─► Plugin/CommandHandlers ─► Plugin/NavisworksApi ─► Navisworks
```

Working files are in `src/`; everything `build.ps1` produces goes to `release/` (not in git).

```
navisworks-mcp/
├─ build.ps1                     Builds src/ into release/
├─ src/                          ── working files ──
│  ├─ Bundle/                    Template for the Autodesk .bundle folder
│  │  ├─ PackageContents.xml     Tells Navisworks which DLL to load for 2026 (v23) and 2027 (v24)
│  │  └─ en-US/                  Ribbon layout (NavisworksMcp_Ribbon.xaml) and icons
│  ├─ Shared/Protocol.cs         Contract between server and plugin: command names, pipe name, permission levels
│  ├─ Server/                    MCP server (.NET 8)
│  │  ├─ Program.cs              Entry point: --stdio (local clients) or HTTP (remote clients)
│  │  ├─ ServerOptions.cs        Command-line / environment options
│  │  ├─ ServerInstructions.cs   Text the AI client reads on connect
│  │  ├─ ApiKeyAuth.cs           X-API-Key check for HTTP
│  │  ├─ NavisworksConnection.cs Finds running Navisworks instances and sends commands over the pipe
│  │  └─ Tools/                  The MCP tools, one file per area (Session, Model, Visual, Clash, Document, Local)
│  ├─ Plugin/                    Navisworks add-in (.NET Framework 4.8), built once per Navisworks version
│  │  ├─ NavisworksPlugins.cs    What Navisworks loads: startup, ribbon buttons, Activity panel
│  │  ├─ PluginHost.cs           Starts/stops everything below
│  │  ├─ Pipe/                   PipeServer ► CommandRouter (permissions) ► UiDispatcher (UI thread), Jobs, ActivityLog
│  │  ├─ CommandHandlers/        What a request does: Model, Visual, Clash, Document commands
│  │  ├─ NavisworksApi/          Helpers on the Navisworks API: item ids, item lookup, saved items, search
│  │  ├─ McpServer/              Starts the HTTP server + Dev Tunnel; discovery file for this instance
│  │  ├─ Configuration/          Settings (permissions, port, API key, tunnel id)
│  │  └─ UI/                     Settings dialog and Activity panel
│  └─ Setup/                     Installer (NavisworksMcp-Setup.exe, or Install.cmd / Uninstall.cmd via dotnet.exe);
│                                Manual.html is the end-user manual (shipped in the release and the bundle)
└─ release/                      ── build output (not in git) ──
   ├─ installer/                 What end users get
   ├─ server/                    The MCP server only
   └─ NavisworksMcp-<version>.zip
```

**Adding a tool** always touches the same three places:
1. `src/Shared/Protocol.cs`: add the command name.
2. `src/Plugin/CommandHandlers/<Area>Commands.cs`: register it with a permission level and implement it.
3. `src/Server/Tools/<Area>Tools.cs`: expose it as an MCP tool with a description.

Then describe the tool in `src/Setup/Manual.html` if users need to know about it.

## Build

Requirements: Navisworks Manage 2026 and/or 2027 installed (the plugin references its API DLLs), the .NET 8 SDK, and the ASP.NET Core Runtime 8 x64 to run the server.

```powershell
.\build.ps1                  # plugin (2026 + 2027), server, installer
.\build.ps1 -Versions 2027   # only one Navisworks version
.\build.ps1 -Install         # also installs the plugin to %APPDATA%\Autodesk\ApplicationPlugins (close Navisworks first)
```

Output in `release\` (rebuilt from scratch on every run):

| Path | Content |
|---|---|
| `installer\` | What end users get: `NavisworksMcp-Setup.exe`, `Install.cmd`, `Uninstall.cmd`, `Manual.html`, `setup\` |
| `server\` | The MCP server only (`NavisworksMcp.Server.dll`, run with `dotnet`). It needs the plugin running in Navisworks. |
| `NavisworksMcp-<version>.zip` | `installer\` zipped, ready to attach to a GitHub release |

`NavisworksMcp-Setup.exe` is a self-contained single file (no .NET needed to run it) with the plugin bundle embedded. Managed Windows PCs often block newly built unsigned executables (AppLocker, the Defender ASR rule *"Block executable files unless they meet a prevalence, age, or trusted list criterion"*). `Install.cmd` is the fallback for them: it runs the same setup as a framework-dependent DLL with the Microsoft-signed `dotnet.exe`, which is allowed. The MCP server always runs that way.

To use a development build with Claude Code:

```powershell
claude mcp add navisworks -- dotnet "%APPDATA%\Autodesk\ApplicationPlugins\NavisworksMcp.bundle\Contents\Server\NavisworksMcp.Server.dll" --stdio
```

To try the server with the MCP Inspector:

```powershell
npx @modelcontextprotocol/inspector dotnet release\server\NavisworksMcp.Server.dll --stdio
```

## Tools

- **Session:** `get_status`, `list_instances`, `select_instance`, `get_job_status`, `list_navisworks_installations`*, `launch_navisworks`*
- **Model:** `get_model_info`, `get_selection_tree`, `get_item_properties`, `search_items`, `get_current_selection`, `get_bounding_box`, `list_selection_sets`, `get_set_items`, `list_viewpoints`, `list_timeliner_tasks`
- **Visual:** `select_items`, `clear_selection`, `hide_items`, `unhide_all`, `isolate_items`, `color_items`, `reset_colors`, `zoom_to_items`, `set_viewpoint`, `save_viewpoint`, `get_view_image`
- **Clash:** `list_clash_tests`, `get_clash_summary`, `get_clash_results`, `run_clash_test`, `zoom_to_clash`, `set_clash_status`, `assign_clash`, `create_clash_test`, `export_clash_report`
- **Document:** `create_selection_set`, `create_search_set`, `open_file`, `append_file`, `save_file`, `publish_nwd`
- **Code:** `execute_navisworks_code`*

\* stdio only. Over HTTP, code execution is available only when *Allow code execution for remote clients* is enabled in Settings.

Every call is checked against the permission level of the client (Read, Interact, Modify, plus a separate Code switch). See the manual for what each level allows.

## Security

- The HTTP server binds to 127.0.0.1 only. The Dev Tunnel is the only way in from outside, and every request needs the API key.
- The named pipe is restricted to the current Windows user.
- Model data (names, properties, screenshots) is sent to the AI service the user connects.

## Contributing

Issues and pull requests are welcome. Follow the three steps under *Repository layout* to add a tool, and note the change in `CHANGELOG.md`.

Do not commit model files, screenshots, clash reports, or names and properties from real projects. Use neutral examples in docs.

## License

[MIT](LICENSE).

Autodesk and Navisworks are registered trademarks of Autodesk, Inc. This project is not affiliated with or endorsed by Autodesk. Building the plugin needs a local Navisworks install; no Autodesk binaries are included in this repository.
