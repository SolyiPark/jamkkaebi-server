<#
  실기기 없이 PC 브라우저로 소셜 로그인해 토큰을 받고, 서버(EC2)가 제대로 도는지 차례로 확인한다.

  실행 (저장소 맨 위 폴더에서):
    .\tools\server-check\login-test.ps1
    .\tools\server-check\login-test.ps1 -Provider GOOGLE
    .\tools\server-check\login-test.ps1 -Server https://다른주소

  확인하는 것:
    1. /api/health 응답
    2. 운영에서 닫혀 있어야 할 문(/dev/token, Swagger) 이 404 인지
    3. 로그인 시작 주소가 https://<서버> 로 만들어지는지 (nginx 가 X-Forwarded-* 를 넘기는지)
    4. 브라우저 소셜 로그인 → 인계 코드 교환 → 토큰 (DB 쓰기)
    5. 토큰 없이 보호 API → 401, 토큰으로 보호 API → 200 (DB 읽기)
    6. 토큰 재발급 (Refresh 회전, DB 쓰기)

  토큰은 파일로 남기지 않는다. 끝나면 액세스 토큰(30분 유효)을 이 창의 $JamkkaebiToken 변수에 담는다.
  처음 로그인하면 운영 DB 에 그 소셜 계정으로 사용자가 하나 생긴다.
#>
param(
    [string]$Server = 'https://jamkkaebi.duckdns.org',
    [ValidateSet('KAKAO', 'GOOGLE')]
    [string]$Provider = 'KAKAO'
)

$ErrorActionPreference = 'Stop'
$Server = $Server.TrimEnd('/')
# 토큰을 주고받는 시험이라 https 서버만 받는다. http 면 아무 요청도 보내기 전에 멈춘다 (평문으로 토큰이 오가지 않게)
$serverUri = $null
if (-not [Uri]::TryCreate($Server, [UriKind]::Absolute, [ref]$serverUri) -or $serverUri.Scheme -ne 'https') {
    Write-Host "https 서버 주소만 받습니다: $Server  → 예: -Server https://jamkkaebi.duckdns.org" -ForegroundColor Red
    exit 1
}
# ValidateSet 은 대소문자를 가리지 않아 -Provider google 도 받는다. 서버의 AuthProvider 열거형은 대문자라 그대로 보내면 거절된다
$Provider = $Provider.ToUpperInvariant()
$results = New-Object System.Collections.Generic.List[object]

# 요청 하나를 보내고 상태 코드·본문(JSON 이면 객체)·걸린 시간을 돌려준다. 4xx/5xx 도 예외 없이 돌려준다.
# 본문은 UTF-8 로 직접 읽는다 — Windows PowerShell 5.1 은 charset 없는 JSON 의 한글을 깨뜨린다.
function Invoke-Api {
    param([string]$Method, [string]$Path, $Body, [string]$Token)

    $headers = @{}
    if ($Token) { $headers['Authorization'] = "Bearer $Token" }
    $params = @{
        Method             = $Method
        Uri                = "$Server$Path"
        Headers            = $headers
        UseBasicParsing    = $true
        MaximumRedirection = 0
        # 연결만 받고 응답이 없을 때 끝없이 기다리지 않게 (5.1 의 기본은 무한). 넘으면 아래 catch 에서 상태 0 으로 남는다
        TimeoutSec         = 30
    }
    if ($null -ne $Body) {
        $params['ContentType'] = 'application/json; charset=utf-8'
        $params['Body'] = [Text.Encoding]::UTF8.GetBytes(($Body | ConvertTo-Json -Compress))
    }

    $watch = [Diagnostics.Stopwatch]::StartNew()
    $status = 0
    $text = ''
    try {
        $resp = Invoke-WebRequest @params
        $status = [int]$resp.StatusCode
        $text = [Text.Encoding]::UTF8.GetString($resp.RawContentStream.ToArray())
    } catch {
        $r = $_.Exception.Response
        if ($null -ne $r) { $status = [int]$r.StatusCode }
        if ($_.ErrorDetails -and $_.ErrorDetails.Message) { $text = $_.ErrorDetails.Message }
        elseif ($status -eq 0) { $text = $_.Exception.Message }
    }
    $watch.Stop()

    $json = $null
    if ($text) { try { $json = $text | ConvertFrom-Json } catch { } }
    [pscustomobject]@{ Status = $status; Json = $json; Text = $text; Ms = $watch.ElapsedMilliseconds }
}

function Add-Check {
    param([string]$Name, [bool]$Pass, $Res, [string]$Note = '')
    $code = if ($Res -and $Res.Json -and $Res.Json.code) { $Res.Json.code } else { '' }
    $results.Add([pscustomobject]@{
        '결과' = if ($Pass) { 'OK' } else { '실패' }
        '확인' = $Name
        'HTTP' = if ($Res) { $Res.Status } else { '' }
        'code' = $code
        'ms'   = if ($Res) { $Res.Ms } else { '' }
        '비고' = $Note
    })
    $mark = if ($Pass) { '[OK]  ' } else { '[실패]' }
    $color = if ($Pass) { 'Green' } else { 'Red' }
    Write-Host "$mark $Name" -ForegroundColor $color -NoNewline
    if ($Res) { Write-Host "  (HTTP $($Res.Status) $code, $($Res.Ms)ms)" -NoNewline }
    if ($Note) { Write-Host "  $Note" -NoNewline }
    Write-Host ''
    if (-not $Pass -and $Res -and $Res.Text) {
        $snippet = $Res.Text
        if ($snippet.Length -gt 300) { $snippet = $snippet.Substring(0, 300) + '…' }
        Write-Host "       응답: $snippet" -ForegroundColor DarkGray
    }
}

function Show-Summary {
    Write-Host ''
    Write-Host '=== 요약 ===' -ForegroundColor Cyan
    $results | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
}

Write-Host "서버: $Server  /  로그인: $Provider" -ForegroundColor Cyan
Write-Host ''

# 1. 살아 있는지
$r = Invoke-Api GET '/api/health'
Add-Check '헬스 체크 /api/health' ($r.Status -eq 200) $r
if ($r.Status -eq 0) {
    Write-Host '서버에 닿지 않습니다. 주소·인증서·보안 그룹(443)을 먼저 확인하세요.' -ForegroundColor Red
    Show-Summary
    return
}

# 2. 운영에서 닫혀 있어야 할 문
$r = Invoke-Api POST '/dev/token'
Add-Check '개발용 토큰 /dev/token 이 막혀 있음' ($r.Status -eq 404) $r $(if ($r.Status -eq 200) { 'dev 프로필이 켜져 있습니다! 누구나 토큰을 받을 수 있습니다' } else { '' })
$r = Invoke-Api GET '/v3/api-docs'
Add-Check 'Swagger 문서가 꺼져 있음' ($r.Status -eq 404) $r

# 3. 토큰 없이 보호 API
$r = Invoke-Api GET '/api/users/me'
Add-Check '토큰 없이 /api/users/me → 401' ($r.Status -eq 401) $r

# 4. 로그인 시작. verifier 는 이 PC 에만 두고 해시만 보낸다 (Base64(SHA-256(verifier)), 44자).
$bytes = New-Object byte[] 32
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($bytes)
$rng.Dispose()
$verifier = [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')   # 43자
$sha = [Security.Cryptography.SHA256]::Create()
$verifierHash = [Convert]::ToBase64String($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($verifier)))
$sha.Dispose()

$r = Invoke-Api POST '/api/auth/login/start' @{ provider = $Provider; verifierHash = $verifierHash }
$authorizeUrl = if ($r.Json -and $r.Json.data) { $r.Json.data.authorizeUrl } else { $null }
Add-Check '로그인 시작 /api/auth/login/start' ($r.Status -eq 200 -and $authorizeUrl) $r
if (-not $authorizeUrl) { Show-Summary; return }

# 서버 주소와 같은 곳이고 https 여야 통과다. 아니면 브라우저 로그인·토큰 교환으로 넘어가지 않고 멈춘다
$sameOrigin = $authorizeUrl.StartsWith("$Server/", [StringComparison]::OrdinalIgnoreCase) `
        -and $authorizeUrl.StartsWith('https://', [StringComparison]::OrdinalIgnoreCase)
Add-Check '로그인 주소가 서버 주소(https)로 만들어짐' $sameOrigin $null $(if (-not $sameOrigin) { "받은 주소: $authorizeUrl  → nginx 에 proxy_set_header Host / X-Forwarded-Proto 가 있는지 보세요" } else { '' })
if (-not $sameOrigin) { Show-Summary; return }

# 5. 브라우저 왕복. 끝에 jamkkaebi://auth?code=... 로 돌아오는데 PC 에는 받을 앱이 없으므로 개발자 도구에서 주소를 꺼낸다.
try { Set-Clipboard -Value $authorizeUrl; $copied = $true } catch { $copied = $false }
Write-Host ''
Write-Host '--- 브라우저에서 로그인 ---' -ForegroundColor Yellow
Write-Host ' 1) 브라우저에서 새 탭을 열고 F12 → Network(네트워크) 탭 → "Preserve log(로그 보존)" 를 켭니다.'
if ($copied) { Write-Host ' 2) 주소창에 붙여 넣고 엽니다. (로그인 주소를 클립보드에 복사해 뒀습니다)' }
else { Write-Host " 2) 주소창에 이 주소를 넣고 엽니다: $authorizeUrl" }
Write-Host ' 3) 로그인·동의를 마치면 화면은 그대로이거나 "앱 열기" 창이 뜹니다. 열기는 누르지 않아도 됩니다.'
Write-Host " 4) Network 필터 칸에 'oauth2/code' 를 넣고(유형은 전체/All), 나온 줄('$($Provider.ToLower())?code=...' 또는 '$($Provider.ToLower())?state=...')을 누르고"
Write-Host '    Headers → Response Headers 의 location 값(jamkkaebi://auth?code=...)을 통째로 복사합니다.'
Write-Host ' 5) 아래에 붙여 넣습니다. 인계 코드는 60초 안에 써야 합니다. 늦으면 스크립트를 다시 돌리세요.'
Write-Host ''
$pasted = Read-Host 'location 값(또는 code 값)'
$pasted = "$pasted".Trim()

if ($pasted -match 'error=([^&\s]+)') {
    Add-Check '소셜 로그인 왕복' $false $null "서버가 error=$($Matches[1]) 로 돌려보냈습니다. docker compose logs api 에 사유가 남습니다"
    Show-Summary; return
}
$handoff = if ($pasted -match 'code=([^&\s]+)') { [uri]::UnescapeDataString($Matches[1]) } else { $pasted }
if (-not $handoff) { Add-Check '소셜 로그인 왕복' $false $null '붙여 넣은 값이 없습니다'; Show-Summary; return }

# 6. 인계 코드 교환 → 토큰 (사용자·Refresh 토큰을 DB 에 쓴다)
$r = Invoke-Api POST '/api/auth/exchange' @{ handoff = $handoff; verifier = $verifier; deviceLabel = 'PC 서버 점검' }
$data = if ($r.Json) { $r.Json.data } else { $null }
$ok = $r.Status -eq 200 -and $data -and $data.accessToken
Add-Check '인계 코드 교환 /api/auth/exchange' ([bool]$ok) $r $(if ($ok) { "닉네임 $($data.nickname), 친구코드 $($data.friendCode), 새 가입 $($data.newUser)" } elseif ($r.Json -and $r.Json.code -eq 'A008') { '코드가 만료(60초)됐거나 잘못 복사했습니다. 다시 돌리세요' } else { '' })
if (-not $ok) { Show-Summary; return }
$access = $data.accessToken
$refresh = $data.refreshToken

# 7. 토큰으로 보호 API (DB 읽기). 읽기만 하는 API 만 부른다.
foreach ($path in '/api/users/me', '/api/box', '/api/workbench', '/api/codex') {
    $r = Invoke-Api GET $path $null $access
    Add-Check "토큰으로 $path" ($r.Status -eq 200) $r
}

# 8. 재발급 (Refresh 회전, DB 쓰기)
$r = Invoke-Api POST '/api/auth/reissue' @{ refreshToken = $refresh; deviceLabel = 'PC 서버 점검' }
$new = if ($r.Json) { $r.Json.data } else { $null }
$ok = $r.Status -eq 200 -and $new -and $new.accessToken
Add-Check '토큰 재발급 /api/auth/reissue' ([bool]$ok) $r
if ($ok) { $access = $new.accessToken }

Show-Summary

# 점 실행(. .\tools\server-check\login-test.ps1)했다면 이 변수가 지금 창에 남는다. 클립보드는 명령을 복사하는 순간 덮이므로 믿지 않는다.
$global:JamkkaebiServer = $Server
$global:JamkkaebiToken = $access
Write-Host '액세스 토큰(30분 유효)을 $JamkkaebiToken 에 담았습니다. 이 창에서 다른 API 를 불러 볼 때 쓰세요.' -ForegroundColor Cyan
