// Roles screen, "try this role", permits and plan check, RFI and submittal log, deadlines on Home, new-version notice.
const PAGEV=(document.querySelector('meta[name=version]')||{}).content||'';
function versionNotice(v){if(!v||!PAGEV||v===PAGEV||document.querySelector('#newv'))return;
 const d=document.createElement('div');d.id='newv';d.className='banner';d.innerHTML='A new version was installed. Finish what you are typing, then <button class=p id=newvb>Reload now</button>';document.body.prepend(d);d.querySelector('#newvb').onclick=()=>location.reload()}
function previewBanner(){const o=document.querySelector('#pvb');if(o)o.remove();if(!ME||!ME.preview)return;
 const d=document.createElement('div');d.id='pvb';d.className='banner';d.innerHTML=`You are looking at the app as <b>${esc(ME.roleLabel)}</b>. Nothing can be saved. <button class=p id=pvx>Stop and go back to Administrator</button>`;document.body.prepend(d);
 d.querySelector('#pvx').onclick=async()=>{try{await api('POST','/roles/preview',{role:null});d.remove();sessionStorage.setItem('tab','Settings');sessionStorage.setItem('sg','Roles');boot()}catch(e){}}}

// ---------- forms: one field description builds the form and reads it back. [key, label, type, options] ----------
const fldHtml=(p,f,v)=>{const [k,l,t,o]=f,x=v[k]??'';return `<label${t=='wide'?' style="flex:1 1 100%"':''}>${l}${t=='select'?`<select id=${p}${k}>${o.map(q=>{const [val,txt]=Array.isArray(q)?q:[q,q];return `<option value="${esc(val)}"${String(val)==String(x)?' selected':''}>${esc(txt)}</option>`}).join('')}</select>`:`<input id=${p}${k} type=${t=='date'?'date':'text'} value="${esc(x)}">`}</label>`};
function xForm(host,title,fields,vals,save,done){const h=$(host);h.innerHTML=`<div class=xform><h4>${title}</h4><div class=row>${fields.map(f=>fldHtml('x_',f,vals)).join('')}</div><button class=p id=x_ok>Save</button> <button class=s id=x_no>Cancel</button></div>`;
 h.scrollIntoView({block:'nearest'});const first=h.querySelector('input,select');if(first)first.focus();
 $('#x_no').onclick=()=>{h.innerHTML=''};$('#x_ok').onclick=async()=>{const o={};fields.forEach(f=>o[f[0]]=val('x_'+f[0]));const b=$('#x_ok');b.disabled=true;try{await save(o);note('Saved',1);done()}catch(e){b.disabled=false}}}

// ---------- roles ----------
let ROLES=null;
async function loadAccessRoles(){ROLES=await api('GET','/roles',null,null,true).catch(()=>null);return ROLES}
const roleOptions=cur=>(ROLES?ROLES.roles:[]).map(r=>`<option value="${esc(r.name)}"${r.name==cur?' selected':''}>${esc(r.label)}</option>`).join('');
async function rolesCard(){const box=$('#rolebox');if(!box||!await loadAccessRoles())return;const {roles,caps}=ROLES;const mark={yes:'<b class=ok>Yes</b>',part:'Partly',no:'<span class=muted>-</span>'};const groups=[...new Set(caps.map(c=>c.group))];
 box.innerHTML=`<p>A role decides what a person sees and can do. Give each person a role on the <b>Staff</b> page (Edit). The built-in roles stay as they are; to change one, copy it and change the copy.</p>
 <table id=rolet><tr><th>Role</th><th>People with a login</th><th></th></tr>${roles.map(r=>`<tr><td><b>${esc(r.label)}</b>${r.builtin?'':' <span class=tag>Custom</span>'}</td><td>${r.activeLogins}</td><td>${r.admin?'<small>Can do everything. Only this role manages logins, roles and settings.</small>':`<button class=p data-rtry=${r.id}>Try this role</button> <button class=s data-rcopy=${r.id}>Copy</button>${r.builtin?'':` <button class=s data-redit=${r.id}>Edit</button> <button class=s data-rdel=${r.id}>Delete</button>`}`}</td></tr>`).join('')}</table>
 <p><button class=s id=rnew>+ New role</button></p><div id=rform></div>
 <h3>What each role can do</h3><div style="overflow:auto"><table class=rmx><tr><th>Can...</th>${roles.map(r=>`<th>${esc(r.label)}</th>`).join('')}</tr>${groups.map(g=>`<tr><th colspan=${roles.length+1}>${esc(g)}</th></tr>`+caps.filter(c=>c.group==g).map(c=>`<tr><td>${esc(c.label)}<br><small>${esc(c.help)}</small></td>${roles.map(r=>`<td>${mark[r.caps[c.key]]}</td>`).join('')}</tr>`).join('')).join('')}</table></div>
 <p><small>"Partly" means a built-in role has some of that line, for example it can see change orders but not approve them.</small></p>`;
 const by=id=>roles.find(r=>r.id==id);
 const form=(title,name,on,save)=>{$('#rform').innerHTML=`<div class=xform><h4>${title}</h4><label>Role name *<input id=rn maxlength=40 value="${esc(name)}"></label>${groups.map(g=>`<fieldset><legend>${esc(g)}</legend>${caps.filter(c=>c.group==g).map(c=>`<label class=chk><input type=checkbox data-cap=${c.key}${on.has(c.key)?' checked':''}> <span>${esc(c.label)} <small>${esc(c.help)}</small></span></label>`).join('')}</fieldset>`).join('')}<button class=p id=rsave>Save role</button> <button class=s id=rcan>Cancel</button></div>`;
  const chk=k=>$(`#rform [data-cap=${k}]`),need=k=>(caps.find(c=>c.key==k)||{}).needs;
  $('#rform').querySelectorAll('[data-cap]').forEach(b=>b.onchange=()=>{if(b.checked){for(let k=need(b.dataset.cap);k;k=need(k))chk(k).checked=true}else{let again=true;while(again){again=false;caps.forEach(c=>{if(c.needs&&chk(c.key).checked&&!chk(c.needs).checked){chk(c.key).checked=false;again=true}})}}});
  $('#rcan').onclick=()=>{$('#rform').innerHTML=''};$('#rsave').onclick=async()=>{if(!checkReq(['rn']))return;try{await save({name:val('rn'),caps:[...$('#rform').querySelectorAll('[data-cap]:checked')].map(b=>b.dataset.cap)});note('Role saved',1);rolesCard()}catch(e){}};$('#rform').scrollIntoView({block:'start'});$('#rn').focus()};
 const have=r=>new Set(caps.filter(c=>r.caps[c.key]=='yes').map(c=>c.key));
 $('#rnew').onclick=()=>form('New role','',new Set(['own_time','own_expenses','projects_view']),o=>api('POST','/roles',o));
 box.querySelectorAll('[data-rcopy]').forEach(b=>b.onclick=()=>{const r=by(b.dataset.rcopy);form('Copy of '+esc(r.label),'',have(r),o=>api('POST','/roles',o))});
 box.querySelectorAll('[data-redit]').forEach(b=>b.onclick=()=>{const r=by(b.dataset.redit);form('Edit '+esc(r.label),r.name,have(r),o=>api('PUT','/roles/'+r.id,o))});
 box.querySelectorAll('[data-rdel]').forEach(b=>b.onclick=async()=>{const r=by(b.dataset.rdel);if(!await askOk(`Delete the role "${r.label}"?`,'Delete'))return;try{await api('DELETE','/roles/'+r.id);note('Deleted',1);rolesCard()}catch(e){}});
 box.querySelectorAll('[data-rtry]').forEach(b=>b.onclick=async()=>{try{await api('POST','/roles/preview',{role:by(b.dataset.rtry).name});sessionStorage.setItem('tab','Home');boot()}catch(e){}})}
async function appNameCard(){const i=$('#apn');if(!i)return;i.value=ME.appName;$('#apns').onclick=async()=>{try{const r=await api('POST','/settings/app-name',{name:val('apn')});ME.appName=r.name;document.title=r.name;note('Saved',1)}catch(e){}}}

// ---------- permits and plan check ----------
const PTYPES=['','Building','Sign','Grading','Electrical','Mechanical','Plumbing','Planning','Encroachment','Fire','Other'];
async function permitsPanel(id,no){const rows=await api('GET',`/projects/${id}/permits`),ed=can('Permits.Edit'),re=()=>permitsPanel(id,no);
 const F=[['Agency','Agency *'],['PermitType','Permit type','select',PTYPES],['PermitNo','Permit / plan check no.'],['ApprovedDate','Approved on','date'],['ExpiresDate','Expires on','date'],['Withdrawn','Withdrawn','select',[['0','No'],['1','Yes']]],['Notes','Notes','wide']];
 const R=[['SubmittedDate','Submitted *','date'],['ExpectedDate','Agency answer expected','date'],['CommentsDate','Comments received','date'],['ResponseDue','Our response due','date'],['Notes','Notes','wide']];
 $('#fo').innerHTML=`<div class=card><h3>Permits and plan check ${esc(no)}</h3><p style="font-size:12px">One line per submittal. When comments arrive, open the round and fill <b>Comments received</b>. When the permit is approved, edit the permit and fill <b>Approved on</b>.</p>
 ${rows.map(p=>`<div class=xform><h4>${esc([p.Agency,p.PermitType,p.PermitNo].filter(Boolean).join(' - '))} ${badge(p.StatusText)}</h4><p><small>${[p.ApprovedDate&&'Approved '+p.ApprovedDate,p.ExpiresDate&&'Expires '+p.ExpiresDate,p.Notes&&esc(p.Notes)].filter(Boolean).join('. ')}</small></p>
  ${p.rounds.length?`<table><tr><th>Round</th><th>Submitted</th><th>Answer expected</th><th>Comments received</th><th>Our response due</th><th>Agency days</th><th>Our days</th><th>Notes</th>${ed?'<th></th>':''}</tr>${p.rounds.map((r,i)=>`<tr><td>${r.RoundNo}</td><td>${r.SubmittedDate}</td><td>${r.ExpectedDate||''}</td><td>${r.CommentsDate||''}</td><td>${r.ResponseDue||''}</td><td>${r.AgencyDays??''}</td><td>${r.OurDays??''}</td><td>${esc(r.Notes)}</td>${ed?`<td><button class=s data-re=${r.RoundID}>Edit</button>${i==p.rounds.length-1?` <button class=s data-rx=${r.RoundID}>Remove</button>`:''}</td>`:''}</tr>`).join('')}</table>`:'<p>Not submitted yet.</p>'}
  ${ed?`<p>${!p.ApprovedDate&&!p.Withdrawn&&(!p.rounds.length||p.rounds[p.rounds.length-1].CommentsDate)?`<button class=p data-ra=${p.PermitID}>${p.rounds.length?'Resubmitted (round '+(p.rounds.length+1)+')':'Submitted (round 1)'}</button> `:''}<button class=s data-pe=${p.PermitID}>Edit permit</button>${p.rounds.length?'':` <button class=s data-px=${p.PermitID}>Delete</button>`}</p>`:''}</div>`).join('')||'<p>No permits yet.</p>'}
 ${ed?'<button class=s id=pnew>+ Add permit</button>':''}<div id=xf></div></div>`;
 const all=rows.flatMap(p=>p.rounds),q=s=>$('#fo').querySelectorAll(s);
 if($('#pnew'))$('#pnew').onclick=()=>xForm('#xf','New permit',F.filter(f=>!['ApprovedDate','ExpiresDate','Withdrawn'].includes(f[0])),{},o=>api('POST',`/projects/${id}/permits`,o),re);
 q('[data-pe]').forEach(b=>b.onclick=()=>xForm('#xf','Edit permit',F,rows.find(p=>p.PermitID==b.dataset.pe),o=>api('PUT','/permits/'+b.dataset.pe,o),re));
 q('[data-px]').forEach(b=>b.onclick=async()=>{if(await askOk('Delete this permit?','Delete'))try{await api('DELETE','/permits/'+b.dataset.px);re()}catch(e){}});
 q('[data-ra]').forEach(b=>b.onclick=()=>xForm('#xf','New submittal to the agency',R.filter(f=>!['CommentsDate','ResponseDue'].includes(f[0])),{SubmittedDate:ME.businessDate},o=>api('POST',`/permits/${b.dataset.ra}/rounds`,o),re));
 q('[data-re]').forEach(b=>b.onclick=()=>{const r=all.find(x=>x.RoundID==b.dataset.re);xForm('#xf','Round '+r.RoundNo,R,r,o=>api('PUT','/rounds/'+r.RoundID,o),re)});
 q('[data-rx]').forEach(b=>b.onclick=async()=>{if(await askOk('Remove this round?','Remove'))try{await api('DELETE','/rounds/'+b.dataset.rx);re()}catch(e){}})}

// ---------- RFIs and submittals ----------
async function logPanel(id,no){const d=await api('GET',`/projects/${id}/log`),ed=can('Permits.Edit'),re=()=>logPanel(id,no),ppl=[['','(nobody)'],...d.people.map(p=>[p.id,p.name])];
 const F=k=>[['Title','Subject *','wide'],['RefNo',"Contractor's number"],['FromParty','From'],['ReceivedDate','Received *','date'],['DueDate','Answer due','date'],['AssignedEmployeeID','Assigned to','select',ppl],['AnsweredDate','Answered on','date'],['Result','Result','select',['',...d.results[k]]],['Notes','Answer / notes','wide']];
 const C=[['LogNo','No'],['RefNo','Their no.'],['Title','Subject'],['FromParty','From'],['ReceivedDate','Received'],['DueDate','Due'],['AssignedTo','Assigned to'],['AnsweredDate','Answered'],['Status','Status'],['Notes','Answer / notes']];
 const sec=(k,t)=>{const r=d.rows.filter(x=>x.Kind==k).map(x=>({...x,Status:x.StatusText}));return `<h4>${t}</h4>${r.length?`<div style="overflow:auto">${tbl(C,r,ed?x=>`<button class=s data-le=${x.LogID}>${x.AnsweredDate?'Edit':'Answer / edit'}</button>`:null)}</div>`:'<p>None yet.</p>'}${ed?`<button class=s data-ln=${k}>+ Add ${k}</button>`:''}`};
 $('#fo').innerHTML=`<div class=card><h3>RFIs and submittals ${esc(no)} ${d.rows.length?'<button class=s id=lcsv>Export CSV</button>':''}</h3><p style="font-size:12px">This is the log. Save the files themselves in the project folder, under Construction Administration.</p>${sec('RFI','RFIs (questions from the contractor)')}${sec('Submittal','Submittals (shop drawings and product data)')}<div id=xf></div></div>`;
 if($('#lcsv'))$('#lcsv').onclick=()=>csvDownload(no+'-rfi-submittal-log.csv',['Type',...C.map(c=>c[1])],d.rows.map(x=>[x.Kind,...C.map(c=>c[0]=='Status'?x.StatusText:x[c[0]])]));
 $('#fo').querySelectorAll('[data-ln]').forEach(b=>b.onclick=()=>{const k=b.dataset.ln;xForm('#xf','New '+k,F(k).filter(f=>!['AnsweredDate','Result'].includes(f[0])),{ReceivedDate:ME.businessDate},o=>api('POST',`/projects/${id}/log`,{...o,Kind:k}),re)});
 $('#fo').querySelectorAll('[data-le]').forEach(b=>b.onclick=()=>{const r=d.rows.find(x=>x.LogID==b.dataset.le);xForm('#xf',esc(r.LogNo+' '+r.Title),F(r.Kind),r,o=>api('PUT','/log/'+r.LogID,o),re)})}

// ---------- Home: what needs attention ----------
async function deadlinesHome(){if(!can('Projects.View'))return;const r=await api('GET','/deadlines',null,null,true).catch(()=>[]);if(!r.length)return;const el=document.createElement('div');el.className='card';
 el.innerHTML=`<h2>Permits, RFIs and submittals to act on (${r.length})</h2>`+tbl([['ProjectNo','Project'],['ProjectName','Name'],['What','What'],['When','Due',1]],r.map(x=>({...x,When:x.Date?(x.Overdue?`<b class=bad>${x.Date} late</b>`:x.Date):''})),x=>`<button class=s data-dgo="${x.ProjectID}|${esc(x.ProjectNo)}|${x.Kind}">Open</button>`);
 $('#v').appendChild(el);el.querySelectorAll('[data-dgo]').forEach(b=>b.onclick=async()=>{const [id,no,k]=b.dataset.dgo.split('|');shell('Projects');for(let i=0;i<60&&!$('#fo');i++)await new Promise(z=>setTimeout(z,50));k=='Permit'?permitsPanel(id,no):logPanel(id,no)})}
