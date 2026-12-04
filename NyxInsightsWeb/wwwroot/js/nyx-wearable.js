(function () {
    'use strict';
    const dailyFields = [
        ['bpm','Daily average heart rate','BPM',1], ['steps','Steps','steps',0],
        ['calories','Calories burned','kcal',1], ['sleep_efficiency','Observed sleep efficiency','%',1],
        ['sedentary_minutes','Sedentary (estimated)','min',1], ['lightly_active_minutes','Lightly active','min',1],
        ['moderately_active_minutes','Moderately active','min',1], ['very_active_minutes','Very active','min',1],
        ['minutes_in_default_zone_1','Moderate zone','min',1], ['minutes_in_default_zone_2','Vigorous zone','min',1],
        ['minutes_in_default_zone_3','Peak zone','min',1]
    ];
    const byId = id => document.getElementById(id);
    const number = v => typeof v === 'number' && Number.isFinite(v) ? v : null;
    const fmt = (v, digits = 1) => number(v) === null ? 'N/A' : v.toLocaleString(undefined,{maximumFractionDigits:digits});
    const el = (tag, cls, text) => { const n = document.createElement(tag); if(cls) n.className = cls; if(text !== undefined) n.textContent = text; return n; };
    const dateLabel = d => d.slice(5);
    const hasData = d => dailyFields.some(([k]) => number(d?.[k]) !== null);
    let charts = [], period = 7;
    function destroyCharts(){ charts.forEach(c => c.destroy()); charts=[]; }
    function tile(field, values){ const [k,label,unit,digits]=field; const v=number(values?.[k]); const t=el('div','nyx-wd-tile'); t.append(el('div','nyx-wd-muted',label),el('strong','nyx-wd-value',fmt(v,digits)+(v===null?'':unit==='%'?'%':' '+unit))); return t; }
    function sectionTitle(root,title,sub){ root.append(el('h4','',title)); if(sub) root.append(el('p','nyx-wd-muted',sub)); }
    function graph(root, title, labels, values, color, type='line', max){
        const card=el('div','nyx-wd-chart'); card.append(el('h4','',title)); root.append(card);
        if(!values.some(v=>v!==null)){ card.append(el('p','nyx-wd-muted','No measurements available.')); return; }
        if(typeof window.Chart !== 'function'){ card.append(el('p','nyx-wd-muted','Charts unavailable. See the measurement table below.')); return; }
        const wrap=el('div','nyx-wd-canvas'), canvas=el('canvas'); canvas.setAttribute('role','img'); canvas.setAttribute('aria-label',title+'; values are in the measurement table.'); wrap.append(canvas); card.append(wrap);
        charts.push(new window.Chart(canvas,{type,data:{labels,datasets:[{label:title,data:values,borderColor:color,backgroundColor:color,spanGaps:false,tension:0,pointRadius:3,borderWidth:2}]},options:{responsive:true,maintainAspectRatio:false,animation:false,plugins:{legend:{display:false}},scales:{y:{beginAtZero:type==='bar',...(max!==undefined?{min:0,max}: {})},x:{ticks:{maxTicksLimit:8}}}}}));
    }
    function table(root, rows, fields, firstLabel, firstValue){
        const wrap=el('div','nyx-wd-table-wrap'), t=el('table','nyx-wd-table'), head=el('thead'), tr=el('tr');
        [firstLabel,...fields.map(f=>f[1]+' ('+f[2]+')')].forEach(label=>{const th=el('th','',label);th.scope='col';tr.append(th);}); head.append(tr); t.append(head);
        const body=el('tbody'); rows.forEach(row=>{const r=el('tr');r.append(el('td','',firstValue(row)));fields.forEach(([k,,,digits])=>r.append(el('td','',fmt(row.daily?.[k],digits))));body.append(r);});t.append(body);wrap.append(t);root.append(wrap);
    }
    function render(data){
        const host=byId('googleSyncResults'); if(!host)return;
        destroyCharts(); host.replaceChildren();
        const root=el('div','nyx-wd'); host.append(root); host.hidden=false;
        const selected=data.days.find(d=>d.date===data.endDate)?.daily || {};
        sectionTitle(root,'Wearable Health Overview',data.endDate+'· '+(data.partialDay?'.':'Selected day.'));
        const kpis=el('div','nyx-wd-grid nyx-wd-kpis');dailyFields.slice(0,4).forEach(f=>kpis.append(tile(f,selected)));root.append(kpis);
        if(!hasData(selected))root.append(el('p','nyx-wd-warning','No daily measurements available for the selected date.'));
        if(Array.isArray(data.warnings)&&data.warnings.length){ const warn=el('div','nyx-wd-warning');warn.append(el('strong','','Some data requests did not succeed.'));data.warnings.forEach(w=>warn.append(el('p','',String(w))));root.append(warn); }
        const detail=el('div','nyx-wd-grid'); const activity=el('div','nyx-wd-tile');sectionTitle(activity,'Daily activity');
        const af=dailyFields.slice(4,8), total=af.reduce((s,f)=>s+(number(selected[f[0]])??0),0);
        af.forEach(([k,l])=>{const v=number(selected[k]), row=el('div','nyx-wd-row');row.append(el('span','nyx-wd-muted',l),el('strong','',v===null?'N/A':fmt(v)+' min'));activity.append(row);if(v!==null){const bar=el('div','nyx-wd-bar'),fill=el('span');fill.style.width=(total>0?Math.max(0,Math.min(100,v/total*100)):0)+'%';bar.append(fill);activity.append(bar);}});detail.append(activity);
        const zones=el('div','nyx-wd-tile');sectionTitle(zones,'Heart rate zones');dailyFields.slice(8).forEach(([k,l])=>{const row=el('div','nyx-wd-row'),v=number(selected[k]);row.append(el('span','nyx-wd-muted',l),el('strong','',v===null?'N/A':fmt(v)+' min'));zones.append(row);});detail.append(zones);root.append(detail);
        const hr=el('div','nyx-wd-row');hr.append(el('h3','','Daily trends'));const controls=el('div','nyx-wd-controls');[7,14,30].filter(p=>p<=data.daysRequested).forEach(p=>{const b=el('button','',p+' days');b.type='button';b.setAttribute('aria-pressed',String(period===p));b.addEventListener('click',()=>{period=p;render(data);});controls.append(b);});hr.append(controls);root.append(hr);
        const rows=data.days.slice(-period), stepRows=rows.filter(r=>number(r.daily?.steps)!==null), sum=stepRows.reduce((a,r)=>a+r.daily.steps,0);
        const totals=el('div','nyx-wd-grid nyx-wd-kpis'); [['Recorded steps',stepRows.length?fmt(sum,0):'N/A'],['Days with step data',stepRows.length+' / '+rows.length],['Days with any data',rows.filter(r=>hasData(r.daily)).length+' / '+rows.length],['Days with sleep data',rows.filter(r=>number(r.daily?.sleep_efficiency)!==null).length+' / '+rows.length]].forEach(([l,v])=>{const t=el('div','nyx-wd-tile');t.append(el('span','nyx-wd-muted',l),el('strong','nyx-wd-value',v));totals.append(t);});root.append(totals);
        const grid=el('div','nyx-wd-grid'); root.append(grid); const colors=['#d65370','#000000','#d97706','#168b76']; dailyFields.slice(0,4).forEach(([k,l],i)=>graph(grid,l,rows.map(r=>dateLabel(r.date)),rows.map(r=>number(r.daily?.[k])),colors[i],i===1||i===2?'bar':'line',i===3?100:undefined));
        sectionTitle(root,'Daily measurement table');table(root,[...rows].reverse(),dailyFields,'Date',r=>r.date);
        sectionTitle(root,'Hourly measurements');
        const hourlyMap=new Map(data.hourly.map(h=>[h.hour,h]));const hourlyRows=Array.from({length:24},(_,hour)=>({hour,daily:hourlyMap.get(hour)||{}}));const hourLabels=hourlyRows.map(r=>String(r.hour).padStart(2,'0')+':00');
        const hg=el('div','nyx-wd-grid'); root.append(hg); dailyFields.slice(0,3).forEach(([k,l],i)=>graph(hg,'Hourly '+l.replace('Daily average ','').toLowerCase(),hourLabels,hourlyRows.map(r=>number(r.daily[k])),'#000000',i?'bar':'line'));
        table(root,hourlyRows,[...dailyFields.slice(0,3),...dailyFields.slice(8)],'Hour',r=>hourLabels[r.hour]);
    }
    async function sync(){
        const button=byId('googleSyncButton'), date=byId('googleSyncEndDate'), feedback=byId('googleSyncFeedback'), host=byId('googleSyncResults'), label=byId('googleSyncButtonLabel');
        if(!button||!date||!feedback||!host)return;
        if(!date.value||!date.checkValidity()){feedback.hidden=false;feedback.classList.add('is-error');feedback.textContent='Choose a valid date.';return;}
        button.disabled=true;date.disabled=true;button.classList.add('is-loading');if(label)label.textContent='Syncing…';
        feedback.hidden=false;feedback.classList.remove('is-error');feedback.textContent='Retrieving daily and hourly health measurements…';destroyCharts();host.replaceChildren();host.hidden=true;
        try{
            const query=new URLSearchParams({endDate:date.value,days:'30',tz:Intl.DateTimeFormat().resolvedOptions().timeZone||'America/Chicago'});
            const response=await fetch('/googlehealth/health-summary?'+query,{credentials:'same-origin',cache:'no-store',headers:{Accept:'application/json','X-Requested-With':'XMLHttpRequest'}});
            if(response.redirected||response.status===401)throw new Error('Sign into NYX or renew your Google Health connection.');
            if(response.status===403)throw new Error('Google Health permissions need attention. Reconnect with Google.');
            let data;try{data=await response.json();}catch{data=null;}
            if(!response.ok)throw new Error(data?.error||'Health data request failed (HTTP '+response.status+').');
            if(!data||!Array.isArray(data.days)||!Array.isArray(data.hourly)||data.daysRequested!==30||data.days.length!==30)throw new Error('Unexpected health data response.');
            period=7;render(data);feedback.textContent='Sync complete. '+data.days.filter(d=>hasData(d.daily)).length+' / 30 days contain at least one daily measurement.';
        }catch(e){destroyCharts();host.replaceChildren();host.hidden=true;feedback.classList.add('is-error');feedback.textContent=e.message||'Unable to retrieve health data.';}
        finally{button.disabled=false;date.disabled=false;button.classList.remove('is-loading');if(label)label.textContent='Sync Health Data';}
    }
    window.NyxWearable={sync};
})();
