import { boot, ready, fail, surface } from './lab.js';

const FRAME = 1000 / 60;
const BEEPING = 1, HALTED = 2;

const SAMPLES = {
  starfall: {
    title: '별비 피하기 (게임)',
    autoplay: true,
    roles: { 4: '왼쪽', 5: '시작', 6: '오른쪽' },
    help: '키보드 W 또는 화면의 5로 시작하세요. Q·E 또는 ← →로 우주선을 움직여 별을 피합니다. 별 하나에 1점, 기회는 3번입니다. 20점부터 빨라집니다.',
    registers: '별비 피하기에서는 V3가 우주선의 가로 위치, VB가 점수, VC가 남은 기회입니다.',
  },
  keypad: {
    title: '키패드 점검',
    autoplay: true,
    roles: {},
    help: '키보드의 1234 / QWER / ASDF / ZXCV를 눌러 보세요. 여러 키를 함께 누르면 해당 칸이 모두 반전되고, 떼면 원래대로 돌아옵니다.',
    registers: 'V4~V7은 위에서부터 한 줄씩, 누른 키를 왼쪽부터 1·2·4·8로 더해 표시합니다. 한 줄을 모두 누르면 0F입니다.',
  },
  opcheck: {
    title: '명령어 점검',
    autoplay: true,
    roles: {},
    help: '주요 명령 18가지를 스스로 검사합니다. 체크 표시와 18이 보이면 모두 통과이고, X 표시와 숫자는 실패한 검사 번호입니다.',
    registers: 'VE는 검사 번호입니다. 마지막 검사인 18은 16진수로 12입니다.',
  },
  steps: {
    title: '단계 실행 예제',
    autoplay: false,
    roles: {},
    help: '“한 명령”을 눌러 25 + 7을 계산하고 화면에 32를 그리는 과정을 따라가 보세요. 바뀐 값은 초록색으로 표시됩니다.',
    registers: '처음 세 명령을 실행하면 V0에 25와 7을 더한 값이 남습니다. 16진수 20은 십진수 32입니다.',
  },
};

// 물리 키 위치(event.code)를 쓰므로 한글 입력 상태에서도 동작한다. 순서는 4×4 키패드 배치와 같다.
const KEY_CODES = {
  Digit1: 0x1, Digit2: 0x2, Digit3: 0x3, Digit4: 0xc,
  KeyQ: 0x4, KeyW: 0x5, KeyE: 0x6, KeyR: 0xd,
  KeyA: 0x7, KeyS: 0x8, KeyD: 0x9, KeyF: 0xe,
  KeyZ: 0xa, KeyX: 0x0, KeyC: 0xb, KeyV: 0xf,
};
const ALIASES = { ArrowLeft: 0x4, ArrowRight: 0x6, Space: 0x5 };
const keyLabel = code => code.replace(/^(Digit|Key)/, '');
const KIND_LABELS = { last: '직전', now: '실행 예정', next: '' };

const $ = id => document.getElementById(id);
const hex = (value, width) => value.toString(16).toUpperCase().padStart(width, '0');

function element(tag, text) {
  const node = document.createElement(tag);
  node.textContent = text;
  return node;
}

function start(api, runtime) {
  const screen = $('screen');
  const draw = surface(screen, runtime);
  const romSelect = $('rom-select');
  const fileInput = $('rom-file');
  const playButton = $('play');
  const stepButton = $('step');
  const resetButton = $('reset');
  const soundButton = $('sound');
  const actionButtons = [playButton, stepButton, resetButton, soundButton];
  const speedSlider = $('speed');
  const message = $('rom-message');
  const trapBox = $('trap');

  let playing = false;
  let halted = false;
  let speed;
  let accumulator = 0;
  let previous;
  let stateShownAt = 0;
  let shownValues = [];
  let loadRequest = 0;
  let fileRom;
  let fileOption;

  // 소리: 사용자가 켜기 전에는 AudioContext를 만들지 않는다.
  let audio;
  let volume;
  let soundOn = false;
  let audible = false;

  function setBeep(active) {
    const next = active && soundOn;
    if (!volume || next === audible) return;
    audible = next;
    volume.gain.setTargetAtTime(next ? 0.04 : 0, audio.currentTime, 0.004);
  }

  soundButton.addEventListener('click', async () => {
    try {
      if (!audio) {
        audio = new AudioContext();
        volume = new GainNode(audio, { gain: 0 });
        const buzzer = new OscillatorNode(audio, { type: 'square', frequency: 440 });
        buzzer.connect(volume).connect(audio.destination);
        buzzer.start();
      }
      await audio.resume();
    } catch (error) {
      console.error(error);
      message.textContent = '이 브라우저에서는 소리를 낼 수 없습니다.';
      return;
    }
    soundOn = !soundOn;
    soundButton.textContent = soundOn ? '소리 끄기' : '소리 켜기';
    if (!soundOn) {
      setBeep(false);
      return;
    }
    const chirp = new OscillatorNode(audio, { type: 'square', frequency: 660 });
    chirp.connect(new GainNode(audio, { gain: 0.04 })).connect(audio.destination);
    chirp.start();
    chirp.stop(audio.currentTime + 0.08);
  });

  // 키패드와 입력
  const keypad = $('keypad');
  const lastKey = $('last-key');
  const buttons = new Map();
  for (const [code, key] of Object.entries(KEY_CODES)) {
    const button = document.createElement('button');
    button.type = 'button';
    button.dataset.key = hex(key, 1);
    button.append(element('b', button.dataset.key), element('kbd', keyLabel(code)), element('small', ''));
    keypad.append(button);
    buttons.set(key, button);
  }

  const holders = new Map(); // 입력 출처(키보드 code, 포인터 id) → CHIP-8 키

  function press(source, key) {
    if (holders.has(source)) return;
    holders.set(source, key);
    api.SetKey(key, true);
    const button = buttons.get(key);
    button.classList.add('down');
    const label = source.startsWith('pointer') ? '화면' : keyLabel(source);
    const role = romSelect.value === 'starfall' ? SAMPLES.starfall.roles[key] ?? '이 게임에서는 미사용' : '';
    lastKey.textContent = `${label} → ${button.dataset.key}${role ? ` · ${role}` : ''}`;
  }

  function release(source) {
    const key = holders.get(source);
    if (key === undefined) return;
    holders.delete(source);
    if ([...holders.values()].includes(key)) return;
    api.SetKey(key, false);
    buttons.get(key).classList.remove('down');
  }

  function releaseAll() {
    for (const source of [...holders.keys()]) release(source);
  }

  for (const [key, button] of buttons) {
    button.addEventListener('pointerdown', event => {
      if (event.button !== 0) return;
      event.preventDefault();
      button.setPointerCapture(event.pointerId);
      press(`pointer${event.pointerId}`, key);
    });
    button.addEventListener('lostpointercapture', event => release(`pointer${event.pointerId}`));
  }
  keypad.addEventListener('contextmenu', event => event.preventDefault());

  function keyFor(event) {
    if (event.ctrlKey || event.metaKey || event.altKey) return undefined;
    const padButton = event.target.closest?.('[data-key]');
    if (padButton && (event.code === 'Space' || event.code === 'Enter')) return parseInt(padButton.dataset.key, 16);
    if (event.code in KEY_CODES) return KEY_CODES[event.code];
    // 화살표·스페이스는 다른 조작 요소의 기본 동작을 빼앗지 않는 곳에서만 받는다.
    if (event.target === document.body || event.target === screen) return ALIASES[event.code];
    return undefined;
  }

  addEventListener('keydown', event => {
    const key = keyFor(event);
    if (key === undefined) return;
    event.preventDefault();
    press(event.code, key);
  });
  addEventListener('keyup', event => release(event.code));
  addEventListener('blur', releaseAll);
  document.addEventListener('visibilitychange', () => {
    if (!document.hidden) return;
    releaseAll();
    setBeep(false);
  });

  // CPU 상태
  const registerList = $('registers');
  const cells = ['pc', 'i', 'sp', 'dt', 'st'].map(name => $(`reg-${name}`));
  for (let index = 0; index < 16; index++) {
    const box = document.createElement('div');
    const value = element('dd', '00');
    value.id = `reg-v${hex(index, 1).toLowerCase()}`;
    box.append(element('dt', `V${hex(index, 1)}`), value);
    registerList.append(box);
    cells.push(value);
  }

  function showListing() {
    const rows = api.Listing();
    const items = [];
    let mnemonic = '—';
    let meaning = '';
    for (let offset = 0; offset < rows.length; offset += 5) {
      const [kind, address, opcode, text, explanation] = rows.slice(offset, offset + 5);
      const item = document.createElement('li');
      item.dataset.kind = kind;
      item.append(element('span', KIND_LABELS[kind]), element('span', address), element('span', opcode), element('span', text));
      items.push(item);
      if (kind === 'now') {
        item.setAttribute('aria-current', 'step');
        mnemonic = text;
        meaning = explanation;
      }
    }
    $('listing').replaceChildren(...items);
    $('instruction').textContent = mnemonic;
    $('instruction-help').textContent = meaning;
  }

  function showState(highlight = false) {
    const state = api.State();
    const [pc, i, sp, dt, st, cycles] = state;
    // int[]는 Int32Array로 넘어올 수 있으므로 문자열로 바꿀 때는 Array.from을 쓴다.
    const values = [hex(pc, 3), hex(i, 3), String(sp), hex(dt, 2), hex(st, 2), ...Array.from(state.slice(6, 22), value => hex(value, 2))];
    values.forEach((text, index) => {
      cells[index].textContent = text;
      cells[index].parentElement.classList.toggle('changed', highlight && shownValues[index] !== text);
    });
    shownValues = values;
    $('stack').textContent = Array.from(state.slice(22, 22 + sp), address => hex(address, 3)).join(' → ') || '비어 있음';
    $('cycles').textContent = String(cycles);
    showListing();
  }

  // 실행 제어
  function updateControls() {
    const running = playing && !halted;
    playButton.textContent = running ? '일시정지' : '실행';
    playButton.disabled = halted;
    stepButton.disabled = halted;
    trapBox.hidden = !halted;
    $('run-state').textContent = halted ? '오류로 멈춤' : running ? '실행 중' : '일시정지';
    $('screen-frame').dataset.run = halted ? 'halted' : running ? 'running' : 'paused';
  }

  function halt() {
    halted = true;
    setBeep(false);
    trapBox.textContent = `${api.Trap()} “처음부터”를 누르거나 다른 프로그램을 고르세요.`;
    updateControls();
    showState();
  }

  function restart(run) {
    lastKey.textContent = '입력 대기';
    playing = run;
    halted = false;
    accumulator = 0;
    setBeep(false);
    updateControls();
    draw(api.Draw(false));
    showState();
  }

  function showProgram(help, roles) {
    message.textContent = '';
    $('rom-help').textContent = help;
    $('register-help').textContent = SAMPLES[romSelect.value]?.registers ?? '각 칸의 용도는 불러온 ROM에 따라 다릅니다.';
    for (const [key, button] of buttons) {
      const role = roles[key] ?? '';
      button.querySelector('small').textContent = role;
      button.toggleAttribute('data-role', role !== '');
    }
  }

  function loadSample(id) {
    const sample = SAMPLES[id];
    api.LoadSample(id);
    showProgram(sample.help, sample.roles);
    restart(sample.autoplay);
  }

  function loadFileRom(rom) {
    const error = api.LoadRom(rom.bytes);
    if (error) throw new Error(error);
    fileRom = rom;
    fileOption ??= romSelect.appendChild(new Option('', 'file'));
    fileOption.textContent = `파일: ${rom.name}`;
    romSelect.value = 'file';
    showProgram('조작 키는 ROM마다 다릅니다. SUPER-CHIP과 XO-CHIP의 확장 명령은 지원하지 않습니다.', {});
    restart(true);
  }

  async function openFile(file) {
    const request = ++loadRequest;
    try {
      // 너무 큰 파일은 읽지도 않는다.
      if (file.size > api.MaxRomSize()) throw new Error(`ROM이 너무 큽니다. 최대 ${api.MaxRomSize()}바이트까지 읽을 수 있습니다.`);
      const bytes = new Uint8Array(await file.arrayBuffer());
      if (request === loadRequest) loadFileRom({ name: file.name, bytes });
    } catch (error) {
      if (request === loadRequest) message.textContent = `${file.name}: ${error.message}`;
    }
  }

  fileInput.addEventListener('change', () => {
    const [file] = fileInput.files;
    fileInput.value = ''; // 같은 파일을 다시 고를 수 있게
    if (file) openFile(file);
  });

  romSelect.addEventListener('change', () => {
    loadRequest++; // 읽는 중인 파일이 방금 고른 프로그램을 덮어쓰지 않게
    if (romSelect.value === 'file') loadFileRom(fileRom);
    else loadSample(romSelect.value);
  });

  playButton.addEventListener('click', () => {
    playing = !playing;
    accumulator = 0;
    updateControls();
    if (playing) return;
    setBeep(false);
    draw(api.Draw(false));
    showState();
  });

  stepButton.addEventListener('click', () => {
    playing = false;
    setBeep(false);
    const flags = api.Step(speed);
    draw(api.Draw(false));
    if (flags & HALTED) {
      halt();
      return;
    }
    updateControls();
    showState(true);
  });

  resetButton.addEventListener('click', () => {
    api.Reset();
    restart(playing);
  });

  function readSpeed() {
    speed = speedSlider.valueAsNumber; // 한 프레임(1/60초)에 실행할 명령 수
    $('speed-value').textContent = `초당 ${(speed * 60).toLocaleString('ko-KR')}명령`;
  }
  speedSlider.addEventListener('input', readSpeed);
  readSpeed(); // 새로 고침 때 브라우저가 슬라이더 값을 되살릴 수 있다.

  // 키보드·보조 기술로 실행한 클릭(detail = 0)은 버튼에 초점을 남긴다.
  for (const button of actionButtons) {
    button.addEventListener('click', event => {
      if (event.detail > 0) screen.focus({ preventScroll: true });
    });
  }

  // 파일 열기에서는 레이블이 포인터 입력을 받고, 내부 input에서 change가 올라온다.
  for (const control of [romSelect, speedSlider, fileInput.closest('label')]) {
    let pointed = false;
    control.addEventListener('pointerdown', () => { pointed = true; });
    control.addEventListener('keydown', () => { pointed = false; });
    control.addEventListener('change', () => { if (pointed) screen.focus({ preventScroll: true }); });
  }

  function frame(now) {
    const elapsed = previous === undefined ? 0 : Math.min(now - previous, 100);
    previous = now;
    if (playing && !halted) {
      accumulator += elapsed;
      let flags = 0;
      let ran = false;
      // 반 프레임의 여유를 두어 60Hz 화면의 미세한 흔들림에도 고르게 실행한다.
      while (accumulator >= FRAME / 2 && !(flags & HALTED)) {
        flags |= api.RunFrame(speed);
        accumulator -= FRAME;
        ran = true;
      }
      if (ran) {
        draw(api.Draw(true));
        setBeep((flags & BEEPING) !== 0);
        if (flags & HALTED) halt();
        else if (now - stateShownAt > 100) {
          stateShownAt = now;
          showState();
        }
      }
    }
    requestAnimationFrame(frame);
  }

  for (const [id, sample] of Object.entries(SAMPLES)) romSelect.append(new Option(sample.title, id));
  for (const control of [romSelect, fileInput, ...actionButtons, speedSlider]) control.disabled = false;
  loadSample('starfall');
  requestAnimationFrame(frame);
}

try {
  const { exports, runtime } = await boot(import.meta.resolve('./_framework/dotnet.js'));
  start(exports.Chip8.Emulator, runtime);
  ready(`실행 준비 완료 · ${exports.Chip8.Emulator.Runtime()}`);
} catch (error) {
  fail(error);
}
