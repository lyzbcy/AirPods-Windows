$ErrorActionPreference='Stop'
$path=Join-Path (Split-Path $PSScriptRoot) 'scripts/background-worker.ps1'
$tokens=$null;$errors=$null
$ast=[System.Management.Automation.Language.Parser]::ParseFile($path,[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Worker parse error'}
$fn=$ast.Find({param($n) $n -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'Send-Relay'},$true)
Invoke-Expression $fn.Extent.Text
$script:reads=0;$script:sent=$null;$script:reply='ok'
function Get-AdapterTimeoutSummary {$script:reads++; 'fixture adapter summary'}
function Invoke-RestMethod {param($Uri,$Method,$ContentType,$Body,$TimeoutSec,$MaximumRedirection) $script:sent=[Text.Encoding]::UTF8.GetString($Body)|ConvertFrom-Json; @{status=$script:reply}}
function Check($name,$ok){if(!$ok){throw "FAIL $name"};"PASS $name"}
$url='https://111.231.25.152:8443/airpods-feedback/feedback'
$p=[IO.Path]::GetTempFileName()
try {
  [IO.File]::WriteAllText($p,'fixture log')
  $a=@{payload=@{markdown=@{content='AirPodsBuddy v1.9.77 fixture'}};logPath=$p}
  $r=Send-Relay $url $a $false
  Check 'relay_no_attachment_without_consent' ($r -eq 'ok' -and $script:reads -eq 0 -and !$script:sent.PSObject.Properties['attachment'])
  $r=Send-Relay $url $a $true
  Check 'relay_attachment_with_consent' ($r -eq 'ok' -and $script:reads -eq 1 -and $script:sent.attachment -match 'fixture log' -and $script:sent.attachment -match 'fixture adapter summary')
  $script:reply='nofile'; $r=Send-Relay $url $a $true
  Check 'relay_partial_receipt_preserved' ($r -eq 'nofile')
  $script:reply='ok'; $a.logPath=''; $r=Send-Relay $url $a $true
  Check 'relay_missing_attachment_not_reported_as_sent' ($r -eq 'nofile' -and !$script:sent.PSObject.Properties['attachment'])
  $rejected=$false;try{Send-Relay 'https://example.invalid' $a $false}catch{$rejected=$true}
  Check 'relay_destination_fixed' $rejected
}finally{Remove-Item -LiteralPath $p -Force}
