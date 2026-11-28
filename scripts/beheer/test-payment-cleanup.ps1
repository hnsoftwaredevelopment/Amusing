$ErrorActionPreference='Stop'
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $PSScriptRoot 'verify-payment-roles-dev.ps1'),[ref]$tokens,[ref]$errors)
if($errors.Count){throw 'Invalid helper syntax'}
$outer=$ast.EndBlock.Statements|Where-Object {$_ -is [Management.Automation.Language.TryStatementAst]}|Select-Object -First 1
$cleanup=[scriptblock]::Create('try {} finally '+$outer.Finally.Extent.Text)
$username='payment-synthetic';$name='TIJDELIJK KAN146 synthetic'
function npx.cmd {}
function Sql([string]$sql){
 $script:calls.Add($sql)
 if($sql.StartsWith('SELECT zanggroep_id')){return 101}
 if($sql.StartsWith('SELECT user_id')){return 202}
 if($script:failGroup -and $sql.Contains('DELETE FROM mijn_audit_log')){throw 'Synthetic group cleanup failure'}
}
foreach($failure in @($false,$true)){
 $runtime=Join-Path $env:TEMP ('payment-cleanup-'+[guid]::NewGuid().ToString('N')+'.js')
 [IO.File]::WriteAllText($runtime,'synthetic')
 $admin=0;$group=0;$script:calls=[Collections.Generic.List[string]]::new();$script:failGroup=$failure
 $caught=$null
 try{& $cleanup}catch{$caught=$_.Exception.Message}
 if(Test-Path -LiteralPath $runtime){throw 'Temporary file was not removed'}
 if($script:calls.Count -ne 4){throw 'Expected both lookups and deletes after lost INSERT responses'}
 if(!$script:calls[1].Contains("naam='$name'") -or !$script:calls[3].Contains("username='$username'")){throw 'Missing identity guard'}
 if($failure -and $caught -ne 'Synthetic group cleanup failure'){throw 'Failure not preserved'}
 if(!$failure -and $caught){throw $caught}
}
'Payment cleanup tests passed for lost IDs and group cleanup failure; no browser or database used.'
