// Drives the real Typewriter.exe on Windows. Usage: node test.mjs <path to exe> <empty output folder>
import { chromium } from 'playwright-core';
import { execFileSync, spawn } from 'node:child_process';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';

const [exe, out] = process.argv.slice(2).map(p => path.resolve(p));
const sleep = ms => new Promise(done => setTimeout(done, ms));
const powershell = script => execFileSync('powershell', ['-NoProfile', '-Command', script], { encoding: 'utf8' }).trim();
// Saves the screen, and prints a small copy into the log.
function picture(name) {
  const file = path.join(out, name);
  const small = powershell(`Add-Type -AssemblyName System.Windows.Forms,System.Drawing; $b=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $i=New-Object Drawing.Bitmap $b.Width,$b.Height; [Drawing.Graphics]::FromImage($i).CopyFromScreen(0,0,0,0,$i.Size); $i.Save('${file}'); $s=New-Object Drawing.Bitmap $i,900,([int](900*$b.Height/$b.Width)); $m=New-Object IO.MemoryStream; $s.Save($m,[Drawing.Imaging.ImageFormat]::Jpeg); [Convert]::ToBase64String($m.ToArray())`);
  console.log(`PICTURE ${name} ${small}`);
}
async function until(what, check) {
  let last;
  for (let i = 0; i < 100; i++) { try { const value = await check(); if (value) return value; last = null; } catch (error) { last = error; } await sleep(200); }
  picture('failure.png');
  console.log(powershell("Get-Process Typewriter,msedgewebview2 -ErrorAction SilentlyContinue | Format-Table Id,ProcessName,MainWindowTitle | Out-String; Get-CimInstance Win32_Process -Filter \"Name='msedgewebview2.exe'\" | Select-Object -First 1 -ExpandProperty CommandLine; Get-NetTCPConnection -State Listen -ErrorAction SilentlyContinue | Where-Object LocalPort -gt 9000 | Format-Table LocalAddress,LocalPort | Out-String"));
  throw new Error('timed out: ' + what, { cause: last });
}
async function start() {
  const app = spawn(exe, { env: { ...process.env, WEBVIEW2_ADDITIONAL_BROWSER_ARGUMENTS: '--remote-debugging-port=9222' } });
  const page = await until('window opens', async () => {
    const browser = await chromium.connectOverCDP('http://127.0.0.1:9222', { timeout: 2000 });
    return browser.contexts()[0].pages().find(p => p.url().startsWith('https://typewriter.example/'));
  });
  await until('page is ready', () => page.evaluate(() => document.activeElement.id === 'page'));
  return { app, page, closed: new Promise(done => app.on('exit', done)) };
}
const close = async ({ app, closed }) => { execFileSync('taskkill', ['/PID', String(app.pid)]); assert(await Promise.race([closed.then(() => true), sleep(10000)]), 'closes'); };
// Lets this test look inside the app's page.
powershell("$k='HKCU:\\Software\\Policies\\Microsoft\\Edge\\WebView2\\AdditionalBrowserArguments'; New-Item $k -Force | Out-Null; Set-ItemProperty $k 'Typewriter.exe' '--remote-debugging-port=9222'");
const step = text => console.log('ok  ' + text);

const file = path.join(out, 'My story.docx');
let run = await start();
step('opens');
await run.page.keyboard.type('Typed on Windows.');
await run.page.evaluate(() => { save(false); });
await sleep(2500);
picture('dialog.png');
powershell(`Add-Type -AssemblyName System.Windows.Forms; (New-Object -ComObject WScript.Shell).AppActivate(${run.app.pid}) | Out-Null; Start-Sleep -Milliseconds 300; [Windows.Forms.SendKeys]::SendWait('^a'); [Windows.Forms.SendKeys]::SendWait('${file}'); [Windows.Forms.SendKeys]::SendWait('{ENTER}')`);
await until('file saved from the Windows dialog', () => existsSync(file) && run.page.evaluate(() => target && !dirty));
step('saves through the Windows dialog');
const first = readFileSync(file);
await run.page.keyboard.type(' It saves by itself.');
await until('autosave', () => !readFileSync(file).equals(first));
assert(readFileSync(file).includes('It saves by itself.'));
step('autosaves');
picture('window.png');
await run.page.keyboard.type(' Last words');
await close(run);
assert(readFileSync(file).includes('Last words'));
assert(!existsSync(file + '.typewriter-tmp'));
step('saves when closed straight after typing');

run = await start();
await until('resumes', () => run.page.evaluate(() => target?.name === 'My story.docx' && page.textContent.endsWith('Last words')));
step('reopens where it stopped');
const second = spawn(exe);
assert(await Promise.race([new Promise(done => second.on('exit', () => done(true))), sleep(8000)]), 'second copy hands over');
step('second start does not open a second window');
writeFileSync(file, 'changed elsewhere');
await run.page.keyboard.type(' more');
await until('conflict is noticed', () => run.page.evaluate(() => !document.getElementById('warning').hidden && target === null));
assert.equal(readFileSync(file, 'utf8'), 'changed elsewhere');
step('never overwrites a file changed elsewhere');
await close(run);
