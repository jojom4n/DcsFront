// Optional interface sounds. No AudioContext is created until the player enables them.
const KEY = 'dcsfront.sound';
let enabled = false;
try { enabled = localStorage.getItem(KEY) === '1'; } catch { }
let ctx = null;

function context() {
  if (!enabled) return null;
  try {
    const AC = window.AudioContext || window.webkitAudioContext;
    if (!AC) return null;
    ctx ??= new AC();
    if (ctx.state === 'suspended') ctx.resume().catch(() => { });
    return ctx;
  } catch { return null; }
}

function tone(freq, duration, volume, secondFreq) {
  const ac = context();
  if (!ac) return;
  try {
    const t = ac.currentTime, oscillator = ac.createOscillator(), gain = ac.createGain();
    oscillator.type = 'sine';
    oscillator.frequency.setValueAtTime(freq, t);
    if (secondFreq) oscillator.frequency.setValueAtTime(secondFreq, t + duration / 2);
    gain.gain.setValueAtTime(volume, t);
    gain.gain.exponentialRampToValueAtTime(.0001, t + duration);
    oscillator.connect(gain); gain.connect(ac.destination);
    oscillator.start(t); oscillator.stop(t + duration);
  } catch { }
}

export const sound = {
  get enabled() { return enabled; },
  setEnabled(value) {
    enabled = !!value;
    try { localStorage.setItem(KEY, enabled ? '1' : '0'); } catch { }
    if (enabled) context();                       // unlock audio from the toggle's user gesture
  },
  click() { tone(520, .035, .018); },
  alarm() { tone(880, .22, .035, 660); },
};
