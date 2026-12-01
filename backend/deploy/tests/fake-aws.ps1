# A stand-in for aws.exe in the deploy script tests: common.ps1 runs it when
# FRONTDESK_AWS_EXE points here. It never reaches AWS.
#
# Every call is appended to $env:FAKE_AWS_LOG as one JSON line: the arguments,
# and the contents of any file:// argument (so tests can check the JSON a script
# handed over). The answer comes from the first matching rule in
# $env:FAKE_AWS_RULES (see New-FakeAws in TestHelpers.ps1). A call no rule
# matches prints nothing and exits 0, which is what the real CLI does for a
# --query that finds nothing.
#
# It runs in the caller's process, so its stderr (Write-Error) arrives as an
# error record, as a native command's stderr does in Windows PowerShell 5.1.

$line = $args -join ' '
$files = @(foreach ($a in $args) {
        # Not Get-Content: 5.1's ConvertTo-Json writes its string as an object.
        if ("$a" -like 'file://*') { [IO.File]::ReadAllText("$a".Substring(7)) }
    })
Add-Content -Path $env:FAKE_AWS_LOG -Value (ConvertTo-Json -Compress -InputObject @{ line = $line; files = $files })

# ForEach-Object: in Windows PowerShell 5.1, ConvertFrom-Json passes a JSON
# array down the pipeline as one object, not one object per item.
$rules = @(Get-Content -Raw $env:FAKE_AWS_RULES | ConvertFrom-Json | ForEach-Object { $_ })
$rule = $rules | Where-Object { -not $_.used -and $line -match $_.match } | Select-Object -First 1
if (-not $rule) { exit 0 }

if ($rule.once) {
    $rule.used = $true
    Set-Content -Path $env:FAKE_AWS_RULES -Value (ConvertTo-Json -Depth 5 -InputObject $rules)
}
foreach ($out in @($rule.out)) { if ($null -ne $out) { "$out" } }
if ($rule.stderr) { Write-Error $rule.stderr }
exit [int]$rule.exit
