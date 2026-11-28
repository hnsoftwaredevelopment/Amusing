$ErrorActionPreference='Stop'
$key=Join-Path $env:USERPROFILE '.ssh/id_ed25519_amusing_codex'
$server='herbert@amusing-vps.amusing-hengelo.nl'
function Sql([string]$sql){$result=$sql|ssh -i $key $server 'sudo mysql -N amusingdev';if($LASTEXITCODE){throw 'Dev fixture SQL failed'};return $result}
$tag=[guid]::NewGuid().ToString('N').Substring(0,10)
$username="handleiding-$tag";$name='Demonstratiekoor';$password=[guid]::NewGuid().ToString('N')
$runtime=Join-Path $env:TEMP "manual-$tag.js";$admin=0;$group=0
$images=Join-Path $PSScriptRoot '../../docs/handleiding/afbeeldingen'
New-Item -ItemType Directory -Path $images -Force|Out-Null
try{
 $php=@'
php -r '$pw=trim(stream_get_contents(STDIN)); echo password_hash($pw, PASSWORD_BCRYPT);'
'@
 $hash=$password|ssh -i $key $server $php
 if($LASTEXITCODE -or !$hash.StartsWith('$2')){throw 'Password hashing failed'}
 $admin=Sql "INSERT INTO ah_beheer(username,password,role,PasswordHash) VALUES('$username','','admin','$hash');SELECT LAST_INSERT_ID();"
 $group=Sql "INSERT INTO ah_zanggroepen(naam,standplaats,land,genre_id,beschrijving,rekeningnr,actief) VALUES('$name','Hengelo','NL',1,'Een fictief koor voor deze handleiding.','',1);SELECT LAST_INSERT_ID();"
 $festival=Sql 'SELECT festival_id FROM ah_festivals WHERE festivaldatum>=CURDATE() ORDER BY festivaldatum DESC,festival_id DESC LIMIT 1;'
 if(!$festival){throw 'No future edition available'}
 $null=Sql "INSERT INTO ah_inschrijvingen(festival_id,zanggroep_id,aantal_deelnemers,podiumsoort,ingeschreven,wachtlijst,beschikbaar_van,beschikbaar_tot) VALUES($festival,$group,20,'A',NOW(),0,'12:00','17:00');"
 $fixture=@{username=$username;password=$password;group=$group;images=(Resolve-Path $images).Path}|ConvertTo-Json -Compress
 $code=@'
async page => {
 const f=FIXTURE;
 await page.setViewportSize({width:1440,height:960});
 async function shot(name, masks=[]){
  // Only the screenshot tab gets the existing production theme. Dev config stays untouched.
  await page.evaluate(() => {
   document.querySelector('.sidebar-test')?.classList.remove('sidebar-test');
   document.querySelector('.environment-badge')?.remove();
   document.querySelector('.site-header-test')?.classList.remove('site-header-test');
   document.querySelector('.test-banner')?.remove();
   const greeting=document.querySelector('.greeting');if(greeting)greeting.textContent='Welkom beheerder';
   const notice=document.querySelector('aside.notice');
   if(notice)for(const node of notice.childNodes)if(node.nodeType===Node.TEXT_NODE && node.textContent.includes('Ondersteuningsmodus'))node.textContent='Ondersteuningsmodus · Beheerder ';
  });
  await page.waitForTimeout(600);
  if(name==='beheer-betaling')await page.getByRole('dialog').screenshot({path:f.images+'/'+name+'.png'});
  else await page.screenshot({path:f.images+'/'+name+'.png',mask:masks,maskColor:'#e9eef2',clip:{x:0,y:0,width:1440,height:name.startsWith('beheer-')?560:740}});
 }
 await page.context().clearCookies();await page.goto('https://dev.beheer.amusing-hengelo.nl/login');
 await page.locator('input[name=username]').fill(f.username);await page.locator('input[name=password]').fill(f.password);
 await page.getByRole('button',{name:'Inloggen',exact:true}).click();await page.waitForURL('https://dev.beheer.amusing-hengelo.nl/');
 await page.goto('https://dev.beheer.amusing-hengelo.nl/Maintenance-Subscriptions');
 await page.getByPlaceholder('Zoek',{exact:true}).waitFor();await page.waitForTimeout(2500);
 await page.getByPlaceholder('Zoek',{exact:true}).fill('Demonstratiekoor');await page.waitForTimeout(1200);
 await shot('beheer-inschrijvingen');
 const row=page.getByRole('row').filter({hasText:'Demonstratiekoor'});
 await row.getByTitle('Betaaldatum en bedrag wijzigen',{exact:true}).click();
 await page.getByRole('dialog').waitFor();await shot('beheer-betaling');
 await page.getByRole('button',{name:'Annuleren',exact:true}).click();
 await page.goto('https://dev.beheer.amusing-hengelo.nl/MailTemplates/Mijn');
 await page.locator('#mail-kind').waitFor();await page.waitForTimeout(2000);
 await page.getByText('Beschikbare variabelen en voorbeeldwaarden',{exact:true}).click();
 await shot('beheer-sjablonen');
 await page.goto('https://dev.mijn.amusing-hengelo.nl/account/beheer');
 await page.locator('#username').fill(f.username);await page.locator('input[name=password]').fill(f.password);
 await page.getByRole('button',{name:'Inloggen',exact:true}).click();await page.waitForURL('https://dev.mijn.amusing-hengelo.nl/');
 await page.locator('#choir-search').fill('Demonstratiekoor');
 await page.locator('form[role=search] button').click();
 await page.locator('button[name=group]').filter({hasText:'Demonstratiekoor'}).waitFor();await shot('mijn-koorkeuze');
 await page.locator('button[name=group]').filter({hasText:'Demonstratiekoor'}).click();
 await page.waitForURL('**/koor/'+f.group);await shot('mijn-algemeen');
 return {screenshots:5,source:'dev',data:'fictief',noMailSent:true};
}
'@
 [IO.File]::WriteAllText($runtime,$code.Replace('FIXTURE',$fixture))
 $null=npx.cmd --yes --package @playwright/cli playwright-cli --session=manual-dev open https://dev.beheer.amusing-hengelo.nl/login
 $output=npx.cmd --yes --package @playwright/cli playwright-cli --session=manual-dev run-code --filename $runtime 2>&1
 if($LASTEXITCODE -or $output -contains '### Error'){
  $index=[array]::IndexOf($output,'### Error')
  $detail=if($index -ge 0){[string]$output[$index+1]}else{'CLI failed'}
  throw $detail.Replace($password,'[redacted]')
 }
 'Screenshots met fictieve gegevens gemaakt; geen mail verstuurd.'
}finally{
 try{
  try{$null=npx.cmd --yes --package @playwright/cli playwright-cli --session=manual-dev close}
  finally{
   try{if($group){$null=Sql "DELETE FROM mijn_audit_log WHERE group_id=$group;DELETE FROM ah_inschrijvingen WHERE zanggroep_id=$group;DELETE FROM ah_zanggroepen WHERE zanggroep_id=$group AND naam='$name';"}}
   finally{if($admin){$null=Sql "DELETE FROM user_log WHERE user_id=$admin;DELETE FROM ah_beheer WHERE user_id=$admin AND username='$username';"}}
  }
 }finally{Remove-Item -LiteralPath $runtime -ErrorAction SilentlyContinue}
}
