$ErrorActionPreference='Stop'
$key=Join-Path $env:USERPROFILE '.ssh/id_ed25519_amusing_codex'
$server='herbert@amusing-vps.amusing-hengelo.nl'
function Sql([string]$sql){$result=$sql|ssh -i $key $server 'sudo mysql -N amusingdev';if($LASTEXITCODE){throw 'Dev fixture SQL failed'};return $result}
$tag=[guid]::NewGuid().ToString('N').Substring(0,10)
$username="manual-check-$tag";$password=[guid]::NewGuid().ToString('N')
$runtime=Join-Path $env:TEMP "manual-check-$tag.js"
$download=Join-Path $env:TEMP "manual-check-$tag.pdf";$admin=0
try{
 $php=@'
php -r '$pw=trim(stream_get_contents(STDIN)); echo password_hash($pw, PASSWORD_BCRYPT);'
'@
 $hash=$password|ssh -i $key $server $php
 if($LASTEXITCODE -or !$hash.StartsWith('$2')){throw 'Password hashing failed'}
 $admin=Sql "INSERT INTO ah_beheer(username,password,role,PasswordHash) VALUES('$username','','admin','$hash');SELECT LAST_INSERT_ID();"
 $fixture=@{username=$username;password=$password;download=$download}|ConvertTo-Json -Compress
 $code=@'
async page => {
 const f=FIXTURE, base='https://dev.beheer.amusing-hengelo.nl';
 await page.context().clearCookies();
 const anonymous=await page.request.get(base+'/handleiding.pdf',{maxRedirects:0});
 if(anonymous.status()!==302 || !anonymous.headers().location?.toLowerCase().includes('/login'))throw new Error('Anonymous PDF access was not blocked');
 await page.goto(base+'/login');await page.locator('input[name=username]').fill(f.username);
 await page.locator('input[name=password]').fill(f.password);await page.getByRole('button',{name:'Inloggen',exact:true}).click();await page.waitForURL(base+'/');
 await page.getByRole('link',{name:'Handleiding',exact:true}).click();
 await page.getByRole('heading',{name:'Handleiding',exact:true}).waitFor();
 const pdf=await page.request.get(base+'/handleiding.pdf');
 if(pdf.status()!==200 || !pdf.headers()['content-type'].includes('application/pdf') || pdf.headers()['content-disposition']?.includes('attachment'))throw new Error('Inline PDF headers incorrect');
 const range=await page.request.get(base+'/handleiding.pdf',{headers:{Range:'bytes=0-1023'}});
 if(range.status()!==206 || (await range.body()).length!==1024)throw new Error('PDF range request failed');
 const pending=page.waitForEvent('download');await page.getByRole('link',{name:'PDF downloaden',exact:true}).click();
 const download=await pending;if(download.suggestedFilename()!=='Handleiding-Amusing.pdf')throw new Error('Download filename incorrect');await download.saveAs(f.download);
 await page.setViewportSize({width:390,height:844});
 for(const name of ['PDF bekijken','PDF downloaden']){
  const link=page.getByRole('link',{name:new RegExp(name)});await link.scrollIntoViewIfNeeded();const box=await link.boundingBox();
  if(!box || box.x<0 || box.x+box.width>391)throw new Error('Manual action outside mobile viewport');
 }
 await page.setViewportSize({width:1440,height:960});await page.goto(base+'/MailTemplates/Mijn');
 const subject=page.locator('#mail-subject');await subject.waitFor();await page.waitForTimeout(1500);
 await subject.focus();await subject.press('Shift+F10');await page.waitForTimeout(300);
 const keyboardMenu=await page.locator('#rteCustomContextMenu').isVisible();await page.keyboard.press('Escape');
 return {anonymousBlocked:true,inlinePdf:true,rangeRequest:true,download:true,mobileLinks:true,keyboardContextMenu:keyboardMenu,noMailSent:true};
}
'@
 [IO.File]::WriteAllText($runtime,$code.Replace('FIXTURE',$fixture))
 $null=npx.cmd --yes --package @playwright/cli playwright-cli --session=manual-check open https://dev.beheer.amusing-hengelo.nl/login
 $output=npx.cmd --yes --package @playwright/cli playwright-cli --session=manual-check run-code --filename $runtime 2>&1
 if($LASTEXITCODE -or $output -contains '### Error'){
  $index=[array]::IndexOf($output,'### Error');$detail=if($index -ge 0){[string]$output[$index+1]}else{'CLI failed'}
  throw $detail.Replace($password,'[redacted]')
 }
 $expected=Get-FileHash (Join-Path $PSScriptRoot '../../Amusing/Documentation/Handleiding-Amusing.pdf')
 if((Get-FileHash $download).Hash -ne $expected.Hash){throw 'Downloaded PDF differs from published source'}
 $output | Select-Object -First 4
 'Gedownloade PDF is bytegelijk aan de gecontroleerde bron.'
}finally{
 try{try{$null=npx.cmd --yes --package @playwright/cli playwright-cli --session=manual-check close}
 finally{if($admin){$null=Sql "DELETE FROM user_log WHERE user_id=$admin;DELETE FROM ah_beheer WHERE user_id=$admin AND username='$username';"}}}
 finally{Remove-Item -LiteralPath $runtime,$download -ErrorAction SilentlyContinue}
}
