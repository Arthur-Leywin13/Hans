# Godot AI Studio

Godot AI Studio is a companion project for Godot Engine 4.x. This repository currently contains an **early Windows local companion prototype**.

## Current scope

- Local HTTP API bound only to `127.0.0.1:8765`.
- Bearer-token authentication for project operations.
- File listing, reading and writing for a restricted set of project file extensions.
- Optional headless editor validation through a configured Godot executable.
- GitHub Actions workflow to publish a self-contained Windows x64 build.

## Not implemented yet

- ChatGPT-to-PC relay or remote MCP endpoint.
- Android companion.
- Installer, background service, automatic project discovery or GUI.
- Production security review. Treat this as a development prototype and use it only on projects you control.

## Requirements

- Windows 10/11 x64.
- A Godot 4.x project folder.
- Godot executable installed locally.
- .NET 8 SDK is needed only to build locally. GitHub Actions builds the published executable.

## Configuration

Set these Windows environment variables before starting the companion:

- `GODOT_PROJECT_ROOT`: absolute path to the Godot project folder (the folder containing `project.godot`).
- `GODOT_AI_TOKEN`: a random secret of at least 32 characters. Keep it private.
- `GODOT_EXECUTABLE`: absolute path to `Godot.exe`, used by the validation endpoint.

Example PowerShell session:

```powershell
$env:GODOT_PROJECT_ROOT = "C:\Games\MyGodotProject"
$env:GODOT_AI_TOKEN = "replace-with-a-long-random-secret"
$env:GODOT_EXECUTABLE = "C:\Godot\Godot.exe"
.\GodotAIStudio.Companion.exe
```

The service listens on `http://127.0.0.1:8765`. The `/health` endpoint is unauthenticated; all project endpoints require `Authorization: Bearer <token>`.

## API

- `GET /health` — health check.
- `GET /files` — list up to 2,000 supported project files.
- `GET /file?path=scripts/player.gd` — read a supported file (max 1 MB).
- `PUT /file` — write a supported file using JSON: `{"path":"scripts/player.gd","content":"..." }`.
- `POST /validate` — run Godot headless editor validation with fixed arguments (60-second timeout).

Allowed extensions: `.gd`, `.tscn`, `.tres`, `.godot`, `.gdshader`, `.cs`, `.json`, `.cfg`.

## Build

The workflow in `.github/workflows/build-windows.yml` runs on pushes to `main` that modify `src/**` or the workflow, and can also be started manually from the Actions tab. Download the generated artifact from a successful workflow run.

This prototype is **not yet connected to ChatGPT**. A separately designed and secured relay will be required for remote ChatGPT access. Android support will be developed and tested as a separate companion.
