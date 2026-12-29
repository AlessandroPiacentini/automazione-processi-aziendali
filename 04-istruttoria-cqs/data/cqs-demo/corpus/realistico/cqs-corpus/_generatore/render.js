const { chromium } = require('playwright');
const fs = require('fs'), path = require('path');
const ROOT = 'corpus_out';
function walk(d){let r=[];for(const e of fs.readdirSync(d,{withFileTypes:true})){const p=path.join(d,e.name);
  if(e.isDirectory())r=r.concat(walk(p));else if(e.name.endsWith('.html'))r.push(p);}return r;}
(async()=>{
  const files=walk(ROOT);
  const b=await chromium.launch();
  const ctx=await b.newContext({deviceScaleFactor:2});
  let n=0;
  for(const f of files){
    const p=await ctx.newPage();
    await p.goto('file://'+f,{waitUntil:'networkidle'});
    const pdf=f.replace('.html','.pdf'); const png=f.replace('.html','.png'); if(fs.existsSync(pdf)&&fs.existsSync(png)){await p.close();continue;}
    await p.pdf({path:pdf,format:'A4',printBackground:true});
    // ritaglio verticale: la pagina reale finisce dove finisce il contenuto
    const h=await p.evaluate(()=>{const el=document.querySelector('.page');return Math.min(el.scrollHeight+40, 1200);});
    await p.setViewportSize({width:794,height:Math.round(h)});
    await p.screenshot({path:png,clip:{x:0,y:0,width:794,height:Math.round(h)}});
    await p.close(); n++;
    if(n%40===0)console.log('  '+n+'/'+files.length);
  }
  await b.close();
  console.log('DONE pdf+png:',n);
})();
