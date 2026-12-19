# Brings src/Dungaw.Core/Data/suffixes.txt up to date with the Public Suffix List
# (publicsuffix.org), which decides where one site ends and another begins
# (Domains.Site): news.bbc.co.uk belongs to bbc.co.uk, alice.github.io is a site
# of its own. Run it now and then, and commit the result; Dungaw fetches nothing
# for this at run time.
#
# Comments are left out, names are written in punycode (as Dungaw sees hosts),
# and the list's MPL-2.0 notice is kept at the top.
#
#   pwsh tools/update-suffixes.ps1

$ErrorActionPreference = 'Stop'
$source = 'https://publicsuffix.org/list/public_suffix_list.dat'
$target = Join-Path $PSScriptRoot '..\src\Dungaw.Core\Data\suffixes.txt'

$text = (Invoke-WebRequest -Uri $source -UseBasicParsing).Content
if ($text -is [byte[]]) { $text = [Text.Encoding]::UTF8.GetString($text) }
if ($text -notmatch '===BEGIN ICANN DOMAINS===' -or $text -notmatch '===BEGIN PRIVATE DOMAINS===') {
    throw "That doesn't look like the Public Suffix List."
}

$idn = [Globalization.IdnMapping]::new()
$rules = [Collections.Generic.List[string]]::new()
foreach ($line in $text -split "`n") {
    $rule = ($line.Trim() -split '\s')[0]
    if ($rule.Length -eq 0 -or $rule.StartsWith('//')) { continue }
    $prefix = ''
    if ($rule.StartsWith('!')) { $prefix = '!'; $rule = $rule.Substring(1) }
    if ($rule.StartsWith('*.')) { $prefix += '*.'; $rule = $rule.Substring(2) }
    $rules.Add($prefix + $idn.GetAscii($rule).ToLowerInvariant())
}
if ($rules.Count -lt 5000) { throw "Only $($rules.Count) rules: not writing that." }

$header = @(
    '// This Source Code Form is subject to the terms of the Mozilla Public'
    '// License, v. 2.0. If a copy of the MPL was not distributed with this'
    '// file, You can obtain one at https://mozilla.org/MPL/2.0/.'
    '//'
    "// The Public Suffix List, from $source,"
    "// fetched $(Get-Date -Format 'yyyy-MM-dd') by tools/update-suffixes.ps1: comments left out, names in punycode."
)
New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
[IO.File]::WriteAllText((Resolve-Path (Split-Path $target)).Path + '\suffixes.txt', (($header + $rules) -join "`n") + "`n", [Text.UTF8Encoding]::new($false))
Write-Host "$($rules.Count) rules written to src/Dungaw.Core/Data/suffixes.txt"
