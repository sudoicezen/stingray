// The plugin's settings tabs and status page (with made-up TVs from sample.js), and the phone remote page.
//   docker run --rm --network host -e J=http://DEMO:8097 -e DP=PASSWORD -v $PWD/tools/demo/browser:/w -w /w \
//     mcr.microsoft.com/playwright:v1.49.1-noble sh -c "npm i -s playwright@1.49.1 >/dev/null 2>&1; node shots.js"
const { chromium, devices } = require('playwright');
const sample = require('/w/sample.js');
(async () => {
  const J = process.env.J, b = await chromium.launch();
  const p = await b.newPage({ viewport: { width: 1440, height: 1000 }, colorScheme: 'dark' });
  await p.route('**/*', route => {
    const key = new URL(route.request().url()).pathname.replace(/^\//, '');
    if (sample[key] !== undefined && (route.request().method() === 'GET' || key === 'Stingray/Rokus/ScanAll'))
      return route.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify(sample[key]) });
    return route.continue();
  });
  await p.goto(J + '/web/#/login.html'); await p.waitForTimeout(3000);
  await p.click('text=Manual Login').catch(() => {});
  await p.fill('#txtManualName', 'demo').catch(() => {});
  await p.fill('#txtManualPassword', process.env.DP);
  await p.click('.btnSubmit, button[type=submit]'); await p.waitForTimeout(4000);
  await p.goto(J + '/web/#/configurationpage?name=Stingray%20Server'); await p.waitForTimeout(5000);
  for (const [i, t] of ['TVs', 'Live TV', 'Photos', 'Requests', 'Web'].entries()) {
    const btn = p.locator('#StingrayTabs button', { hasText: t }).first();
    if (await btn.count()) { await btn.click(); await p.waitForTimeout(1500); }
    await p.screenshot({ path: `/w/out/server-0${i + 1}-${t.replace(' ', '-').toLowerCase()}-tab.png`, fullPage: true });
  }
  await p.goto(J + '/web/#/configurationpage?name=StingrayDashboard'); await p.waitForTimeout(5000);
  await p.screenshot({ path: '/w/out/server-06-status-page.png', fullPage: true });
  const phone = await b.newPage({ ...devices['iPhone 13'], colorScheme: 'dark' });
  await phone.route('**/Stingray/Remote/Hello*', r => r.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ Tv: 'Living Room', User: 'Alex', Minutes: 690 }) }));
  await phone.route('**/Stingray/Remote/Now*', r => r.fulfill({ status: 200, contentType: 'application/json', body: JSON.stringify({ Playing: true, Name: 'Moon Cheese', Show: 'Orbit Kitchen', Detail: 'S1E3', PositionSeconds: 67, LengthSeconds: 150, Paused: false, Image: '' }) }));
  await phone.goto(J + '/Stingray/Remote/Page?t=demo'); await phone.waitForTimeout(2500);
  await phone.screenshot({ path: '/w/out/phone-remote.png' });
  await b.close();
})();
