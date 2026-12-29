import assert from 'node:assert/strict';
import { verify } from './browser.mjs';

const rom = (name, bytes) => ({ name, mimeType: 'application/octet-stream', buffer: Buffer.from(bytes) });

await verify(async (page, checkPage) => {
  const status = await page.textContent('#status');
  assert.match(status, /\.NET 11\./);
  console.log(`✓ ${status}`);

  // 같은 프레임에 시작과 이동을 짧게 누른다. 첫 위치는 20, 왼쪽으로 한 칸 움직이면 18이다.
  await page.waitForFunction(() => Number(document.querySelector('#cycles').textContent) > 100);
  await page.click('#play');
  await page.keyboard.press('w');
  await page.keyboard.press('q');
  await page.click('#play');
  await page.waitForFunction(() => {
    const x = parseInt(document.querySelector('#reg-v3').textContent, 16);
    return x > 0 && x < 20;
  }, undefined, { timeout: 3000 });
  await page.keyboard.press('f');
  assert.match(await page.textContent('#last-key'), /F → E/);
  console.log('✓ 게임 시작과 동시에 누른 이동 키와 게임에서 쓰지 않는 키의 입력 표시');

  await page.selectOption('#rom-select', 'keypad');
  // 글자와 겹치지 않는 각 칸의 왼쪽 위 픽셀로 실제 롬의 반전 상태를 읽는다.
  const waitForKeys = keys => page.waitForFunction(expected => {
    const pixels = document.querySelector('#screen').getContext('2d').getImageData(0, 0, 64, 32).data;
    return [...'123C456D789EA0BF'].every((key, cell) => {
      const pixel = Math.floor(cell / 4) * 8 * 64 + 13 + cell % 4 * 10;
      return (pixels[pixel * 4] > 180) === expected.includes(key);
    });
  }, keys, { timeout: 3000 });
  for (const [keys, expected] of [['1234', '123C'], ['qwer', '456D'], ['asdf', '789E'], ['zcvf', 'ABFE'], ['zxcv', 'A0BF']]) {
    for (let i = 0; i < keys.length; i++) {
      await page.keyboard.down(keys[i]);
      assert.ok((await page.textContent('#last-key')).includes(`${keys[i].toUpperCase()} → ${expected[i]}`));
    }
    await waitForKeys(expected);
    await page.keyboard.up(keys[0]);
    await waitForKeys(expected.slice(1));
    for (const key of keys.slice(1)) await page.keyboard.up(key);
    await waitForKeys('');
  }
  console.log('✓ 16개 키 대응·동시 입력·일부 키 해제·전체 해제');

  await page.selectOption('#rom-select', 'steps');
  for (let n = 0; n < 3; n++) await page.click('#step');
  assert.equal(await page.textContent('#reg-v0'), '20');
  assert.equal(await page.textContent('#reg-pc'), '206');
  await page.click('#step');
  assert.equal(await page.textContent('#reg-v1'), 'E7');
  assert.equal(await page.textContent('#reg-vf'), '00');
  await page.selectOption('#rom-select', 'opcheck');
  await page.waitForFunction(() => document.querySelector('#reg-ve').textContent === '12');
  assert.ok(await page.isHidden('#trap'));
  console.log('✓ 한 명령 실행·빌림 플래그·내장 명령어 검사');

  // FX0A는 키를 눌렀다 떼면 해당 레지스터에 키 번호를 남긴다.
  const [picker] = await Promise.all([page.waitForEvent('filechooser'), page.click('.file-button')]);
  await picker.setFiles(rom('keys.bin', [0xf0, 0x0a, 0xf1, 0x0a, 0x12, 0x04]));
  await page.waitForFunction(() => document.querySelector('#rom-select').value === 'file');
  await page.keyboard.press('Space');
  await page.waitForFunction(() => document.querySelector('#reg-v0').textContent === '05');
  await page.click('#sound');
  await page.keyboard.press('ArrowLeft');
  await page.waitForFunction(() => document.querySelector('#reg-v1').textContent === '04');
  await page.click('#reset');
  await page.keyboard.press('ArrowRight');
  await page.waitForFunction(() => document.querySelector('#reg-v0').textContent === '06');
  console.log('✓ 파일 선택·소리·재시작 클릭 후 공백 키와 방향키 입력');

  await page.press('#reset', 'Space');
  assert.equal(await page.textContent('#reg-v0'), '00');
  assert.equal(await page.evaluate(() => document.activeElement.id), 'reset');
  await page.keyboard.press('Tab');
  await page.keyboard.press('Enter');
  assert.equal(await page.evaluate(() => document.activeElement.id), 'sound');
  console.log('✓ 키보드로 버튼 실행 시 초점과 탭 이동 유지');

  await page.setInputFiles('#rom-file', rom('bad.ch8', [0xff, 0xff]));
  await page.waitForSelector('#trap');
  assert.match(await page.textContent('#trap'), /FFFF/);
  const [keyboardPicker] = await Promise.all([page.waitForEvent('filechooser'), page.press('#rom-file', 'Enter')]);
  await keyboardPicker.setFiles(rom('long-extensionless-chip8-program-for-small-screens', [0x60, 0x2a, 0x12, 0x02]));
  await page.waitForFunction(() => document.querySelector('#reg-v0').textContent === '2A');
  assert.equal(await page.evaluate(() => document.activeElement.id), 'rom-file');
  assert.ok(await page.isHidden('#trap'));
  await checkPage();
  await page.setInputFiles('#rom-file', rom('large.ch8', new Uint8Array(3585)));
  await page.waitForFunction(() => document.querySelector('#rom-message').textContent.includes('너무 큽니다'));
  assert.equal(await page.textContent('#reg-v0'), '2A');
  console.log('✓ 잘못된 명령 중지·외부 롬 복구·메모리 한도 초과 시 기존 롬 유지');
});
