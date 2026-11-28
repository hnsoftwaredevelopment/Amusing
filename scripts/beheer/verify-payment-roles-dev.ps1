$ErrorActionPreference='Stop'
$key=Join-Path $env:USERPROFILE '.ssh/id_ed25519_amusing_codex'
$server='herbert@amusing-vps.amusing-hengelo.nl'
function Sql([string]$sql){$result=$sql|ssh -i $key $server 'sudo mysql -N amusingdev';if($LASTEXITCODE){throw 'Dev fixture SQL failed'};return $result}
$tag=[guid]::NewGuid().ToString('N').Substring(0,10)
$username="payment-$tag";$name="TIJDELIJK KAN146 $tag";$password=[guid]::NewGuid().ToString('N')
$runtime=Join-Path $env:TEMP "payment-$tag.js";$admin=0;$group=0
try{
 $php=@'
php -r '$pw=trim(stream_get_contents(STDIN)); echo password_hash($pw, PASSWORD_BCRYPT);'
'@
 $hash=$password|ssh -i $key $server $php
 if($LASTEXITCODE -or !$hash.StartsWith('$2')){throw 'Password hashing failed'}
 $admin=Sql "INSERT INTO ah_beheer(username,password,role,PasswordHash) VALUES('$username','','admin','$hash');SELECT LAST_INSERT_ID();"
 $group=Sql "INSERT INTO ah_zanggroepen(naam,standplaats,land,genre_id,beschrijving,rekeningnr,actief) VALUES('$name','Test','NL',1,'','',1);SELECT LAST_INSERT_ID();"
 $festival=Sql 'SELECT festival_id FROM ah_festivals WHERE festivaldatum>=CURDATE() ORDER BY festivaldatum DESC,festival_id DESC LIMIT 1;'
 if(!$festival){throw 'No future edition available'}
 $null=Sql "INSERT INTO ah_inschrijvingen(festival_id,zanggroep_id,aantal_deelnemers,podiumsoort,ingeschreven,wachtlijst,beschikbaar_van,beschikbaar_tot) VALUES($festival,$group,20,'A',NOW(),0,'12:00','17:00');"
 $null=npx.cmd --yes --package @playwright/cli playwright-cli --session=payment-roles open https://dev.beheer.amusing-hengelo.nl/login
 foreach($role in @('admin','Penningmeester','algemeen')){
  $null=Sql "UPDATE ah_beheer SET role='$role' WHERE user_id=$admin AND username='$username';"
  $fixture=@{username=$username;password=$password;name=$name;group=$group;role=$role}|ConvertTo-Json -Compress
  $code=@'
async page => {
 const f=FIXTURE, base='https://dev.beheer.amusing-hengelo.nl';
 const allowed=f.role!=='algemeen';
 await page.context().clearCookies();await page.goto(base+'/login');
 await page.locator('input[name=username]').fill(f.username);await page.locator('input[name=password]').fill(f.password);
 await page.getByRole('button',{name:'Inloggen',exact:true}).click();await page.waitForURL(base+'/');
 await page.goto(base+'/Maintenance-Subscriptions');await page.getByPlaceholder('Zoek',{exact:true}).waitFor();await page.waitForTimeout(2000);
 await page.getByPlaceholder('Zoek',{exact:true}).fill(f.name);await page.waitForTimeout(1000);
 const row=page.getByRole('row').filter({hasText:f.name}), payment=row.getByTitle('Betaaldatum en bedrag wijzigen',{exact:true});
 if(await payment.count()!==(allowed?1:0))throw new Error('Incorrect payment action for '+f.role);
 if(allowed){
  await payment.click();await page.locator('#registration-amount').waitFor();
  if(!await page.locator('#registration-amount').isEnabled())throw new Error('Payment input disabled');
  await page.locator('#registration-amount').fill(f.role==='admin'?'80':'35');
  await page.locator('#registration-paid').fill(f.role==='admin'?'2026-11-28':'2026-11-27');
  await page.getByRole('button',{name:'Opslaan',exact:true}).click();await page.locator('#registration-amount').waitFor({state:'detached'});
 }else if(!await row.getByText('35,00',{exact:true}).isVisible())throw new Error('Readonly amount missing');
 await page.goto(base+'/Maintenance-Groups?groupId='+f.group);
 await page.getByRole('tab',{name:'Inschrijvingen',exact:true}).waitFor();await page.waitForTimeout(1800);
 await page.waitForFunction(name=>Array.from(document.querySelectorAll('input')).some(input=>input.value===name),f.name);
 await page.getByRole('tab',{name:'Inschrijvingen',exact:true}).click();await page.waitForTimeout(600);
 const groupPayment=page.getByTitle('Betaaldatum en bedrag wijzigen',{exact:true});
 if(allowed)await groupPayment.waitFor({state:'visible'});
 else await page.getByText('35,00',{exact:true}).waitFor();
 if(await groupPayment.count()!==(allowed?1:0))throw new Error('Incorrect group payment action for '+f.role+'; count='+await groupPayment.count());
 if(allowed){await groupPayment.click();await page.locator('#registration-amount').waitFor();await page.getByRole('button',{name:'Annuleren',exact:true}).click();}
 else if(!await page.getByText('35,00',{exact:true}).isVisible())throw new Error('Group readonly amount missing');
 return {role:f.role,bothGrids:true,editable:allowed};
}
'@
  [IO.File]::WriteAllText($runtime,$code.Replace('FIXTURE',$fixture))
  $output=npx.cmd --yes --package @playwright/cli playwright-cli --session=payment-roles run-code --filename $runtime 2>&1
  if($LASTEXITCODE -or $output -contains '### Error'){
   $index=[array]::IndexOf($output,'### Error');$detail=if($index -ge 0){[string]$output[$index+1]}else{'CLI failed'}
   throw $detail.Replace($password,'[redacted]')
  }
  "Beide overzichten gecontroleerd als $role."
 }
 $stored=Sql "SELECT CONCAT(betaald_bedrag,'/',DATE_FORMAT(betaald,'%Y-%m-%d')) FROM ah_inschrijvingen WHERE festival_id=$festival AND zanggroep_id=$group;"
 if($stored -ne '35.00/2026-11-27'){throw 'Final received total/date not persisted'}
 'Eindtotaal en datum opgeslagen; geen mail aangevraagd.'
}finally{
 try{try{$null=npx.cmd --yes --package @playwright/cli playwright-cli --session=payment-roles close}
 finally{try{
  if(!$group){$group=Sql "SELECT zanggroep_id FROM ah_zanggroepen WHERE naam='$name';"}
  if($group){$null=Sql "DELETE FROM mijn_audit_log WHERE group_id=$group AND EXISTS(SELECT 1 FROM ah_zanggroepen WHERE zanggroep_id=$group AND naam='$name');DELETE FROM ah_inschrijvingen WHERE zanggroep_id=$group AND EXISTS(SELECT 1 FROM ah_zanggroepen WHERE zanggroep_id=$group AND naam='$name');DELETE FROM ah_zanggroepen WHERE zanggroep_id=$group AND naam='$name';"}
 }
 finally{
  if(!$admin){$admin=Sql "SELECT user_id FROM ah_beheer WHERE username='$username';"}
  if($admin){$null=Sql "DELETE FROM user_log WHERE user_id=$admin AND EXISTS(SELECT 1 FROM ah_beheer WHERE user_id=$admin AND username='$username');DELETE FROM ah_beheer WHERE user_id=$admin AND username='$username';"}
 }}}
 finally{Remove-Item -LiteralPath $runtime -ErrorAction SilentlyContinue}
}
