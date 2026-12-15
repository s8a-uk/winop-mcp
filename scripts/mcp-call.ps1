# Minimal client that calls the MCP server (Stateless Streamable HTTP). usage: mcp-call.ps1 <url> <method> [paramsJson | @file] [outPng] [tokenPath]
# JSON arguments lose their quotes across shells, so they can be read from a file with @file
# The token defaults to %LOCALAPPDATA%\winop-mcp\token.txt. -TokenPath changes it. Passing an empty string sends no token (to check for 401)
param([string]$Url, [string]$Method, [string]$ParamsJson = '{}', [string]$OutPng = '', [string]$TokenPath = "$env:LOCALAPPDATA\winop-mcp\token.txt")
if ($ParamsJson.StartsWith('@')) { $ParamsJson = Get-Content -LiteralPath $ParamsJson.Substring(1) -Raw -Encoding UTF8 }
$body = [Text.Encoding]::UTF8.GetBytes(('{"jsonrpc":"2.0","id":1,"method":"' + $Method + '","params":' + $ParamsJson + '}'))
$h = @{ Accept = 'application/json, text/event-stream' }
if ($TokenPath) { $h.Authorization = 'Bearer ' + (Get-Content -LiteralPath $TokenPath -Raw).Trim() }
try {
    $r = Invoke-WebRequest -Uri $Url -Method Post -Headers $h -ContentType 'application/json; charset=utf-8' -Body $body -UseBasicParsing
    $text = [Text.Encoding]::UTF8.GetString($r.RawContentStream.ToArray())
    $data = ($text -split "`n" | Where-Object { $_ -like 'data:*' } | ForEach-Object { $_.Substring(5) }) -join ''
    if (-not $data) { $data = $text }
    if ($OutPng) {
        $j = $data | ConvertFrom-Json
        $img = $j.result.content | Where-Object type -eq 'image' | Select-Object -First 1
        if ($img) { [IO.File]::WriteAllBytes($OutPng, [Convert]::FromBase64String($img.data)); "image saved: $OutPng mime=$($img.mimeType) bytes=$([Convert]::FromBase64String($img.data).Length)" } else { $data }
    } else { "status=$($r.StatusCode) type=$($r.Headers['Content-Type'])"; $data }
} catch { "error: $($_.Exception.Message)"; exit 1 }
