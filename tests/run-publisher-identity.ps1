#requires -Version 5.1
$ErrorActionPreference = 'Stop'
$publisher = Join-Path (Split-Path $PSScriptRoot -Parent) 'scripts\Publish-GitHubRelease.ps1'
$parseErrors = $null
$ast = [Management.Automation.Language.Parser]::ParseFile($publisher, [ref]$null, [ref]$parseErrors)
if ($parseErrors) { throw 'Publisher parse failed.' }
foreach ($name in 'Get-PublisherCredential','Assert-PublisherAccess') {
    $definition = $ast.Find({
        param($node)
        $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq $name
    }, $false)
    . ([scriptblock]::Create($definition.Extent.Text))
}

$owner = 'patuda1110'
$repo = 'bim-td-addin-revit-2427'
$repoApi = "https://api.github.com/repos/$owner/$repo"
$accounts = @('github.com:', '  other-account')
$gcmUser = $owner
$gcmRead = 0
function git {
    $global:LASTEXITCODE = 0
    if ($args -contains 'list') { return $accounts }
    if ($args -notcontains 'get' -or $args -notcontains '--no-ui' -or $env:GCM_INTERACTIVE -ne 'never') {
        throw 'Unexpected credential operation.'
    }
    $request = $input | Out-String
    if ($request -notmatch '(?m)^username=patuda1110\r?$' -or $request -notmatch '(?m)^host=github.com\r?$' -or $request -match '(?m)^path=') {
        throw 'Credential read was not limited to the owner and host.'
    }
    $script:gcmRead++
    return @("username=$gcmUser", 'password=test-only')
}
function Expect-Rejection([scriptblock]$Command, [string]$MessagePattern) {
    try { & $Command } catch {
        if ($_.Exception.Message -notmatch $MessagePattern) { throw }
        return
    }
    throw 'Operation unexpectedly succeeded.'
}

Expect-Rejection { Get-PublisherCredential } '-Login'
if ($gcmRead -ne 0) { throw 'Another account was queried.' }
$accounts += '  patuda1110'
$gcmUser = 'other-account'
Expect-Rejection { Get-PublisherCredential } '-Login'
$gcmUser = $owner
$cred = Get-PublisherCredential
if ($cred.UserName -cne $owner -or $cred.Password.Length -ne 9 -or $gcmRead -ne 2) { throw 'Wrong GCM credential.' }
$cred.Password.Dispose()

$login = 'other-account'
$repository = @{id=1477744880; owner=@{login=$owner}; full_name="$owner/$repo"; private=$false; permissions=@{push=$true}}
$repoChecks = 0
function Invoke-GitHub($Method, $Uri) {
    if ($Method -cne 'GET') { throw 'Identity check attempted a write.' }
    if ($Uri -ceq 'https://api.github.com/user') { return @{ login=$login } }
    if ($Uri -cne $repoApi) { throw 'Queried an unexpected repository.' }
    $script:repoChecks++
    return $repository
}
Expect-Rejection { Assert-PublisherAccess } 'patuda1110'
if ($repoChecks) { throw 'Wrong account reached repository verification.' }
$login = $owner
Assert-PublisherAccess
$repository.id = 42
Expect-Rejection { Assert-PublisherAccess } 'patuda1110'
$repository.id = 1477744880
$repository.private = $true
Expect-Rejection { Assert-PublisherAccess } 'patuda1110'
$repository.private = $false
$repository.permissions.push = $false
Expect-Rejection { Assert-PublisherAccess } 'patuda1110'
$repository.permissions.push = $true
$repository.full_name = "$owner/BIM-TD-Updates"
Expect-Rejection { Assert-PublisherAccess } 'patuda1110'

# Exercise script dispatch with in-memory Git and HTTP responses. No push or asset upload leaves the test.
$repository.full_name = "$owner/$repo"
$testCommit = 'a' * 40
$script:requests = @()
$script:gitCalls = @()
$http = $ast.Find({
    param($node)
    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq 'Invoke-GitHub'
}, $false)
$responseFixture = @'
function Invoke-GitHub($Method, $Uri) {
    $script:requests += "$Method $Uri"
    if ($Method -cne 'GET') { throw 'Unexpected GitHub write.' }
    if ($Uri -ceq 'https://api.github.com/user') { return @{ login=$owner } }
    if ($Uri -ceq $repoApi) { return $repository }
    if ($Uri -ceq "$repoApi/git/ref/heads/main") { return @{ object=@{sha=$testCommit} } }
    throw 'Unexpected GitHub request.'
}
'@
$entry = [scriptblock]::Create($ast.Extent.Text.Replace($http.Extent.Text, $responseFixture))
function git {
    $global:LASTEXITCODE = 0
    $script:gitCalls += ($args -join ' ')
    if ($args -contains 'login') { return }
    if ($args -contains 'list') { return 'patuda1110' }
    if ($args -contains 'get') { return @('username=patuda1110','password=test-only') }
    if ($args -contains 'branch') { return 'main' }
    if ($args -contains 'status') { return }
    if ($args -contains 'rev-parse') { return $testCommit }
    if ($args -contains 'remote') { return 'https://github.com/patuda1110/bim-td-addin-revit-2427.git' }
    throw 'Unexpected Git operation.'
}
$readSigned = $ast.Find({
    param($node)
    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq 'Read-SignedRelease'
}, $false)
$verified = "function Read-SignedRelease { return @{ Assets=@{ 'latest.json'=@{ Digest='TEST' } }; Version='1.0.0' } }"
$offline = [scriptblock]::Create($entry.ToString().Replace($readSigned.Extent.Text, $verified))
& $offline -ReleaseDirectory $PSScriptRoot -SourceCheckout $PSScriptRoot
& $offline -ReleaseDirectory $PSScriptRoot -SourceCheckout $PSScriptRoot -Release -VerifyOnly
Expect-Rejection { & $entry -Login:$false } '-Release'
Expect-Rejection { & $entry -SourceOnly -SourceCheckout $PSScriptRoot } '-Release'
if ($requests.Count -or $gitCalls.Count) { throw 'Source-only reached Git or GitHub without Release.' }
& $entry -Login
if ($requests.Count -ne 2 -or $requests -match '/git/ref|/releases' -or $gitCalls -match 'push|rev-parse') {
    throw 'Login entered the release workflow.'
}
$script:requests = @()
& $entry -Release -SourceOnly -SourceCheckout $PSScriptRoot
if ($requests.Count -ne 3 -or $requests[-1] -cne "GET $repoApi/git/ref/heads/main") {
    throw 'Source-only did not verify the main branch.'
}
# Run the orchestrator from a disposable, already-prepared checkout and intercept its publisher.
$fixture = [IO.Directory]::CreateDirectory((Join-Path ([IO.Path]::GetTempPath()) ('bimtd-release-gate-' + [guid]::NewGuid().ToString('N')))).FullName
try {
    $fixtureScripts = [IO.Directory]::CreateDirectory((Join-Path $fixture 'scripts')).FullName
    $complete = Join-Path $fixtureScripts 'Complete-ProductRelease.ps1'
    Copy-Item -LiteralPath (Join-Path (Split-Path $publisher -Parent) 'Complete-ProductRelease.ps1') -Destination $complete
    [IO.File]::WriteAllText((Join-Path $fixtureScripts 'Get-ProductVersion.ps1'), 'param([switch]$CheckOnly)' + [Environment]::NewLine + "'1.0.0.0'")
    $spy = 'param($SourceCheckout,$ReleaseDirectory,$BootstrapInstaller,$BootstrapSha256,$UninstallSha256,[switch]$VerifyOnly,[switch]$Release)' +
        [Environment]::NewLine + 'if ($VerifyOnly) { "verified" } elseif ($Release) { "published" } else { throw "Publisher called without a mode." }'
    [IO.File]::WriteAllText((Join-Path $fixtureScripts 'Publish-GitHubRelease.ps1'), $spy)
    $work = Join-Path $fixture $testCommit
    $folder = [IO.Directory]::CreateDirectory((Join-Path $work 'source\installer')).FullName
    $setup = Join-Path $folder 'bimTD-Revit-2024-2027.exe'
    [IO.File]::WriteAllText($setup, 'fixture')
    [IO.File]::WriteAllText((Join-Path $work 'verified-installer.sha256'), (Get-FileHash -LiteralPath $setup).Hash)
    [IO.File]::WriteAllText((Join-Path $work 'verified-uninstall.sha256'), (Get-FileHash -LiteralPath $setup).Hash)
    $local = @(& $complete -Cache $fixture)
    $prepared = @(& $complete -PrepareOnly -Cache $fixture)
    $published = @(& $complete -Release -Cache $fixture)
    if ($local[0] -cne 'verified' -or $prepared[0] -cne 'verified' -or
        $local -contains 'published' -or $prepared -contains 'published' -or
        $published[0] -cne 'verified' -or $published[1] -cne 'published') {
        throw 'Orchestrator did not enforce explicit release authorization.'
    }
} finally {
    $temp = [IO.Path]::GetTempPath().TrimEnd('\')
    if ([IO.Path]::GetDirectoryName($fixture) -ine $temp -or [IO.Path]::GetFileName($fixture) -notmatch '^bimtd-release-gate-[0-9a-f]{32}$') {
        throw 'Unexpected fixture path.'
    }
    Remove-Item -LiteralPath $fixture -Recurse -Force
}
Write-Output 'Verified account-scoped login, repository identity, explicit release authorization and source-only dispatch.'
