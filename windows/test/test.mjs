// Uses the real Typewriter.exe on Windows through the keyboard. Usage: node test.mjs <path to exe> <empty output folder>
import { execFileSync, spawn } from 'node:child_process';
import { existsSync, readFileSync, utimesSync, writeFileSync } from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';

const [exe, out] = process.argv.slice(2).map(p => path.resolve(p));
const sleep = ms => new Promise(done => setTimeout(done, ms));
const powershell = script => execFileSync('powershell', ['-NoProfile', '-EncodedCommand', Buffer.from("$ProgressPreference='SilentlyContinue'; " + script, 'utf16le').toString('base64')], { encoding: 'utf8' }).trim();
// Saves the screen, and prints a small copy into the log.
function picture(name) {
  const small = powershell(`Add-Type -AssemblyName System.Windows.Forms,System.Drawing; $b=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $i=New-Object Drawing.Bitmap $b.Width,$b.Height; [Drawing.Graphics]::FromImage($i).CopyFromScreen(0,0,0,0,$i.Size); $i.Save('${path.join(out, name)}'); $s=New-Object Drawing.Bitmap $i,900,([int](900*$b.Height/$b.Width)); $m=New-Object IO.MemoryStream; $s.Save($m,[Drawing.Imaging.ImageFormat]::Jpeg); [Convert]::ToBase64String($m.ToArray())`);
  console.log(`PICTURE ${name} ${small}`);
}
// The lamp makes some of the window bright; a window that failed to draw is one flat dark colour.
function drawn(name) {
  const light = Number(powershell(`Add-Type -AssemblyName System.Drawing; $i=New-Object Drawing.Bitmap '${path.join(out, name)}'; $most=0; for($x=20;$x -lt $i.Width-20;$x+=12){for($y=60;$y -lt $i.Height-120;$y+=12){$b=$i.GetPixel($x,$y).GetBrightness(); if($b -gt $most){$most=$b}}}; [int]($most*100)`));
  assert(light > 45, `${name} is blank (brightness ${light})`);
}
async function until(what, check) {
  for (let i = 0; i < 60; i++) { try { if (check()) return; } catch {} await sleep(200); }
  picture('failure.png');
  throw new Error('timed out: ' + what);
}
let app, closed;
const keys = (...all) => powershell(`Add-Type -AssemblyName System.Windows.Forms; [void](New-Object -ComObject WScript.Shell).AppActivate(${app.pid}); Start-Sleep -Milliseconds 200; ${all.map(k => `[Windows.Forms.SendKeys]::SendWait('${k}')`).join('; Start-Sleep -Milliseconds 150; ')}`);
// SendKeys lets go of Ctrl before the page sees it, so hold it for as long as a hand would.
const ctrl = letter => powershell(`Add-Type -Name Keys -Namespace Test -MemberDefinition '[DllImport("user32.dll")] public static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);'; foreach ($k in @(17,0),@(${letter.charCodeAt(0)},0),@(${letter.charCodeAt(0)},2),@(17,2)) { [Test.Keys]::keybd_event($k[0], 0, $k[1], [UIntPtr]::Zero); Start-Sleep -Milliseconds 80 }`);
async function start() { app = spawn(exe); closed = new Promise(done => app.on('exit', done)); await sleep(6000); }
async function close() { execFileSync('taskkill', ['/PID', String(app.pid)]); assert(await Promise.race([closed.then(() => true), sleep(10000)]), 'closes'); }
async function openFile(name) {
  ctrl('O'); await sleep(2500);
  keys('%n', name, '{ENTER}'); await sleep(1200);   // Alt+N: the File name box
  // The first Enter may only accept the suggestion Windows makes for the name.
  const waiting = () => powershell("(New-Object -ComObject WScript.Shell).AppActivate('Open')") === 'True';
  if (waiting()) { console.log('Open window still there after Enter'); picture('open.png'); powershell("Add-Type -AssemblyName System.Windows.Forms; [Windows.Forms.SendKeys]::SendWait('{ENTER}')"); await sleep(1500); }
  assert(!waiting(), 'Open window closes');
}
const step = text => console.log('ok  ' + text);

const file = path.join(out, 'Vol. 2 draft.docx'), notes = path.join(out, 'notes.txt'), text = () => readFileSync(file, 'utf8');
await start();
keys('Typed on Windows. ', 'I did not recieve it. ');
ctrl('S');
await sleep(2500);
picture('dialog.png');
keys(file.replace('.docx', ''), '{ENTER}');   // the dot must not be taken for an extension
await until('saved through the Windows dialog', () => text().includes('Typed on Windows.'));
step('saves through the Windows dialog');
await sleep(1000);
keys('It saves by itself.');
await until('autosave', () => text().includes('It saves by itself.'));
step('autosaves');
picture('window.png');
keys('{F11}'); await sleep(1500); picture('fullscreen.png'); keys('{F11}'); await sleep(1000);
keys(' Last words');
await close();
assert(text().includes('It saves by itself. Last words'));
assert(!existsSync(file + '.typewriter-tmp'));
step('saves when closed straight after typing');

await start();
picture('reopened.png');
const second = spawn(exe);
assert(await Promise.race([new Promise(done => second.on('exit', () => done(true))), sleep(8000)]), 'second copy hands over');
step('second start does not open a second window');
keys(' and more');
await until('continues in the same file', () => text().includes('Last words and more'));
step('reopens where it stopped, in the same file');
utimesSync(file, new Date(), new Date(Date.now() - 5000));
keys(' after a sync');
await until('a new date alone is no conflict', () => text().includes('more after a sync'));
step('ignores a changed date');
powershell(`Add-Type -Name Win -Namespace Test -MemberDefinition '[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr window, int command);'; $w=(Get-Process -Id ${app.pid}).MainWindowHandle; [void][Test.Win]::ShowWindow($w, 6); Start-Sleep 1; [void][Test.Win]::ShowWindow($w, 9); Start-Sleep 1`);
keys(' and minimising');
await until('types after minimising', () => text().includes('sync and minimising'));
picture('minimised.png'); drawn('minimised.png');
step('ready to type after minimising');
for (let i = 0; i < 4; i++) ctrl(String.fromCharCode(187));   // the plus key
await sleep(800); picture('zoomed.png'); ctrl('0'); await sleep(500);
ctrl('P'); await sleep(5000); picture('print.png'); keys('{ESC}'); await sleep(2000); picture('printed.png');
writeFileSync(notes, 'From Notepad');
const story = text();
await openFile(notes);
keys(' and Typewriter');
await until('opened file autosaves', () => readFileSync(notes, 'utf8') === 'From Notepad and Typewriter');
assert.equal(text(), story);
step('opens another file and saves only that one');
await openFile(file);
writeFileSync(file, 'changed elsewhere');
keys(' again');
await sleep(4000);
assert.equal(text(), 'changed elsewhere');
picture('conflict.png');
step('never overwrites a file changed elsewhere');
await close();
