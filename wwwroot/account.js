'use strict';
async function api(path,method='GET',body){
    const response=await fetch('/api'+path,{method,credentials:'same-origin',headers:{'X-Asono-Request':'workspace',...(body?{'Content-Type':'application/json'}:{})},body:body?JSON.stringify(body):undefined});
    if(response.status===401){showAccount(false);throw new Error(path==='/auth/login'?'Check your email and password.':'Sign in to continue.')}
    if(!response.ok){let message;try{message=await response.json()}catch{}throw new Error(typeof message==='string'?message:response.status===429?'Too many attempts. Try again in five minutes.':'Your request could not be completed. Please try again.')}
    const raw=await response.text();return raw?JSON.parse(raw):null;
}
async function withForm(form,operation){
    const button=form.querySelector('button[type=submit],button.primary');if(button?.disabled)return;
    if(button)button.disabled=true;
    try{await operation()}catch(err){toast(err.message)}finally{if(button)button.disabled=false}
}
function showAccount(register){
    profile=null;entries=[];catalog=[];results={};hasProfile=false;page='Health profile';pid=0;comp=[0,1];
    if($('#dlg').open)$('#dlg').close();
    document.body.classList.add('signedout');$('#accountBar').hidden=true;
    $('#app').innerHTML='<section class="authshell"><div class="brand"><span class="mark">≋</span>A-SONO</div>'+lead(register?'Create your account':'Welcome back',register?'Save a private health profile and keep your food diary in one place.':'Sign in to your personal nutrition workspace.')+
    '<form id="accountForm" class="card stack"><label class="field">Email<input type="email" name="email" maxlength="254" autocomplete="email" required></label><label class="field">Password<input type="password" name="password" '+(register?'minlength="12" autocomplete="new-password"':'autocomplete="current-password"')+' maxlength="128" required></label>'+
    (register?'<small>Use at least 12 characters.</small>':'')+'<button class="primary" type="submit">'+(register?'Create account':'Sign in')+'</button><button type="button" class="link" id="switchAccount">'+(register?'Already registered? Sign in':'New to A-SONO? Create an account')+'</button></form></section>';
    $('#switchAccount').onclick=()=>showAccount(!register);
    $('#accountForm').onsubmit=async e=>{e.preventDefault();const form=e.target;await withForm(form,async()=>{
        await api('/auth/'+(register?'register':'login'),'POST',Object.fromEntries(new FormData(form)));await start();
    })};
}
async function loadWorkspace(){
    const state=await api('/workspace');
    hasProfile=!!state.profile;profile=state.profile??emptyProfile();
    catalog=state.products.map(p=>({...p,name:safe(p.name),category:safe(p.category),ingredients:safe(p.ingredients),serving:safe(p.serving)}));
    conditions=state.conditions;results=Object.fromEntries(state.analyses.map(a=>[a.id,a]));
}
async function loadDiary(){const date=selectedDay;const data=await api('/diary?day='+encodeURIComponent(date));if(date===selectedDay)entries=data}
async function start(){
    await loadWorkspace();document.body.classList.remove('signedout');$('#accountBar').hidden=false;
    page=hasProfile?'Product analysis':'Health profile';render()
}
$('#logout').onclick=async()=>{await api('/logout','POST');showAccount(false)};
document.addEventListener('change',async e=>{if(e.target.id==='diaryDate'&&e.target.value){selectedDay=e.target.value;await loadDiary();if(page==='Daily tracker')tracker()}});
window.addEventListener('unhandledrejection',e=>{toast(e.reason?.message||'Could not reach A-SONO.');e.preventDefault()});
start().catch(err=>{showAccount(false);if(err.message!=='Sign in to continue.')toast(err.message)});
