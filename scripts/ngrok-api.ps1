$ngrok = Join-Path $env:LOCALAPPDATA "Programs\ngrok\ngrok.exe"
if (-not (Test-Path $ngrok)) {
    $ngrok = Join-Path $env:LOCALAPPDATA "Microsoft\WinGet\Packages\Ngrok.Ngrok_Microsoft.Winget.Source_8wekyb3d8bbwe\ngrok.exe"
}
if (-not (Test-Path $ngrok)) {
    Write-Error "ngrok.exe not found."
    exit 1
}
& $ngrok http 5288 --log=stdout
