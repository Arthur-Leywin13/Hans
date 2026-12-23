# Godot AI Studio

Godot AI Studio is an early Windows local companion for Godot Engine 4.x, with a browser-based interface served locally.

## Current features

- Local UI at `http://127.0.0.1:8765`.
- API bound only to `127.0.0.1:8765`.
- Bearer-token authentication for project API operations.
- Project file explorer, text editor, file saving and headless Godot validation.
- Restricted file extensions and 1 MB per-file limit.
- GitHub Actions build for a self-contained Windows x64 executable.

## Not implemented

- ChatGPT-to-PC relay or remote MCP endpoint. The UI clearly marks the AI assistant as not connected.
- Android companion.
- Installer, background service or automatic project discovery.
- Production security review. This is a development prototype; use it only with projects you control and do not expose its port to the internet.

## Requirements

- Windows 10/11 x64.
- A Godot 4.x project folder containing `project.godot`.
- A local Godot executable for the validation button.
- .NET 8 SDK only if building locally.

## Run

Set these environment variables in PowerShell:

```powershell
$env:GODOT_PROJECT_ROOT = "C:\Games\MyGodotProject"
$env:GODOT_AI_TOKEN = "replace-with-a-random-secret-of-at-least-32-characters"
$env:GODOT_EXECUTABLE = "C:\Godot\Godot.exe"
.\GodotAIStudio.Companion.exe
```

Then open `http://127.0.0.1:8765` and enter the same token in the local UI. The token is kept in page memory only and is not written to browser storage.

## API

- `GET /health` — health check.
- `GET /files` — list up to 2,000 supported project files.
- `GET /file?path=scripts/player.gd` — read a supported file (max 1 MB).
- `PUT /file` — write a supported file using JSON.
- `POST /validate` — run Godot headless editor validation (60-second timeout).

Allowed extensions: `.gd`, `.tscn`, `.tres`, `.godot`, `.gdshader`, `.cs`, `.json`, `.cfg`.

The GitHub Actions workflow builds and smoke-tests the Windows companion. A successful local prototype is not a production security review. The ChatGPT relay and Android companion remain future work.
