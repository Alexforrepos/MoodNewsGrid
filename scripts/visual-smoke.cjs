// Optional visual acceptance test; uses an existing Puppeteer installation, no external requests.
const puppeteer = require(process.env.PUPPETEER_MODULE || 'puppeteer');
const fs = require('node:fs');
const path = require('node:path');
const assert = require('node:assert/strict');
const base = process.argv[2];
const artifacts = process.argv[3] || 'artifacts';
if (!base?.startsWith('http://127.0.0.1:')) throw new Error('Only the local isolated demo may be tested.');
fs.mkdirSync(artifacts, {recursive:true});
(async () => {
  const browser = await puppeteer.launch({headless:true,args:['--disable-background-networking','--disable-sync','--no-first-run','--disable-default-apps','--disable-extensions']});
  try {
    const page = await browser.newPage();
    const errors = [], external = [];
    page.on('pageerror', e => errors.push(e.message));
    await page.setRequestInterception(true);
    page.on('request', request => {
      const url = request.url();
      if (url.startsWith(base + '/') || url.startsWith('data:') || url.startsWith('about:')) request.continue();
      else { external.push(url.split('?')[0]); request.abort(); }
    });
    await page.setViewport({width:1440,height:1000,deviceScaleFactor:1});
    await page.goto(base + '/News?mood=Joyful',{waitUntil:'networkidle0'});
    assert.equal(await page.$$eval('.news-card', cards => cards.length),8);
    assert.equal(await page.$eval('.news-grid', x => getComputedStyle(x).gridTemplateColumns.split(' ').length),3);
    assert.ok(await page.$eval('.demo-banner',x => x.textContent.includes('Демонстрация')));
    await page.screenshot({path:path.join(artifacts,'preview-desktop.png'),fullPage:true});
    await page.setViewport({width:390,height:844,deviceScaleFactor:1});
    await page.reload({waitUntil:'networkidle0'});
    assert.equal(await page.$eval('.news-grid', x => getComputedStyle(x).gridTemplateColumns.split(' ').length),1);
    assert.ok(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth));
    await page.screenshot({path:path.join(artifacts,'preview-mobile.png'),fullPage:true});
    await page.setViewport({width:1440,height:1000,deviceScaleFactor:1});
    await Promise.all([page.waitForNavigation({waitUntil:'networkidle0'}), page.click('.news-card h3 a')]);
    assert.ok(await page.$eval('main',x => x.textContent.includes('Показать демоверсию')));
    await Promise.all([page.waitForNavigation({waitUntil:'networkidle0'}), page.click('.reading-panel.rewritten button')]);
    assert.ok(await page.$eval('main',x => x.textContent.includes('Из кэша')));
    await page.screenshot({path:path.join(artifacts,'preview-detail.png'),fullPage:true});
    assert.deepEqual(errors,[]); assert.deepEqual(external,[]);
    console.log('Desktop grid, mobile layout, no horizontal overflow, explicit POST, cache and screenshots: OK');
  } finally { await browser.close(); }
})().catch(error => { console.error(error.message); process.exitCode=1; });
