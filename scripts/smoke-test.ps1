param(
    [Parameter(Mandatory = $true)]
    [string]$ExecutablePath
)
$ErrorActionPreference = "Stop"
$root = Join-Path $env:RUNNER_TEMP "godot-ai-smoke-project"
New-Item -ItemType Directory -Force -Path $root | Out-Null
Set-Content -Path (Join-Path $root "project.godot") -Value "config_version=5"
$env:GODOT_PROJECT_ROOT = $root
$env:GODOT_AI_TOKEN = "smoke-test-token-0123456789-abcdefghijklmnopqrstuvwxyz"
Remove-Item Env:GODOT_EXECUTABLE -ErrorAction SilentlyContinue
$stdout = Join-Path $env:RUNNER_TEMP "godot-companion-smoke.stdout.log"
$stderr = Join-Path $env:RUNNER_TEMP "godot-companion-smoke.stderr.log"
$process = Start-Process -FilePath $ExecutablePath -PassThru -NoNewWindow -RedirectStandardOutput $stdout -RedirectStandardError $stderr
try {
    $ready = $false
    for ($i = 0; $i -lt 30; $i++) {
        if ($process.HasExited) { throw "Companion exited early. See $stderr" }
        try {
            $health = Invoke-RestMethod -Uri "http://127.0.0.1:8765/health" -TimeoutSec 2
            if ($health.status -eq "ok") { $ready = $true; break }
        } catch { Start-Sleep -Seconds 1 }
    }
    if (-not $ready) { throw "Companion did not become ready on port 8765." }
    $ui = Invoke-WebRequest -Uri "http://127.0.0.1:8765/" -UseBasicParsing
    if ($ui.StatusCode -ne 200 -or $ui.Content -notmatch "Godot AI Studio") { throw "Local browser UI did not load." }
    $unauthorized = $false
    try {
        Invoke-WebRequest -Uri "http://127.0.0.1:8765/files" -UseBasicParsing | Out-Null
    } catch {
        if ([int]$_.Exception.Response.StatusCode -eq 401) { $unauthorized = $true } else { throw }
    }
    if (-not $unauthorized) { throw "Protected endpoint did not reject a request without a token." }
    $headers = @{ Authorization = "Bearer $env:GODOT_AI_TOKEN" }
    $files = Invoke-RestMethod -Uri "http://127.0.0.1:8765/files" -Headers $headers
    if ($files -notcontains "project.godot") { throw "Project file listing failed." }
    $body = @{ path = "scripts/smoke.gd"; content = "extends Node # smoke test" } | ConvertTo-Json
    Invoke-RestMethod -Method Put -Uri "http://127.0.0.1:8765/file" -Headers $headers -ContentType "application/json" -Body $body | Out-Null
    $saved = Invoke-WebRequest -Uri "http://127.0.0.1:8765/file?path=scripts%2Fsmoke.gd" -Headers $headers -UseBasicParsing
    if ($saved.Content -notmatch "smoke test") { throw "File write/read round trip failed." }
    $blocked = $false
    try {
        Invoke-WebRequest -Uri "http://127.0.0.1:8765/file?path=..%2Foutside.gd" -Headers $headers -UseBasicParsing | Out-Null
    } catch {
        $code = [int]$_.Exception.Response.StatusCode
        if ($code -in @(400, 404)) { $blocked = $true } else { throw }
    }
    if (-not $blocked) { throw "Path traversal was not rejected." }
    Write-Host "Smoke tests passed: health, browser UI, authentication, listing, write/read, path traversal."
}
finally {
    if (-not $process.HasExited) {
        Stop-Process -Id $process.Id -Force
        $process.WaitForExit()
    }
}
