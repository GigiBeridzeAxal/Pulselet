# Stack and data sources

Pulselet needs a small always-on-top surface, no focus change when it appears, transparent space that passes clicks to the window beneath, scalable text and an animated resize. Quota lookup runs outside the UI thread.

| Option | Suitability for this widget |
| --- | --- |
| C# and WPF with Win32 | Chosen. WPF supports a borderless, per-pixel transparent layered window and vector drawing. Win32 supplies cursor position, nonactivation and placement. The PC already includes the .NET Framework runtime. |
| C++ and Win32 | Gives direct control of allocation, drawing and window messages. Building text layout, animations and accessible controls by hand would increase implementation and maintenance work. Worth measuring if future profiling shows a bottleneck in the widget itself. |
| WinUI 3 | Microsoft's general recommendation for new Windows apps. This widget mainly needs an irregular transparent surface and a few controls, which WPF already supplies without deploying an additional Windows App SDK runtime here. |
| Electron | Strong for reusing a web interface. Each browser window has a renderer process, adding a browser runtime for a very small surface. |

This is a fit decision. There was no head-to-head framework benchmark. The providers' command-line processes and network response times are separate from the widget's own resource costs. The executable uses one background read per provider at a time and avoids a continuously running browser or inference process.

Microsoft documents [WPF transparency](https://learn.microsoft.com/en-us/dotnet/api/system.windows.window.allowstransparency), [layered windows and hit testing](https://learn.microsoft.com/en-us/windows/win32/winmsg/window-features#layered-windows), [cursor coordinates](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getcursorpos), [Windows framework choices](https://learn.microsoft.com/en-us/windows/apps/get-started/windows-developer-faq) and [included .NET Framework versions](https://learn.microsoft.com/en-us/dotnet/framework/get-started/system-requirements). See also [Electron's process model](https://www.electronjs.org/docs/latest/tutorial/process-model).

## Top edge and input

The strip sits at the primary display's top edge. The compact window uses the layered [WS_EX_TRANSPARENT behavior](https://learn.microsoft.com/en-us/windows/win32/winmsg/window-features#layered-windows) so visible pixels also pass clicks through. Holding Ctrl near the strip for 145 ms enables the panel controls. Each transition updates Windows' [cached window style](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwindowlonga) with SetWindowPos. Releasing Ctrl restores click-through before the collapse animation. A pinned panel remains visible but uses the same Ctrl requirement for input.

## Rendering measurement (initial build)

I compared WPF's default renderer with software rendering on this Windows 11 PC at 125% scaling. Each run used the same sample data, displayed a real transparent widget and performed three expand and collapse cycles. These measurements exclude provider calls.

| WPF rendering mode | Working set | Private memory | Process CPU time | Frame callbacks |
| --- | ---: | ---: | ---: | ---: |
| Default | 145.4 MiB | 137.4 MiB | 531 ms | 125 |
| Software | 69.8 MiB | 59.3 MiB | 453 ms | 104 |

The build uses software rendering. It reduced the measured working set by 75.6 MiB on this machine. The default renderer delivered more frame callbacks. The surface is small, and the software renderer still averaged more than 60 callbacks per second over the animation intervals. A callback cannot guarantee that a frame reached the display. Graphics drivers, display scale and hardware can change the result.

The final standalone build occupied 75.3 MiB of working memory after the initial live reads. Its process averaged 0.014% of total CPU capacity over a 9.04-second idle sample. These are spot measurements. They exclude the separate CLI processes that run during refresh. In the last live integration check, Codex responded in 0.95 seconds, Claude in 1.51 seconds and Antigravity in 3.45 seconds.

To repeat the animation measurement, run these commands from the project folder. Each benchmark briefly displays a test widget.

```powershell
.\build.ps1 -Test
.\tests\Checks.exe bench
.\tests\Checks.exe bench software
```

## Provider interfaces

The subscription filter requires a recognized account plan and readable limits. Codex plan names follow [OpenAI's plan definitions](https://github.com/openai/codex/blob/main/codex-rs/protocol/src/auth.rs). Google describes [weekly quotas for free access and five-hour refreshes for subscribers](https://antigravity.google/pricing/). When the Antigravity usage response has no explicit plan tier, Pulselet uses a pair of enabled five-hour and weekly windows in one group as an indicator of subscription access. It cannot confirm billing status from these windows.

The optional per-user startup shortcut follows [Microsoft's Startup folder guidance](https://support.microsoft.com/en-us/windows/experience/startup-boot/configure-startup-applications-in-windows). Each user can enable it independently.

- Anthropic's [published Claude Agent SDK type declarations](https://cdn.jsdelivr.net/npm/@anthropic-ai/claude-agent-sdk@latest/sdk.d.ts) describe the experimental usage request, the `skip_behaviors` option and quota fields. The experimental interface may change. The [Claude Code status line](https://code.claude.com/docs/en/statusline) also documents the five-hour and seven-day windows. Pulselet leaves the user's status line unchanged.
- OpenAI documents [Codex app server rate limits](https://developers.openai.com/codex/app-server/). Pulselet uses an isolated stdio session for account reads and does not request a conversation turn. Window durations come from the response.
- Google's [Antigravity quota guide](https://antigravity.google/docs/cli/commands/usage/) describes the shell usage command and its authentication requirements. The first model group's five-hour limit is the default when supplied. Other model groups are available from the detail view.

The development machine had Claude Code 2.1.353, Codex CLI 0.179.0 and Antigravity CLI 1.6.1. The default install locations for these Windows binaries, including the Codex x64 npm package, are checked before PATH.
