// Makes practice scans for a trial AI Builder model. Everything in them is made up.
//   node data/scans/make.js <output folder>
const { chromium } = require('playwright'); const fs = require('fs'), path = require('path');
const out = process.argv[2]; if (!out) throw new Error('Give an output folder');
let seed = 7; const rnd = n => (seed = (seed * 48271) % 2147483647) % n, pick = a => a[rnd(a.length)];
const money = v => v == null ? '' : v.toLocaleString('en-US', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const boxes = s => s.split('').map(c => `<b class="box">${c === ' ' ? '&nbsp;' : c}</b>`).join('');
const payors = [['Sample Payor Corp', '90010020000000', '1 Example Street, Sample City'], ['Test Trading Inc', '90020030000001', '22 Demo Avenue, Test Town'], ['Placeholder Foods Co', '90030040000000', '5 Mock Road, Exampleville'], ['Imaginary Goods Ltd', '90040050000002', '88 Fiction Blvd, Sample City']];
const nature = 'Sample nature of income - replace with the official wording';
const css = `*{box-sizing:border-box}body{font:11px Arial;margin:0;width:780px;padding:26px;color:#111}h1{font-size:16px;margin:0}table{border-collapse:collapse;width:100%}td,th{border:1px solid #222;padding:4px;height:23px;text-align:left}.n{text-align:right}
.row{border:1px solid #222;border-top:0;padding:5px 7px}.row i{font-style:normal;font-size:9px;display:block;color:#333}.bar{background:#ddd;border:1px solid #222;border-top:0;font-weight:bold;padding:3px 7px}.box{display:inline-block;border:1px solid #777;width:17px;height:18px;text-align:center;font:13px monospace;line-height:17px}
.hand{font:italic 24px "Brush Script MT",cursive;height:32px}.note{font-size:9px;color:#666;margin-top:8px}.top{display:flex;justify-content:space-between;border:1px solid #222;padding:8px}.two{display:flex}.two>div{flex:1}`;
const qs = [['0101', '0331'], ['0401', '0630'], ['0701', '0930'], ['1001', '1231']];
const tin = t => boxes(t.slice(0, 3)) + ' - ' + boxes(t.slice(3, 6)) + ' - ' + boxes(t.slice(6, 9)) + ' - ' + boxes(t.slice(9));
function certificate(i) {
  const p = payors[i % 4], q = qs[i % 4], n = 1 + (i % 2), rows = [];
  for (let k = 0; k < n; k++) { const m = [0, 1, 2].map(x => rnd(4) || x === k ? (rnd(90000) + 1000) + rnd(100) / 100 : null), t = m.reduce((a, b) => a + (b || 0), 0), rate = k ? .02 : .01; rows.push([nature, k ? 'WC160' : 'WC158', ...m, t, Math.round(t * rate * 100) / 100]); }
  const sum = j => rows.reduce((a, r) => a + (r[j] || 0), 0), sig = (w, name, title, t) => `<div class="row"><div class="hand">${i === 4 && w === 'Payee' ? '' : name}</div><i>Signature over printed name</i>${name} &nbsp; | &nbsp; ${title} &nbsp; | &nbsp; ${t}</div>`;
  return `<div class="top"><h1>Certificate of Creditable Tax<br>Withheld at Source</h1><div>PRACTICE FORM<br>2307 layout, sample ${i + 1}</div></div>
<div class="row"><b>1 For the Period</b> &nbsp; From ${boxes(q[0] + '2026')} (MM/DD/YYYY) &nbsp; To ${boxes(q[1] + '2026')} (MM/DD/YYYY)</div>
<div class="bar">Part I - Payee Information</div><div class="row">2 Taxpayer Identification Number (TIN) ${tin('00011122200000')}</div><div class="row"><i>3 Payee's Name</i>Sample Stores, Inc.</div><div class="two"><div class="row"><i>4 Registered Address</i>Unit 1, Sample Tower, Sample City</div><div class="row" style="flex:.3"><i>4A ZIP Code</i>${boxes('1000')}</div></div>
<div class="bar">Part II - Payor Information</div><div class="row">6 Taxpayer Identification Number (TIN) ${tin(p[1])}</div><div class="row"><i>7 Payor's Name</i>${p[0]}</div><div class="two"><div class="row"><i>8 Registered Address</i>${p[2]}</div><div class="row" style="flex:.3"><i>8A ZIP Code</i>${boxes('1100')}</div></div>
<div class="bar">Part III - Details of Monthly Income Payments and Taxes Withheld</div>
<table><tr><th>Income Payments Subject to Expanded Withholding Tax<th>ATC<th>1st Month<th>2nd Month<th>3rd Month<th>Total<th>Tax Withheld for the Quarter</tr>${rows.map(r => `<tr><td>${r[0]}<td>${r[1]}${r.slice(2).map(v => `<td class="n">${money(v)}`).join('')}</tr>`).join('')}${'<tr><td><td><td><td><td><td><td></tr>'.repeat(5 - n)}<tr><th>Total<td>${[2, 3, 4, 5, 6].map(j => `<td class="n">${money(sum(j))}`).join('')}</tr></table>
<div class="bar">Payor / Authorized Representative</div>${sig('Payor', pick(['A. Sample', 'C. Demo', 'E. Mock']), 'Finance Manager', '900-000-00' + i + '-00000')}<div class="bar">Conforme: Payee / Authorized Representative</div>${sig('Payee', pick(['B. Sample', 'D. Demo']), 'Tax Manager', '900-000-10' + i + '-00000')}
<div class="note">Made-up practice document. Not a BIR form and not valid for any tax purpose.</div>`;
}
function support(i) {
  const p = payors[i % 4], rows = [...Array(2 + i % 4)].map((_, k) => { const b = (rnd(50000) + 1000) + rnd(100) / 100; return [`SI-${26000 + i * 10 + k}`, `0${1 + k % 3}/${10 + rnd(18)}/2026`, b, Math.round(b * 12) / 100, Math.round(b) / 100]; });
  return `<div class="top"><h1>Support Form</h1><div>PRACTICE FORM<br>sample ${i + 1}</div></div><div class="row"><i>Payor's Name</i>${p[0]}</div><div class="row"><i>Payor TIN</i>${p[1].replace(/(...)(...)(...)(.*)/, '$1-$2-$3-$4')}</div><br>
<table><tr><th>Reference Number<th>Reference Date<th>Tax Base<th>VAT<th>CWT</tr>${rows.map(r => `<tr><td>${r[0]}<td>${r[1]}${r.slice(2).map(v => `<td class="n">${money(v)}`).join('')}</tr>`).join('')}<tr><th>TOTAL<td>${[2, 3, 4].map(j => `<td class="n">${money(rows.reduce((a, r) => a + r[j], 0))}`).join('')}</tr></table><div class="note">Made-up practice document.</div>`;
}
(async () => {
  const b = await chromium.launch(), page = await b.newPage({ viewport: { width: 780, height: 1040 }, deviceScaleFactor: 2 });
  for (const [dir, make] of [['2307', certificate], ['Support forms', support]]) {
    fs.mkdirSync(path.join(out, dir), { recursive: true });
    for (let i = 0; i < 8; i++) {
      await page.setContent(`<style>${css}</style>${make(i)}`); const name = path.join(out, dir, `${dir === '2307' ? 'practice-2307' : 'practice-support'}-${i + 1}`);
      if (i % 2) { await page.addStyleTag({ content: `html{background:#fbfaf6}body{transform:rotate(${(rnd(9) - 4) / 10}deg);filter:contrast(.85)}` }); await page.screenshot({ path: name + '.jpg', type: 'jpeg', quality: 70 }); }
      else await page.pdf({ path: name + '.pdf', format: 'Letter', printBackground: true });
    }
  }
  await b.close();
})();
