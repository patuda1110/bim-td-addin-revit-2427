#requires -Version 5.1
[CmdletBinding(DefaultParameterSetName='Release')]
param(
    [Parameter(ParameterSetName='Release')][string]$ReleaseDirectory,
    [Parameter(ParameterSetName='Release')][string]$PublicKeyFile,
    [Parameter(ParameterSetName='Release')][string]$BootstrapInstaller,
    [Parameter(ParameterSetName='Release')][string]$BootstrapSha256,
    [Parameter(ParameterSetName='Release')][string]$UninstallSha256,
    [Parameter(ParameterSetName='Release')][Parameter(ParameterSetName='Source')][string]$SourceCheckout,
    [Parameter(ParameterSetName='Release')][switch]$VerifyOnly,
    [Parameter(ParameterSetName='Release')][switch]$CommitUpdate,
    [Parameter(ParameterSetName='Release')][Parameter(ParameterSetName='Source')][switch]$Release,
    [Parameter(ParameterSetName='Login',Mandatory=$true)][switch]$Login,
    [Parameter(ParameterSetName='Check',Mandatory=$true)][switch]$CheckAccess,
    [Parameter(ParameterSetName='Source',Mandatory=$true)][switch]$SourceOnly
)
$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false, $true)
$owner = 'patuda1110'
$repo = 'bim-td-addin-revit-2427'
$repoUrl = "https://github.com/$owner/$repo"
$guideName = 'Huong-dan-cai-bimTD-va-ket-noi-MCP.pdf'
$repoApi = "https://api.github.com/repos/$owner/$repo"
if ($PSCmdlet.ParameterSetName -eq 'Source' -and (!$SourceOnly -or !$Release)) { throw 'Chỉ đẩy mã nguồn khi có -SourceOnly -Release.' }
if (!$SourceCheckout -and $PSCmdlet.ParameterSetName -in 'Release','Source') { $SourceCheckout = Split-Path $PSScriptRoot -Parent }

function Get-PublisherCredential {
    # GCM filters accounts by the supplied username. Never invoke a generic Git credential helper.
    $missing = 'Chưa có phiên GitHub của patuda1110. Chạy Publish-GitHubRelease.ps1 -Login trên máy phát hành.'
    $accounts = @(git credential-manager github list --url https://github.com --no-ui)
    if ($LASTEXITCODE -or !($accounts -match '^\s*patuda1110\s*$')) { throw $missing }
    # Browser login stores the account under the host; a repository path selects a different store key.
    $inputRecord = "protocol=https`nhost=github.com`nusername=patuda1110`n`n"
    $previousInteractive = $env:GCM_INTERACTIVE
    $previousTrace = $env:GCM_TRACE
    try {
        $env:GCM_INTERACTIVE = 'never'
        $env:GCM_TRACE = '0'
        $reply = @($inputRecord | git -c credential.interactive=false credential-manager get --no-ui)
        if ($LASTEXITCODE) { throw $missing }
        $name = @($reply -cmatch '^username=')
        $password = @($reply -cmatch '^password=.+')
        if ($name.Count -ne 1 -or $name[0] -ine 'username=patuda1110' -or $password.Count -ne 1) { throw $missing }
        return [PSCredential]::new($owner, (ConvertTo-SecureString $password[0].Substring(9) -AsPlainText -Force))
    } finally {
        $reply = $null
        $password = $null
        $env:GCM_INTERACTIVE = $previousInteractive
        $env:GCM_TRACE = $previousTrace
    }
}

function Assert-PublisherAccess {
    $user = Invoke-GitHub GET 'https://api.github.com/user'
    if ($user.login -ine $owner) { throw 'Sai tài khoản GitHub. Cần đăng nhập patuda1110.' }
    $repository = Invoke-GitHub GET $repoApi
    if ($repository.id -ne 1477744880 -or $repository.owner.login -ine $owner -or
        $repository.full_name -cne "$owner/$repo" -or $repository.private -ne $false -or !$repository.permissions.push) {
        throw 'Kho công khai hoặc quyền ghi của patuda1110 không khớp.'
    }
}

function Get-Digest([byte[]]$Bytes) {
    $sha = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($sha.ComputeHash($Bytes)).Replace('-', '') }
    finally { $sha.Dispose() }
}

# Read the exact guide bytes committed alongside the product without PowerShell text conversion.
function Read-ReleaseDocument([string]$Commit, [string]$Name, [string]$Prefix) {
    $start = [Diagnostics.ProcessStartInfo]::new('git.exe', ('cat-file blob {0}:docs/{1}' -f $Commit, $Name))
    $start.WorkingDirectory = (Get-Item -LiteralPath $SourceCheckout).FullName
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $git = [Diagnostics.Process]::Start($start)
    $buffer = [IO.MemoryStream]::new()
    try {
        $git.StandardOutput.BaseStream.CopyTo($buffer)
        $git.WaitForExit()
        $bytes = $buffer.ToArray()
        if ($git.ExitCode -or $bytes.Length -lt $Prefix.Length -or [Text.Encoding]::ASCII.GetString($bytes, 0, $Prefix.Length) -cne $Prefix) {
            throw "Commit $Commit thiếu tệp hợp lệ trong docs/$Name."
        }
        return @{ Bytes=$bytes; Digest=(Get-Digest $bytes) }
    } finally { $buffer.Dispose(); $git.Dispose() }
}

function Read-SignedRelease {
    if ($PublicKeyFile) {
        $xml = [IO.File]::ReadAllText((Get-Item -LiteralPath $PublicKeyFile).FullName).Trim()
    } else {
        $source = Join-Path (Split-Path $PSScriptRoot -Parent) 'src\Addin\UpdateTrust.cs'
        $xml = [regex]::Match([IO.File]::ReadAllText($source), 'const\s+string\s+PublicKey\s*=\s*"(<RSAKeyValue>[^"]+</RSAKeyValue>)"').Groups[1].Value
    }
    if ($xml -cnotmatch '\A<RSAKeyValue><Modulus>[A-Za-z0-9+/=]+</Modulus><Exponent>[A-Za-z0-9+/=]+</Exponent></RSAKeyValue>\z') {
        throw 'Tệp khóa công khai không đúng định dạng RSA XML của bimTD.'
    }
    $indexPath = Join-Path $ReleaseDirectory 'latest.json'
    $index = [IO.File]::ReadAllBytes($indexPath)
    if ($index.Length -gt 65536) { throw 'latest.json vượt giới hạn của trình cập nhật.' }
    $envelope = $utf8.GetString($index) | ConvertFrom-Json
    $signed = [Convert]::FromBase64String($envelope.payload)
    $signature = [Convert]::FromBase64String($envelope.signature)
    $rsa = [Security.Cryptography.RSA]::Create()
    try {
        $rsa.FromXmlString($xml)
        if (!$rsa.VerifyData($signed, $signature, [Security.Cryptography.HashAlgorithmName]::SHA256,
                [Security.Cryptography.RSASignaturePadding]::Pkcs1)) { throw 'Chữ ký của latest.json không hợp lệ.' }
    } finally { $rsa.Dispose() }
    $manifest = $utf8.GetString($signed) | ConvertFrom-Json
    if ($manifest.product -cne 'BIM TD' -or $manifest.format -ne 1 -or !$manifest.builds) { throw 'Sai định dạng bản phát hành bimTD.' }
    $versions = @($manifest.builds | ForEach-Object { [string]$_.version } | Select-Object -Unique)
    if ($versions.Count -ne 1 -or $versions[0] -cnotmatch '^\d+\.\d+\.\d+(?:\.\d+)?$') {
        throw 'Các engine đã ký cần có cùng một phiên bản.'
    }
    $version = [version]$versions[0]
    $displayVersion = if ($version.Revision -eq 0) { $version.ToString(3) } else { $version.ToString() }

    # Retain the verified bytes so a concurrent rebuild cannot replace an upload.
    $assets = [ordered]@{}
    foreach ($build in $manifest.builds) {
        $digest = [string]$build.sha256
        if ($digest -cnotmatch '\A[A-F0-9]{64}\z') { throw 'Mã SHA-256 trong danh sách phát hành không hợp lệ.' }
        $name = $digest + '.dll'
        if ($assets.Contains($name)) { continue }
        $asset = Get-Item -LiteralPath (Join-Path $ReleaseDirectory $name)
        if (!$asset.Length -or $asset.Length -gt 32MB) { throw "Kích thước không hợp lệ: $name" }
        $bytes = [IO.File]::ReadAllBytes($asset.FullName)
        if ((Get-Digest $bytes) -cne $digest) { throw "Sai SHA-256: $name" }
        $assets[$name] = @{ Bytes = $bytes; Digest = $digest }
    }
    if ($BootstrapInstaller -or $BootstrapSha256) {
        if (!$BootstrapInstaller -or $BootstrapSha256 -notmatch '\A[A-F0-9]{64}\z') {
            throw 'Cần cung cấp cả bộ cài và mã SHA-256 đã kiểm tra của bộ cài.'
        }
        $installer = Get-Item -LiteralPath $BootstrapInstaller
        $bytes = [IO.File]::ReadAllBytes($installer.FullName)
        if ((Get-Digest $bytes) -ine $BootstrapSha256) { throw 'Sai SHA-256 của bộ cài.' }
        $uninstallBytes = [IO.File]::ReadAllBytes((Join-Path $installer.DirectoryName 'uninstall.exe'))
        if ($UninstallSha256 -notmatch '^[A-F0-9]{64}$' -or (Get-Digest $uninstallBytes) -ine $UninstallSha256) { throw 'Sai SHA-256 của uninstall.exe.' }
        if ($manifest.mcpSetupSha256) {
            $mcpBytes=[IO.File]::ReadAllBytes((Join-Path $installer.DirectoryName 'bimTD-MCP-Setup.exe'))
            if ((Get-Digest $mcpBytes) -cne $manifest.mcpSetupSha256) { throw 'MCP setup digest mismatch.' }
            $assets['bimTD-MCP-Setup.exe']=@{ Bytes=$mcpBytes; Digest=$manifest.mcpSetupSha256 }
        }
        $assets['uninstall.exe'] = @{ Bytes = $uninstallBytes; Digest = $UninstallSha256.ToUpperInvariant() }
        $assets['bimTD-Revit-2024-2027.exe'] = @{ Bytes = $bytes; Digest = $BootstrapSha256.ToUpperInvariant() }
    }
    $assets['latest.json'] = @{ Bytes = $index; Digest = (Get-Digest $index) }
    return [PSCustomObject]@{ Assets=$assets; Version=$displayVersion; Manifest=$manifest }
}

function Invoke-GitHub([string]$Method, [uri]$Uri, $Json, [byte[]]$Bytes, [switch]$AllowMissing) {
    if ($Uri.Scheme -cne 'https' -or !$Uri.IsDefaultPort -or $Uri.UserInfo -or $Uri.Host -notin @('api.github.com','uploads.github.com')) {
        throw 'Địa chỉ API GitHub không hợp lệ.'
    }
    $request = [Net.HttpWebRequest]::Create($Uri)
    $request.Method = $Method
    $request.AllowAutoRedirect = $false
    $request.Timeout = 120000
    $request.UserAgent = 'bimTD-Release-Publisher'
    $request.Accept = 'application/vnd.github+json'
    $request.Headers['X-GitHub-Api-Version'] = '2026-03-10'
    $request.Headers['Authorization'] = 'Bearer ' + $credential.GetNetworkCredential().Password
    if ($null -ne $Json) {
        $Bytes = $utf8.GetBytes(($Json | ConvertTo-Json -Compress))
        $request.ContentType = 'application/json'
    } elseif ($null -ne $Bytes) {
        $request.ContentType = if ($Uri.Query -eq '?name=latest.json') { 'application/json' } elseif ($Uri.Query -ceq "?name=$guideName") { 'application/pdf' } else { 'application/octet-stream' }
    }
    $response = $null
    try {
        if ($null -ne $Bytes) {
            $request.ContentLength = $Bytes.Length
            $stream = $request.GetRequestStream()
            try { $stream.Write($Bytes, 0, $Bytes.Length) } finally { $stream.Dispose() }
        }
        $response = $request.GetResponse()
        if ([int]$response.StatusCode -lt 200 -or [int]$response.StatusCode -gt 299) {
            throw "GitHub trả về HTTP $([int]$response.StatusCode)."
        }
        $reader = [IO.StreamReader]::new($response.GetResponseStream())
        try { $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
    } catch [Net.WebException] {
        $http = $_.Exception.Response
        if (!$http) { throw 'Không kết nối được với GitHub. Kiểm tra kết nối mạng rồi thử lại.' }
        $code = [int]$http.StatusCode
        $http.Dispose()
        if ($AllowMissing -and $code -eq 404) { return }
        throw "GitHub trả về HTTP $code khi gọi $Method $($Uri.AbsolutePath). Kiểm tra tài khoản và quyền của token."
    } finally { if ($response) { $response.Dispose() } }
}

function New-ChannelCommit([string]$Commit) {
    if ($signedRelease.Manifest.sourceCommit -cne $Commit -or $signedRelease.Manifest.setupSha256 -cne $BootstrapSha256 -or
        $signedRelease.Manifest.supportSha256 -cnotmatch '^[0-9A-F]{64}$') { throw 'The signed package does not match this commit.' }
    $entries = @{}
    $parentArgs = @()
    $previous = Invoke-GitHub GET "$repoApi/git/ref/heads/commit-builds" -AllowMissing
    if ($previous) {
        $parent = [string]$previous.object.sha
        git -C $SourceCheckout fetch --quiet --no-tags "$repoUrl.git" refs/heads/commit-builds
        if ($LASTEXITCODE -or (git -C $SourceCheckout rev-parse FETCH_HEAD) -cne $parent) { throw 'The commit channel changed. Retry the update.' }
        $parentArgs = @('-p',$parent)
        # Keep immutable files available to clients that already fetched an earlier index.
        $oldEntries = git -C $SourceCheckout ls-tree $parent
        if ($LASTEXITCODE) { throw 'Cannot read the existing commit channel.' }
        foreach ($entry in $oldEntries) { $entries[$entry.Split("`t")[1]] = $entry }
    }
    foreach ($key in $assets.Keys) {
        if ($key -ceq 'bimTD-Revit-2024-2027.exe') {
            $name = "$BootstrapSha256.exe"
            $file = $BootstrapInstaller
        } elseif ($key -ceq 'bimTD-MCP-Setup.exe' -or $key -ceq 'uninstall.exe') {
            $name=$key
            $file=Join-Path (Split-Path $BootstrapInstaller) $key
        } elseif ($key -ceq 'latest.json' -or $key.EndsWith('.dll')) {
            $name = $key
            $file = Join-Path $ReleaseDirectory $key
        } else { continue }
        $blob = git -C $SourceCheckout hash-object -w --no-filters -- $file
        if ($LASTEXITCODE -or $blob -cnotmatch '^[0-9a-f]{40}$') { throw "Cannot store $name." }
        $verifyBlob = git -C $SourceCheckout hash-object --no-filters -- $file
        if ($LASTEXITCODE -or $verifyBlob -cne $blob -or (Get-FileHash -LiteralPath $file).Hash -cne $assets[$key].Digest) { throw "Asset changed: $name" }
        $entries[$name] = "100644 blob $blob`t$name"
        if ($key -ceq 'bimTD-Revit-2024-2027.exe') { $entries[$key] = "100644 blob $blob`t$key" }
    }
    # mktree reads raw bytes. A PowerShell pipeline on Windows would append CR to every filename.
    $start = [Diagnostics.ProcessStartInfo]::new('git.exe','mktree')
    $start.WorkingDirectory = $SourceCheckout
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $lines = [Text.Encoding]::ASCII.GetBytes(($entries.Values -join "`n") + "`n")
        $process.StandardInput.BaseStream.Write($lines,0,$lines.Length)
        $process.StandardInput.Close()
        $tree = $process.StandardOutput.ReadToEnd().Trim()
        $process.WaitForExit()
        if ($process.ExitCode -or $tree -cnotmatch '^[0-9a-f]{40}$') { throw 'Cannot create commit channel tree.' }
    } finally { $process.Dispose() }
    git -C $SourceCheckout cat-file -e "${tree}:latest.json"
    if ($LASTEXITCODE) { throw 'Commit update tree has no latest.json.' }
    if ($previous -and (git -C $SourceCheckout rev-parse "${parent}^{tree}") -ceq $tree) { return $parent }
    $result = git -C $SourceCheckout -c user.name=bimTD -c user.email=build@bimtd.local commit-tree $tree @parentArgs -m "Verified build of $Commit"
    if ($LASTEXITCODE -or $result -cnotmatch '^[0-9a-f]{40}$') { throw 'Cannot create the verified build commit.' }
    return $result
}

function Publish-SourceCommit([string]$Commit, [string]$Channel) {
    $expectedRemote = 'https://github.com/patuda1110/bim-td-addin-revit-2427.git'
    if ((git -C $SourceCheckout remote get-url --push origin) -cne $expectedRemote) {
        throw 'Remote origin không trỏ đến đúng kho của patuda1110.'
    }
    $remoteRef = Invoke-GitHub GET "$repoApi/git/ref/heads/main"
    if ($Channel -or $remoteRef.object.sha -cne $Commit) {
        $remoteBase = [string]$remoteRef.object.sha
        git -C $SourceCheckout merge-base --is-ancestor $remoteBase $Commit
        if ($LASTEXITCODE) { throw 'Nhánh main trên GitHub đã đổi. Fetch và hợp nhất trước khi phát hành.' }
        $account = 'patuda1110:' + $credential.GetNetworkCredential().Password
        $auth = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($account))
        $previousPrompt = $env:GIT_TERMINAL_PROMPT
        $previousAskPass = $env:GIT_ASKPASS
        $previousSshAskPass = $env:SSH_ASKPASS
        $previousRedact = $env:GIT_TRACE_REDACT
        try {
            $env:GIT_TERMINAL_PROMPT = '0'
            $env:GIT_ASKPASS = $null
            $env:SSH_ASKPASS = $null
            $env:GIT_TRACE_REDACT = '1'
            $env:BTD_PUSH_AUTH_HEADER = 'Authorization: Basic ' + $auth
            $refspecs = @("${Commit}:refs/heads/main")
            if ($Channel) { $refspecs += "${Channel}:refs/heads/commit-builds" }
            git -C $SourceCheckout -c credential.helper= -c credential.interactive=false -c core.askPass= -c http.followRedirects=false -c http.extraHeader= --config-env=http.https://github.com/patuda1110/bim-td-addin-revit-2427.git.extraHeader=BTD_PUSH_AUTH_HEADER push --atomic $expectedRemote @refspecs
            if ($LASTEXITCODE) { throw 'Đẩy commit thất bại. Bản phát hành chưa được tạo.' }
        } finally {
            Remove-Item Env:BTD_PUSH_AUTH_HEADER -ErrorAction SilentlyContinue
            $env:GIT_TERMINAL_PROMPT = $previousPrompt
            $env:GIT_ASKPASS = $previousAskPass
            $env:SSH_ASKPASS = $previousSshAskPass
            $env:GIT_TRACE_REDACT = $previousRedact
            $account=$null
            $auth=$null
        }
        $remoteRef = Invoke-GitHub GET "$repoApi/git/ref/heads/main"
        if ($remoteRef.object.sha -cne $Commit) { throw 'Chưa xác minh được commit mới trên GitHub.' }
    }
}

function Find-Release {
    $page = 1
    do {
        $batch = @(Invoke-GitHub GET "$repoApi/releases?per_page=100&page=$page" | ForEach-Object { $_ })
        foreach ($item in $batch) { if ($item.tag_name -ceq $tag) { return $item } }
        $page++
    } while ($batch.Count -eq 100)
}

function Test-RemoteAssets([long]$Id) {
    $result = @{}
    $remoteList = Invoke-GitHub GET "$repoApi/releases/$Id/assets?per_page=100"
    foreach ($remote in $remoteList) {
        $name = [string]$remote.name
        if (!$assets.Contains($name) -or $remote.state -cne 'uploaded' -or $remote.digest -ine ('sha256:' + $assets[$name].Digest) -or
            $remote.size -ne $assets[$name].Bytes.Length -or $assets.Keys -cnotcontains $name) {
            throw "Tệp trên GitHub không khớp với bộ phát hành đã ký: $name. Hãy kiểm tra bản nháp trên GitHub."
        }
        $result[$name] = $true
    }
    return $result
}

if ($PSCmdlet.ParameterSetName -eq 'Release') {
    if (!$ReleaseDirectory) { throw 'Cần cung cấp -ReleaseDirectory.' }
    $ReleaseDirectory = (Get-Item -LiteralPath $ReleaseDirectory).FullName
    $signedRelease = Read-SignedRelease
    $assets = $signedRelease.Assets
    if ($BootstrapInstaller) {
        $guideCommit = git -C $SourceCheckout rev-parse --verify HEAD
        if ($LASTEXITCODE -or $guideCommit -cnotmatch '^[0-9a-f]{40}$') { throw 'Không xác định được commit của hướng dẫn PDF.' }
        $assets[$guideName] = Read-ReleaseDocument $guideCommit $guideName '%PDF-'
    }
    $indexHash = $assets['latest.json'].Digest
    $tag = 'bimtd-' + $indexHash.ToLowerInvariant()
    $releaseName = "bimTD $($signedRelease.Version) · Revit 2024–2027"
    Write-Host "Đã xác minh chỉ mục có chữ ký và toàn bộ $($assets.Count - 1) tệp đi kèm."
    if ($VerifyOnly -or (!$Release -and !$CommitUpdate)) { return }
    if (!$BootstrapInstaller) { throw 'Bản phát hành cần có bộ cài .exe và SHA-256 đã kiểm tra.' }
}
if ($Login) {
    git credential-manager github login --url https://github.com --username patuda1110 --browser
    if ($LASTEXITCODE) { throw 'Đăng nhập GitHub qua trình duyệt chưa hoàn tất.' }
}
if (!$CheckAccess -and !$Login) {
    if (!$Release -and !$CommitUpdate) { throw 'Specify the commit update or release operation.' }
    $branch = git -C $SourceCheckout branch --show-current
    if ($LASTEXITCODE -or $branch -cne 'main') { throw 'Hãy dùng nhánh main trong checkout của bimTD.' }
    $dirty = git -C $SourceCheckout status --porcelain
    if ($LASTEXITCODE -or $dirty) { throw 'Hãy commit các thay đổi trước khi phát hành.' }
    $commit = git -C $SourceCheckout rev-parse HEAD
    if ($LASTEXITCODE -or $commit -cnotmatch '^[0-9a-f]{40}$') { throw 'Không xác định được commit phát hành.' }
}

if ($Release -and !$SourceOnly -and $commit -cne $guideCommit) {
    throw 'Checkout đã thay đổi trong lúc kiểm tra các tệp phát hành.'
}

[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$credential = Get-PublisherCredential
try {
    Assert-PublisherAccess
    Write-Host "Tài khoản GitHub: $owner"
    Write-Host "Kho công khai: $repoUrl"
    if ($Login -or $CheckAccess) { return }
    Write-Host "Commit mã nguồn: $commit"
    if ($CommitUpdate) {
        $channel = New-ChannelCommit $commit
        Publish-SourceCommit $commit $channel
        $ref = Invoke-GitHub GET "$repoApi/git/ref/heads/commit-builds"
        if ($ref.object.sha -cne $channel) { throw 'GitHub did not confirm the commit update.' }
        Write-Host "Signed commit update $commit is on commit-builds ($channel)."
        return
    }
    Publish-SourceCommit $commit
    if ($SourceOnly) { return }
    Write-Host "Tag: $tag"
    Write-Host ('Tệp công khai: ' + ($assets.Keys -join ', '))
    $githubRelease = Find-Release
    if (!$githubRelease) {
        $download = "$repoUrl/releases/download/$tag"
        $releaseBody = @(
            "**[Tải bimTD cho Revit 2024–2027 (.exe)]($download/bimTD-Revit-2024-2027.exe)** · [Hướng dẫn cài đặt (PDF)]($download/$guideName)"
            ""
            "Đóng Revit, chạy bộ cài và tích các năm cần cài mới hoặc cài đè. Nhập mật khẩu ghi dưới ô nhập. Bấm biểu tượng mắt để xem hoặc ẩn mật khẩu rồi bấm **Install**."
            ""
            "Đã có bimTD? Mở **bimTD → About → Update** trong Revit để cập nhật."
            ""
            "Bộ cài đã có MCP. Vào **bimTD → About → MCP Server**, chọn **Set Up** cho ứng dụng AI, bật server và mở lại ứng dụng."
            ""
            "[Xem các công cụ]($repoUrl/tree/$commit/docs/ui) · [Cài riêng MCP]($download/bimTD-MCP-Setup.exe) · [Gỡ cài đặt]($download/uninstall.exe) · [Mã nguồn]($repoUrl/tree/$commit)"
        ) -join [Environment]::NewLine
        try {
            $githubRelease = Invoke-GitHub POST "$repoApi/releases" @{ tag_name=$tag; target_commitish=$commit; name=$releaseName; body=$releaseBody; draft=$true; prerelease=$false }
        } catch { throw "$($_.Exception.Message) Kho cần có ít nhất một commit, ví dụ README trên nhánh mặc định." }
    }
    if ($githubRelease.tag_name -cne $tag -or $githubRelease.prerelease -or [long]$githubRelease.id -lt 1) { throw 'Thông tin bản phát hành trên GitHub không khớp.' }
    if ($githubRelease.target_commitish -cne $commit) { throw 'Bản phát hành này thuộc commit khác. Giữ nguyên tag cũ.' }
    $id = [long]$githubRelease.id
    $found = Test-RemoteAssets $id
    foreach ($name in $assets.Keys) {
        if ($found.ContainsKey($name)) { continue }
        if (!$githubRelease.draft) { throw 'Bản đã công khai còn thiếu tệp. Kiểm tra bản phát hành trên GitHub.' }
        $uploadUri = "https://uploads.github.com/repos/$owner/$repo/releases/$id/assets?name=$name"
        $null = Invoke-GitHub POST $uploadUri -Bytes $assets[$name].Bytes
    }
    $found = Test-RemoteAssets $id
    if ($found.Count -ne $assets.Count) { throw 'Bản nháp còn thiếu tệp. Hãy chạy lại để tiếp tục.' }
    if ($githubRelease.draft) {
        $result = Invoke-GitHub PATCH "$repoApi/releases/$id" @{ draft=$false; make_latest='true' }
        if ($result.draft -or [long]$result.id -ne $id) { throw 'GitHub chưa xác nhận bản phát hành công khai.' }
    }
    Write-Host "Bản phát hành: $repoUrl/releases/tag/$tag"
} finally { $credential.Password.Dispose(); $credential = $null }

# A separate anonymous client checks the same stable URL used by Revit.
$client = [Net.WebClient]::new()
$client.Headers['User-Agent'] = 'bimTD-Release-Check'
try {
    $matched = $false
    for ($attempt = 0; $attempt -lt 3; $attempt++) {
        try {
            $publicIndex = $client.DownloadData("$repoUrl/releases/latest/download/latest.json")
            $matched = (Get-Digest $publicIndex) -ceq $indexHash
        } catch [Net.WebException] {}
        if ($matched) { break }
        if ($attempt -lt 2) { Start-Sleep -Seconds 3 }
    }
    if (!$matched) { throw 'Chưa xác minh được latest.json tại địa chỉ công khai. Hãy kiểm tra bản Latest trên GitHub rồi chạy lại.' }
} finally { $client.Dispose() }
Write-Host "Địa chỉ kho cập nhật: $repoUrl"
if ($BootstrapInstaller) { Write-Host "Bộ cài: $repoUrl/releases/download/$tag/bimTD-Revit-2024-2027.exe" }
$addressFile = Join-Path (Split-Path $ReleaseDirectory -Parent) 'Dia-chi-cap-nhat.txt'
[IO.File]::WriteAllText($addressFile, $repoUrl + [Environment]::NewLine, [Text.UTF8Encoding]::new($false))
Write-Host "Đã lưu địa chỉ vào $addressFile"
