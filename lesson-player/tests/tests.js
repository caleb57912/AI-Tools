// Runs Lesson Player in a real browser with made-up videos. Usage: node tests.js msedge chrome
// The browser's folder prompt can't be clicked by a test, so a private test folder inside the browser stands in for it.
const { chromium } = require('playwright-core');
const fs = require('fs'), http = require('http'), os = require('os'), path = require('path');

const PAGE = path.join(__dirname, '../source/Lesson-Player.html');
const sample = name => fs.readFileSync(path.join(__dirname, 'samples', name));
const MP4 = sample('lesson.mp4'), NO_LENGTH = sample('no-length.webm'), SOUND_ONLY = sample('sound-only.mp4');
const EVIL = '</script><img src=x onerror=alert(1)> $& `${1}`';
let passed = 0, failed = 0;

// ---------- Helpers ----------
// Open the page in a clean browser profile, with the folder and video prompts answered by the test
async function start(browser, group, address) {
  const context = await browser.newContext({ viewport: { width: 1400, height: 950 } });
  const page = await context.newPage();
  const check = (name, ok, detail = '') => {
    if (ok) passed++; else failed++;
    console.log(ok ? 'PASS' : 'FAIL', `${group}: ${name}`, ok ? '' : detail);
  };
  page.on('pageerror', e => check('no page errors', false, e.message));
  await page.addInitScript(() => {
    window.showDirectoryPicker = async () => (await navigator.storage.getDirectory()).getDirectoryHandle('Lessons', { create: true });
    window.showOpenFilePicker = async () => [await window.nextVideo()];
    FileSystemHandle.prototype.requestPermission = async () => 'granted';
  });
  await page.goto(address);

  const t = { browser, context, page, check };
  // Write, read and list files in the test folder. "outside" is a different folder
  t.put = (name, data, place = 'Lessons') => page.evaluate(async ([name, data, place]) => {
    let dir = await (await navigator.storage.getDirectory()).getDirectoryHandle(place, { create: true });
    const parts = name.split('/');
    while (parts.length > 1) dir = await dir.getDirectoryHandle(parts.shift(), { create: true });
    const out = await (await dir.getFileHandle(parts[0], { create: true })).createWritable();
    await out.write(Uint8Array.from(atob(data), c => c.charCodeAt(0)));
    await out.close();
  }, [name, Buffer.from(data).toString('base64'), place]);
  t.files = (at = '') => page.evaluate(async at => {
    let dir = await window.showDirectoryPicker();
    if (at) dir = await dir.getDirectoryHandle(at);
    const found = {};
    const walk = async (dir, prefix) => {
      for await (const [name, handle] of dir.entries()) {
        if (handle.kind === 'directory') { await walk(handle, prefix + name + '/'); continue; }
        if (name.endsWith('.crswap')) continue;   // The browser's temporary file while it saves
        const file = await handle.getFile();
        const url = await new Promise((done, failed) => { const reader = new FileReader(); reader.onload = () => done(reader.result); reader.onerror = () => failed(reader.error); reader.readAsDataURL(file); });
        found[prefix + name] = url.split(',')[1] || '';
      }
    };
    await walk(dir, '');
    return found;
  }, at).then(found => Object.fromEntries(Object.entries(found).map(([name, data]) => [name, Buffer.from(data, 'base64')])));
  t.open = async (name, place = 'Lessons') => {
    await page.evaluate(([name, place]) => {
      window.nextVideo = async () => (await (await navigator.storage.getDirectory()).getDirectoryHandle(place)).getFileHandle(name);
    }, [name, place]);
    await page.click(await page.isVisible('#homeOpen') ? '#homeOpen' : '#openVideo');
  };
  t.opened = name => page.waitForFunction(name => lesson && lesson.name === name && Number.isFinite(video.duration) && !video.dataset.measuring, name);
  t.saved = () => page.waitForFunction(() => lesson && !lesson.dirty && document.getElementById('saved').textContent.startsWith('Saved'));
  t.seek = async time => { await page.evaluate(time => { video.pause(); video.currentTime = time; }, time); await page.waitForFunction(() => !video.seeking); };
  t.text = id => page.textContent('#' + id);
  t.comments = () => page.locator('#comments li').count();
  await page.click('#choose');
  await page.waitForSelector('#home:not([hidden])');
  return t;
}

// ---------- Opening, commenting, saving ----------
async function lessonTests(t) {
  const { page, check } = t;
  await t.put('Lesson 2.mp4', MP4);
  await t.put('Lesson 10.mp4', MP4);
  await t.open('Lesson 2.mp4');
  await t.opened('Lesson 2.mp4');
  check('an H.264 MP4, the kind OBS makes, opens', Math.abs(await page.evaluate(() => video.duration) - 20) < .5 && !await t.text('videoError'));

  await page.evaluate(async () => { video.muted = true; video.currentTime = 5; await video.play(); });
  await page.locator('#commentText').pressSequentially('Remember <b>this</b>');
  check('video pauses while typing', await page.evaluate(() => video.paused));
  await page.press('#commentText', 'Enter');
  check('video goes on after the comment', await page.evaluate(() => !video.paused));
  const time = await page.evaluate(() => lesson.comments[0].time);
  check('comment keeps the moment typing started', time >= 5 && time < 7, time);
  check('comment is shown as plain text', await page.locator('#comments b').count() === 0);

  await t.seek(12);
  await page.fill('#commentText', 'Second');
  await page.click('#addComment');
  await page.click('#comments li:first-child button');
  await page.waitForFunction(time => Math.abs(video.currentTime - time) < .2, time);
  check('clicking a time goes there', true);
  await page.click('#marks button:nth-child(2)');
  await page.waitForFunction(() => Math.abs(video.currentTime - 12) < .2 && document.querySelectorAll('#comments li')[1].classList.contains('now'));
  check('clicking a marker goes there and highlights the comment', true);
  await page.click('#addComment');
  check('empty comment is ignored', await t.comments() === 2);

  await page.fill('#notes', 'My notes');
  for (const bad of ['', 'javascript:alert(1)', 'two words', 'file:///c:/x']) {
    await page.fill('#linkUrl', bad);
    await page.click('#addLink');
    check(`bad link "${bad}" is refused`, await t.text('linkError') && await page.locator('#links li').count() === 0);
  }
  await page.fill('#linkUrl', 'example.com/a');
  await page.fill('#linkTitle', 'Guide');
  await page.click('#addLink');
  check('link is completed with https', await page.getAttribute('#links a', 'href') === 'https://example.com/a');
  await t.saved();
  const notes = JSON.parse((await t.files())['Lesson 2.mp4.notes.json']);
  check('everything is saved next to the video', notes.notes === 'My notes' && notes.comments.length === 2 && notes.links.length === 1);

  // Editing and deleting
  await page.click('#comments li:nth-child(2) >> text=Edit');
  await page.fill('#comments textarea', 'Half');
  await t.seek(15);
  await page.fill('#commentText', 'Third');
  await page.click('#addComment');
  check('adding a comment keeps an edit in progress', await page.inputValue('#comments textarea') === 'Half');
  await page.press('#comments textarea', 'Escape');
  check('Esc cancels an edit', (await t.text('comments')).includes('Second'));
  await page.click('#comments li:nth-child(2) >> text=Edit');
  await page.fill('#comments textarea', 'Second edited');
  await page.press('#comments textarea', 'Enter');
  check('Enter saves an edit', (await t.text('comments')).includes('Second edited'));
  const remove = page.locator('#comments li').first().locator('button', { hasText: 'elete' });
  await remove.click();
  check('one click does not delete', await t.comments() === 3);
  await remove.click();
  check('second click deletes', await t.comments() === 2);

  // A comment that isn't added yet
  await page.fill('#commentText', 'Not added yet');
  await t.open('Lesson 10.mp4');
  check('opening another video does not lose a typed comment', (await t.text('status')).includes("isn't added") && await page.inputValue('#commentText') === 'Not added yet');
  await page.click('#addComment');
  check('the warning goes away once it is added', await page.isHidden('#status'));
  await t.open('Lesson 10.mp4');
  await t.opened('Lesson 10.mp4');
  check('each video has its own comments', await t.comments() === 0 && await page.inputValue('#notes') === '');

  await page.reload();
  check('access to the folder is not saved', !(await page.evaluate(() => indexedDB.databases())).length && await page.isVisible('#choose'));
  await page.click('#choose');
  await t.opened('Lesson 10.mp4');
  check('the last video opens again', true);
  await t.open('Lesson 2.mp4');
  await t.opened('Lesson 2.mp4');
  check('nothing is lost after closing', (await t.text('comments')).includes('Second edited') && (await t.text('comments')).includes('Not added yet') && await page.inputValue('#notes') === 'My notes');
  check('the video file is unchanged', (await t.files())['Lesson 2.mp4'].equals(MP4));
}

// ---------- Resources and copying videos in ----------
async function fileTests(t) {
  const { page, check } = t;
  await t.put('Intro.mp4', NO_LENGTH);   // Same name, different video
  await t.put('Intro.mp4', MP4, 'outside');
  await t.put('doc.txt', 'x', 'outside');
  await t.open('doc.txt', 'outside');
  await page.waitForSelector('#status:not([hidden])');
  check('a file that is not a video is refused', (await t.text('status')).includes('doc.txt'));
  await t.open('Intro.mp4', 'outside');
  await t.opened('Intro (2).mp4');
  check('a video from elsewhere is copied in, and nothing is overwritten', (await t.files())['Intro (2).mp4'].equals(MP4) && (await t.files())['Intro.mp4'].equals(NO_LENGTH));
  await page.fill('#notes', 'On the copy');
  await t.open('Intro.mp4', 'outside');
  await page.waitForFunction(() => !job && lesson && lesson.notes === 'On the copy' && !lesson.dirty && !writing);
  check('opening the original again goes back to its copy', !(await t.files())['Intro (3).mp4']);

  // Typing while a long copy runs
  await t.put('Long.mp4', MP4, 'outside');
  await page.evaluate(() => { const real = copyFile; copyFile = async (...all) => { await new Promise(go => { window.finishCopy = go; }); copyFile = real; return real(...all); }; });
  await t.open('Long.mp4', 'outside');
  await page.waitForFunction(() => window.finishCopy);
  await page.fill('#commentText', 'Typed during the copy');
  await page.evaluate(() => window.finishCopy());
  await page.waitForFunction(() => !job && document.getElementById('status').textContent.includes("isn't added"));
  check('a comment typed during a copy is kept', await page.inputValue('#commentText') === 'Typed during the copy' && await page.evaluate(() => lesson.name) === 'Intro (2).mp4');
  await page.fill('#commentText', '');

  // Typing while a slow disk opens another video
  await page.evaluate(() => {
    const real = FileSystemFileHandle.prototype.getFile;
    FileSystemFileHandle.prototype.getFile = async function () { if (this.name === 'Intro.mp4') { FileSystemFileHandle.prototype.getFile = real; await new Promise(go => { window.finishRead = go; }); } return real.call(this); };
  });
  await t.open('Intro.mp4');
  await page.waitForFunction(() => window.finishRead);
  await page.fill('#commentText', 'Typed while opening');
  await page.evaluate(() => window.finishRead());
  await page.waitForFunction(() => document.getElementById('status').textContent.includes("isn't added"));
  check('a comment typed while a video opens is kept', await page.inputValue('#commentText') === 'Typed while opening');
  await page.fill('#commentText', '');

  const file = (name, text) => ({ name, mimeType: '', buffer: Buffer.from(text) });
  await page.setInputFiles('#filePick', [file('sheet.pdf', '%PDF-1.4')]);
  await page.waitForFunction(() => document.querySelectorAll('#files li').length === 1);
  await page.setInputFiles('#filePick', [file('sheet.pdf', 'other'), file('page.html', '<script>1</script>')]);
  await page.waitForFunction(() => document.querySelectorAll('#files li').length === 3);
  check('two files with the same name are both kept', (await t.text('files')).includes('sheet (2).pdf'));
  const [download] = await Promise.all([page.waitForEvent('download'), page.click('text=page.html')]);
  check('a web page file is downloaded, not run', download.suggestedFilename() === 'page.html');

  // The browser refuses some files, and the rest should still be copied
  await page.evaluate(() => {
    const real = FileSystemDirectoryHandle.prototype.getFileHandle;
    FileSystemDirectoryHandle.prototype.getFileHandle = function (name, options) { return name.endsWith('.lnk') && options ? Promise.reject(new TypeError('Name is not allowed.')) : real.call(this, name, options); };
    // A file that fails the browser's safety check
    const write = FileSystemFileHandle.prototype.createWritable;
    FileSystemFileHandle.prototype.createWritable = function (...all) { return this.name.endsWith('.exe') ? Promise.reject(new DOMException('Blocked by Safe Browsing.', 'AbortError')) : write.apply(this, all); };
  });
  await page.setInputFiles('#filePick', [file('bad.lnk', 'x'), file('unsafe.exe', 'x'), file('good.txt', 'x')]);
  await page.waitForFunction(() => document.querySelectorAll('#files li').length === 4);
  check('one file that can\'t be copied doesn\'t stop the others', (await t.text('files')).includes('good.txt') && (await t.text('fileError')).includes('bad.lnk'));
  check('a file the browser blocks is explained', /unsafe\.exe.*may be unsafe/.test(await t.text('fileError')) && !(await t.files())['Intro (2).mp4 files/unsafe.exe']);

  // Cancel in the middle
  await page.evaluate(() => {
    const watch = new MutationObserver(() => { if (/[1-9]\d?%/.test(document.getElementById('jobText').textContent)) { watch.disconnect(); document.getElementById('cancelJob').click(); } });
    watch.observe(document.getElementById('jobText'), { childList: true });
  });
  await page.setInputFiles('#filePick', [{ name: 'big.bin', mimeType: '', buffer: Buffer.alloc(4e7) }]);
  await page.waitForFunction(() => !job && document.getElementById('jobBar').hidden);
  check('a cancelled copy leaves nothing behind', !(await t.files())['Intro (2).mp4 files/big.bin']);

  await t.put('Intro (2).mp4 files/desktop.ini', 'x');
  await page.evaluate(() => drawFiles());
  check('hidden Windows files are not listed', !(await t.text('files')).includes('desktop.ini'));
}

// ---------- When things go wrong ----------
async function problemTests(t) {
  const { page, check } = t;
  page.on('dialog', dialog => dialog.accept());
  await t.put('Broken.mp4', 'nope');
  await t.open('Broken.mp4');
  await page.waitForFunction(() => document.getElementById('videoError').textContent);
  check('a video that can\'t be played is explained', true);
  await t.put('Sound.mp4', SOUND_ONLY);
  await t.open('Sound.mp4');
  await t.opened('Sound.mp4');
  check('sound without a picture is explained', (await t.text('videoError')).includes('not the picture'));
  await t.put('Live.webm', NO_LENGTH);
  await t.open('Live.webm');
  await t.opened('Live.webm');
  check('a recording with no length gets one', Math.abs(await page.evaluate(() => video.duration) - 20) < .5 && !await t.text('videoError'));

  await page.evaluate(() => openLesson('Not there.mp4'));
  check('a missing video is explained', (await t.text('status')).includes('moved') && await page.evaluate(() => lesson.name) === 'Live.webm');

  await page.evaluate(() => { video.dataset.measuring = '1'; video.currentTime = 15; });
  await page.fill('#commentText', 'Early');
  check('a comment typed while the length is worked out is at the start', await page.evaluate(() => commentTime) === 0);
  await page.evaluate(() => { delete video.dataset.measuring; });
  await page.fill('#commentText', '');

  // Clicking a comment before the length is known
  await t.put('Early.webm', NO_LENGTH);
  await t.put('Early.webm.notes.json', '{"comments":[{"time":8,"text":"Here"}]}');
  await page.evaluate(() => { video.addEventListener('loadedmetadata', () => document.querySelector('#comments button').click(), { once: true }); });
  await t.open('Early.webm');
  await t.opened('Early.webm');
  await page.waitForFunction(() => !video.seeking);
  check('a comment clicked while the length is worked out is not forgotten', Math.abs(await page.evaluate(() => video.currentTime) - 8) < .2);
  await t.open('Live.webm');
  await t.opened('Live.webm');

  // Permission lost while typing, then given back
  await page.evaluate(() => {
    const real = FileSystemFileHandle.prototype.createWritable;
    FileSystemFileHandle.prototype.createWritable = async () => { throw new DOMException('test', 'NotAllowedError'); };
    FileSystemHandle.prototype.requestPermission = async () => { FileSystemFileHandle.prototype.createWritable = real; return 'granted'; };
  });
  await page.fill('#notes', 'Keep me');
  await page.click('text=Try saving again');
  await t.saved();
  check('notes are saved after permission is given back', (await t.files())['Live.webm.notes.json'].includes('Keep me') && await page.isHidden('#status'));

  // A sync program rewrites the same text, which only changes the date
  const file = 'Live.webm.notes.json';
  await t.put(file, (await t.files())[file]);
  await page.fill('#notes', 'After sync');
  await t.saved();
  check('a new date on the same notes is not a conflict', (await t.files())[file].includes('After sync'));
  await t.put(file, '{"notes":"from elsewhere"}');
  await page.fill('#notes', 'clobber?');
  await page.waitForFunction(() => document.getElementById('status').textContent.includes('not saved'));
  check('changes made by another program are not overwritten', (await t.files())[file].includes('elsewhere'));

  await page.reload();
  await page.click('#choose');
  await t.opened('Live.webm');
  for (const [name, text] of [['damaged', '{bad'], ['newer', '{"format":2,"notes":"x"}']]) {
    await t.put(name + '.mp4', MP4);
    await t.put(name + '.mp4.notes.json', text);
    await t.open(name + '.mp4');
    await t.opened(name + '.mp4');
    check(`${name} notes are left alone`, await page.isDisabled('#notes') && String((await t.files())[name + '.mp4.notes.json']) === text);
  }
  // Follow the page's own advice: fix the file, then open the video again
  await t.put('damaged.mp4', MP4);
  await t.open('damaged.mp4');
  await t.opened('damaged.mp4');
  await t.put('damaged.mp4.notes.json', '{"notes":"repaired"}');
  await t.open('damaged.mp4');
  await page.waitForFunction(() => lesson && lesson.notes === 'repaired', null, { timeout: 5000 });
  check('a repaired notes file opens again', await page.isEnabled('#notes') && await page.isHidden('#status'));
  await t.put('damaged.mp4.notes.json', '{"notes":"from another window"}');
  await t.open('damaged.mp4');
  await page.waitForFunction(() => lesson && lesson.notes === 'from another window', null, { timeout: 5000 });
  check('opening the same video again shows newer notes', true);

  await t.put('Empty.mp4', MP4);
  await t.put('Empty.mp4.notes.json', '');
  await t.open('Empty.mp4');
  await t.opened('Empty.mp4');
  await page.fill('#notes', 'Written');
  await t.saved();
  check('an empty notes file can be used', (await t.files())['Empty.mp4.notes.json'].includes('Written'));

  // A folder that disappears while the browser's prompt is open
  await page.reload();
  await page.evaluate(() => {
    window.showDirectoryPicker = async () => {
      const root = await navigator.storage.getDirectory(), dir = await root.getDirectoryHandle('Gone', { create: true });
      await root.removeEntry('Gone');
      return dir;
    };
  });
  await page.click('#choose');
  await page.waitForSelector('#status:not([hidden])');
  check('a missing folder is explained', (await t.text('status')).includes('moved') && await page.isVisible('#start'));

  // Opened by double-click, as people will
  const local = await t.context.newPage();
  await local.goto('file://' + PAGE.replace(/\\/g, '/').replace(/^(?!\/)/, '/'));
  check('works when opened from disk', await local.isEnabled('#choose') && await local.evaluate(() => { rememberVideo('v'); return lastVideo() === 'v'; }));
}

// ---------- Sharing ----------
async function shareTests(t) {
  const { page, check } = t;
  const NAME = 'Tom & Jerry #1 50% v1.2', VIDEO = NAME + '.mp4';
  const share = async () => { await page.click('#share'); await page.waitForFunction(() => !job && !document.getElementById('share').disabled); return t.text('shareStatus'); };
  // Copy a shared folder to the real disk, the way another person would get it
  const toDisk = async folder => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'lesson-share-'));
    for (const [name, data] of Object.entries(await t.files(folder))) { fs.mkdirSync(path.dirname(path.join(dir, name)), { recursive: true }); fs.writeFileSync(path.join(dir, name), data); }
    return dir;
  };
  const address = dir => 'file://' + path.join(dir, 'Start here.html').replace(/\\/g, '/').replace(/^(?!\/)/, '/');
  const made = [];

  await t.put(VIDEO, MP4);
  await t.open(VIDEO);
  await t.opened(VIDEO);
  await t.seek(7);
  await page.fill('#commentText', EVIL);
  await page.click('#share');
  check('sharing waits for a comment that is not added', (await t.text('status')).includes("isn't added"));
  await page.click('#addComment');
  await page.fill('#notes', 'Line 1\nLine 2 ' + EVIL);
  await page.fill('#linkUrl', 'example.com');
  await page.click('#addLink');
  await page.setInputFiles('#filePick', [{ name: 'work sheet #2.txt', mimeType: 'text/plain', buffer: Buffer.from('hello') }]);
  await page.waitForSelector('#files li');
  await t.put(VIDEO + ' files/desktop.ini', 'x');
  check('sharing finishes', (await share()).startsWith('Done'));

  const first = await toDisk(NAME + ' to share');
  made.push(first);
  check('only the page, the video and the files are in it', fs.readdirSync(first).sort().join() === ['Start here.html', VIDEO, 'files'].sort().join() && fs.readdirSync(path.join(first, 'files')).join() === 'work sheet #2.txt');
  const viewer = await t.context.newPage();
  viewer.on('pageerror', e => check('no viewer errors', false, e.message));
  viewer.on('console', m => m.type() === 'error' && check('no viewer errors', false, m.text()));
  viewer.on('dialog', dialog => { check('typed text never runs as code', false); dialog.dismiss(); });
  await viewer.goto(address(first));
  await viewer.waitForFunction(() => Number.isFinite(document.getElementById('video').duration));
  check('the shared video plays from disk', await viewer.evaluate(async () => { const v = document.getElementById('video'); v.muted = true; await v.play(); v.pause(); return v.duration > 19; }));
  await viewer.click('#comments button');
  await viewer.waitForFunction(() => Math.abs(document.getElementById('video').currentTime - 7) < .2 && document.querySelector('.now'));
  check('shared comments jump to their moment', true);
  check('shared text is exact', await viewer.textContent('#comments .text') === EVIL && await viewer.textContent('#notes') === 'Line 1\nLine 2 ' + EVIL);
  check('viewers have nothing to edit', await viewer.locator('textarea, input').count() === 0);
  const [popup] = await Promise.all([viewer.waitForEvent('popup'), viewer.click('#files a')]);
  await popup.waitForLoadState();
  check('shared files open', (await popup.textContent('body')).includes('hello'));
  await viewer.bringToFront();
  await viewer.setViewportSize({ width: 390, height: 800 });
  check('fits a phone screen', await viewer.evaluate(() => document.documentElement.scrollWidth <= 390));
  await viewer.setViewportSize({ width: 1400, height: 950 });

  await page.bringToFront();
  for (const id of ['shareComments', 'shareNotes', 'shareLinks', 'shareFiles']) await page.uncheck('#' + id);
  await share();
  const second = await toDisk(NAME + ' to share (2)');
  made.push(second);
  const html = fs.readFileSync(path.join(second, 'Start here.html'), 'utf8');
  check('parts that are not ticked are left out', !html.includes('Line 1') && !html.includes('example.com') && !html.includes('onerror=') && fs.readdirSync(second).length === 2);
  await viewer.goto(address(second));
  check('empty sections take no space', await viewer.isHidden('#right') && await viewer.isHidden('#links') && await viewer.evaluate(() => document.getElementById('video').clientWidth > 1200));

  await page.check('#shareFiles');
  await t.put(VIDEO + ' files/big.bin', Buffer.alloc(4e7));
  await page.evaluate(() => {
    const watch = new MutationObserver(() => { if (/[1-9]\d?%/.test(document.getElementById('jobText').textContent)) { watch.disconnect(); document.getElementById('cancelJob').click(); } });
    watch.observe(document.getElementById('jobText'), { childList: true });
  });
  check('a cancelled share leaves nothing behind', (await share()).startsWith('Cancelled') && !Object.keys(await t.files()).some(name => name.includes('(3)')));
  check('the video and its files are unchanged', (await t.files())[VIDEO].equals(MP4) && !!(await t.files())[VIDEO + ' files/work sheet #2.txt']);
  for (const dir of made) fs.rmSync(dir, { recursive: true, force: true });
}

// ---------- Run ----------
// A test that gets stuck counts as a failure
setTimeout(() => { console.log('FAIL: the tests took more than 5 minutes'); process.exit(1); }, 300000).unref();
(async () => {
  const server = http.createServer((request, response) => response.writeHead(200, { 'Content-Type': 'text/html' }).end(fs.readFileSync(PAGE))).listen(0, '127.0.0.1');
  await new Promise(ready => server.once('listening', ready));
  const address = `http://localhost:${server.address().port}/`;
  for (const channel of process.argv.slice(2).length ? process.argv.slice(2) : ['msedge']) {
    const browser = await chromium.launch(channel.includes('/') ? { executablePath: channel } : { channel });
    console.log(`\n${channel} ${browser.version()}`);
    const groups = { Lesson: lessonTests, Files: fileTests, Problems: problemTests, Sharing: shareTests };
    await Promise.all(Object.entries(groups).map(async ([name, run]) => {
      try { await run(await start(browser, name, address)); }
      catch (e) { failed++; console.log('FAIL', `${name}: stopped early`, e.message); }
    }));
    await browser.close();
  }
  server.close();
  console.log(`\n${failed ? 'FAIL' : 'PASS'}: ${passed} checks passed, ${failed} failed`);
  process.exit(failed ? 1 : 0);
})();
